using Creoteca.Render.Capture;
using Creoteca.Render.Encoding;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Creoteca.Render.Validation;

namespace Creoteca.Render.Tests;

public class CompositionTests
{
    static Composition Sample(string format = "9x16", int duration = 15) => new(
        format,
        duration,
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.html")),
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.css")),
        File.ReadAllText(Repo.Path("fixtures/compositions/sample.js")));

    static Task<PlayerSession> Open(Composition composition, int duration = 15) =>
        PlayerSession.OpenCompositionAsync(composition, Repo.Path("fixtures/scenes"), TestTargets.Get("vk", "9x16", duration));

    static async Task<List<ValidationError>> Lint(Composition composition)
    {
        await using var session = await Open(composition);
        return await CompositionLinter.LintAsync(session, composition);
    }

    [Theory]
    [InlineData(".hand { transform-origin: 100px 100px; }", "")]
    [InlineData(".hand { transform-origin: 100px 100px; }", "svgOrigin: '100 100', ")]
    [InlineData("", "svgOrigin: '100 100', ")]
    [InlineData(".hand { transform-box: fill-box; transform-origin: 50% 100%; }", "")]
    public async Task SvgPartRotatesAroundItsCssTransformOrigin(string css, string origin)
    {
        var sample = Sample();
        var clock = sample with
        {
            Html = sample.Html + "<svg class=\"dial\" viewBox=\"0 0 200 200\"><line class=\"hand\" x1=\"100\" y1=\"100\" x2=\"100\" y2=\"20\" stroke=\"#000\" stroke-width=\"4\"/></svg>",
            Css = sample.Css + ".dial { position: absolute; left: 0; top: 0; width: 200px; height: 200px; } " + css,
            Js = sample.Js + "\nCreative.timeline((tl) => { tl.fromTo('.hand', { " + origin + "rotation: -30 }, { " + origin + "rotation: 90, duration: 1, ease: 'none' }, 5); });",
        };
        await using var session = await Open(clock);

        await session.SeekAsync(15);
        await session.SeekAsync(6);
        var box = await session.EvaluateAsync<double[]>("() => { const d = document.querySelector('.dial').getBoundingClientRect(); const h = document.querySelector('.hand').getBoundingClientRect(); return [h.left - d.left, h.right - d.left, (h.top + h.bottom) / 2 - d.top]; }");

        Assert.InRange(box[0], 96, 101);
        Assert.InRange(box[1], 180, 184);
        Assert.InRange(box[2], 98, 102);
    }

    [Fact]
    public void RoundTripsThroughJson()
    {
        var sample = Sample();

        Assert.Equal(sample, Composition.Parse(sample.ToJson()));
    }

    [Fact]
    public async Task SameTimeGivesSameFrameWhateverTheSeekHistory()
    {
        await using var session = await Open(Sample());
        double[] times = [6.0, 0, 4.5, 12, 4.5, 6.0, 0];
        var frames = new Dictionary<double, byte[]>();

        foreach (var t in times)
        {
            var frame = await session.CaptureAsync(t);
            if (frames.TryGetValue(t, out var first))
                Assert.Equal(0, FrameAssert.DifferentPixelRatio(first, frame));
            else
                frames[t] = frame;
        }
    }

    [Fact]
    public async Task RandomIsSeeded()
    {
        var composition = new Composition("9x16", 15, "<div class=\"r\" data-id=\"r\"></div>", ".r { position: absolute; left: 200px; top: 600px; font-size: 60px; color: #fff; }",
            "Creative.timeline(() => { document.querySelector('.r').textContent = String(Math.random()) + Date.now(); });");

        var texts = new List<string>();
        foreach (var _ in new[] { 1, 2 })
        {
            await using var session = await Open(composition);
            texts.Add((await session.InspectAsync(0)).Single(t => t.Id == "r").Text);
        }

        Assert.Equal(texts[0], texts[1]);
    }

    [Fact]
    public async Task InspectKeepsSpacesBetweenSplitWordsAndLines()
    {
        var sample = Sample();
        var split = sample with
        {
            Html = sample.Html.Replace("Листья желтеют?", "Листья в<br>офисе<br>желтеют?"),
            Js = sample.Js.Replace("type: 'lines', mask: 'lines'", "type: 'lines,words', mask: 'lines'"),
        };
        await using var session = await Open(split);

        var hook = (await session.InspectAsync(0)).Single(t => t.Id == "hook");

        Assert.Equal("Листья в офисе желтеют?", hook.Text);
    }

    [Fact]
    public async Task InspectReportsVisibleTextWithIdsRolesAndEffectiveSize()
    {
        await using var session = await Open(Sample());

        var start = await session.InspectAsync(0);
        var offer = await session.InspectAsync(6.5);
        var end = await session.InspectAsync(14);

        var hook = start.Single(t => t.Id == "hook");
        Assert.Equal("headline", hook.Role);
        Assert.Equal("Листья желтеют?", hook.Text);
        Assert.Equal(1, hook.Opacity, 2);
        Assert.InRange(hook.FontSize, 94, 98);
        Assert.DoesNotContain(start, t => t.Id == "price");
        Assert.DoesNotContain(offer, t => t.Id == "hook");
        Assert.Equal("от 490 ₽", offer.Single(t => t.Id == "price").Text);
        Assert.Contains(end, t => t.Id == "brand" && t.Role == "brand");
        Assert.Contains(end, t => t.Id == "cta" && t.Role == "cta");
    }

    [Theory]
    [InlineData("полный цикл", false)]
    [InlineData("120 заданий", true)]
    public async Task KickerMayBeSmallUnlessItCarriesANumber(string text, bool small)
    {
        var sample = Sample();
        var kicker = sample with
        {
            Html = sample.Html + $"<div class=\"kick\" data-id=\"kick\" data-role=\"kicker\">{text}</div>",
            Css = sample.Css + ".kick { left: 108px; top: 1500px; font: 500 30px/1 \"Manrope\", sans-serif; color: #F4EFE6; }",
        };

        var errors = await Lint(kicker);

        Assert.Equal(small, errors.Any(e => e.Code == "text.small" && e.Path == "#kick"));
    }

    const string HistoryCounter = "let n = 0; const tick = () => { n += 1; document.querySelector('.brand').textContent = 'Кадр ' + n; requestAnimationFrame(tick); }; requestAnimationFrame(tick);";

    static Composition Probe(string js) => new("9x16", 15, "<div class=\"p\" data-id=\"p\">Проба</div>",
        ".p { position: absolute; left: 200px; top: 600px; font-size: 60px; color: #fff; opacity: 0; }", "Creative.timeline(() => {});\n" + js);

    public static TheoryData<string> TimeDriven => new()
    {
        "gsap.fromTo('.p', { opacity: 0 }, { opacity: 1, duration: 2, delay: 4, ease: 'none' });",
        "const p = document.querySelector('.p'); const tick = () => { p.style.opacity = Math.min(1, Math.max(0, (performance.now() / 1000 - 4) / 2)); requestAnimationFrame(tick); }; requestAnimationFrame(tick);",
        "const p = document.querySelector('.p'); const start = Date.now(); const tick = () => { p.style.opacity = Math.min(1, Math.max(0, ((Date.now() - start) / 1000 - 4) / 2)); requestAnimationFrame(tick); }; requestAnimationFrame(tick);",
        "document.querySelector('.p').animate([{ opacity: 0 }, { opacity: 1 }], { duration: 2000, delay: 4000, fill: 'both' });",
    };

    [Theory]
    [MemberData(nameof(TimeDriven))]
    public async Task AnimationOutsideTheTimelineFollowsTheFrameTime(string js)
    {
        await using var session = await Open(Probe(js));

        foreach (var (time, opacity) in new[] { (5.0, 0.5), (3.0, 0.0), (7.0, 1.0), (5.0, 0.5) })
        {
            await session.SeekAsync(time);
            Assert.Equal(opacity, await session.EvaluateAsync<double>("() => parseFloat(getComputedStyle(document.querySelector('.p')).opacity)"), 2);
        }
        Assert.Empty(await session.RuntimeErrorsAsync());
    }

    [Fact]
    public async Task TimerFiresWhenTheFrameTimePassesIt()
    {
        await using var session = await Open(Probe("setTimeout(() => { document.querySelector('.p').style.opacity = '1'; }, 4000);"));

        await session.SeekAsync(3);
        Assert.Equal(0, await session.EvaluateAsync<double>("() => parseFloat(getComputedStyle(document.querySelector('.p')).opacity)"));
        await session.SeekAsync(5);
        Assert.Equal(1, await session.EvaluateAsync<double>("() => parseFloat(getComputedStyle(document.querySelector('.p')).opacity)"));
    }

    [Fact]
    public async Task PureAnimationOutsideTheTimelinePassesTheHistoryCheck()
    {
        var sample = Sample();
        var pure = sample with { Js = sample.Js + "\nconst tick = () => { document.querySelector('.brand').style.letterSpacing = (Math.floor(performance.now() / 1000) % 2) + 'px'; requestAnimationFrame(tick); }; requestAnimationFrame(tick);" };

        Assert.DoesNotContain(await Lint(pure), e => e.Code == "composition.history");
    }

    [Fact]
    public async Task ContactSheetCanZoomIntoARegion()
    {
        await using var session = await Open(Sample());

        var sheet = await session.ContactSheetAsync([6.5], columns: 1, cellWidth: 400, crop: new Rect(108, 690, 400, 200));

        using var image = SkiaSharp.SKBitmap.Decode(sheet);
        Assert.Equal((400, 200), (image.Width, image.Height));
    }

    [Fact]
    public async Task SampleCompositionPassesLinter()
    {
        Assert.Empty(await Lint(Sample()));
    }

    const string Mark = "<svg class=\"mark\" viewBox=\"0 0 100 100\" aria-hidden=\"true\"><path class=\"q\" d=\"M10 40 C10 0 90 0 90 40 C90 60 50 60 50 80\" fill=\"none\" stroke=\"#C9A227\" stroke-width=\"8\"/></svg>";

    const string MarkCss = ".mark { left: 880px; top: 120px; width: 100px; height: 100px; }";

    [Theory]
    [InlineData("tl.to('.q', { morphSVG: 'M10 90 L90 10', duration: 0.8 }, 3);")]
    [InlineData("tl.to('.q', { attr: { d: 'M10 40 C10 10 90 10 90 40 C90 70 50 70 50 90' }, duration: 0.8 }, 3);")]
    public async Task SingleShapeChangeIsAllowed(string tween)
    {
        var sample = Sample();
        var morph = sample with { Html = sample.Html + Mark, Css = sample.Css + MarkCss, Js = sample.Js + $"Creative.timeline((tl) => {{ {tween} }});" };

        var errors = await Lint(morph);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task FadeThenAutoAlphaDoesNotHideTheElementBeforeIt()
    {
        var sample = Sample();
        var faded = sample with { Js = sample.Js + "Creative.timeline((tl) => { tl.to('.brand', { opacity: 0, duration: 0.4 }, 13.5); tl.set('.brand', { autoAlpha: 0 }, 14); });" };

        await using var session = await Open(faded);

        Assert.Contains(await session.InspectAsync(13), t => t.Id == "brand" && t.Opacity > 0.9);
        Assert.Equal("visible", await session.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('.brand')).visibility"));
        Assert.DoesNotContain(await session.InspectAsync(14.5), t => t.Id == "brand" && t.Opacity > 0.1);
    }

    public static TheoryData<string, string, string, string, string> Broken => new()
    {
        { "", "", "throw new Error('boom');", "composition.error", "js" },
        { "", "", "Creative.timeline((tl) => { tl.to({}, { duration: 1, onUpdate() { throw new Error('late'); } }, 2); });", "composition.error", "js" },
        { "", "", HistoryCounter, "composition.history", "js" },
        { "<img src=\"https://example.com/a.png\" alt=\"\">", "", "", "composition.network", "html" },
        { "<div class=\"loose\">Без идентификатора</div>", ".loose { left: 200px; top: 600px; font-size: 60px; }", "", "text.id", "html" },
        { "", ".brand { left: 20px; }", "", "safeZone.violation", "#brand" },
        { "", ".cta { font-size: 24px; }", "", "text.small", "#cta" },
        { "", ".hook { color: #1E4D36; }", "", "text.contrast", "#hook" },
        { "", ".brand { top: 720px; }", "", "text.overlap", "#brand" },
        { "", ".price { width: 300px; white-space: normal; }", "", "text.wrap", "#price" },
        { "<div class=\"sheet\" data-id=\"sheet\"></div>", ".sheet { left: 108px; top: 690px; width: 300px; height: 140px; background: #F4F1EA; }", "", "text.covered", "#price" },
        { "<div class=\"clip\" data-id=\"clip\"><div class=\"inner\">Гарантия 30 дней</div></div>", ".clip { left: 108px; top: 1300px; width: 700px; height: 40px; overflow: hidden; } .inner { font: 700 60px/1.2 \"Manrope\", sans-serif; color: #FFFFFF; }", "", "text.clipped", "#clip" },
        { "<svg class=\"blob\" data-id=\"blob\" viewBox=\"0 0 10 10\"><circle cx=\"5\" cy=\"5\" r=\"5\" fill=\"#C9A227\"/></svg>", ".blob { left: 108px; top: 690px; width: 300px; height: 140px; }", "", "text.covered", "#price" },
        { "", "", "Creative.timeline((tl) => { tl.to('.brand', { y: -1500, duration: 0.6, ease: 'none' }, 12); });", "motion.fast", "#brand" },
        { "", "", "Creative.timeline((tl) => { tl.to('.brand', { scale: 3, duration: 0.3, ease: 'none' }, 12); });", "motion.zoom", "#brand" },
        { "", "", "Creative.timeline((tl) => { tl.to('.brand', { scale: 1.6, duration: 0.5, ease: 'sine.inOut' }, 12).to('.brand', { scale: 1, duration: 0.5, ease: 'sine.inOut' }, 12.5); });", "motion.pulse", "#brand" },
        { "", ".price { font-size: 42px; }", "", "offer.detail", "#price" },
        { Mark, MarkCss, "Creative.timeline((tl) => { tl.to('.q', { attr: { d: 'M10 90 L90 10' }, duration: 0.8 }, 3); });", "shape.attr", "path.q" },
    };

    [Fact]
    public async Task SafeZoneErrorExplainsIgnoredPosition()
    {
        var sample = Sample();
        var nested = sample with
        {
            Html = sample.Html + "<div class=\"wrap\"><div class=\"far\" data-id=\"far\">Текст в обёртке</div></div>",
            Css = sample.Css + ".far { left: 200px; top: 600px; font-size: 60px; }",
        };

        var errors = await Lint(nested);

        var error = Assert.Single(errors, e => e.Path == "#far" && e.Code == "safeZone.violation");
        Assert.Contains("position: static", error.Message);
    }

    [Fact]
    public async Task DecorativeTextHiddenFromReadersIsNotChecked()
    {
        var sample = Sample();
        var ghost = sample with
        {
            Html = "<div class=\"ghost\" aria-hidden=\"true\">ЛИСТЬЯ</div>" + sample.Html,
            Css = sample.Css + ".ghost { left: -200px; top: 500px; font-size: 400px; color: rgba(255,255,255,0.08); }",
        };

        var errors = await Lint(ghost);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task ContrastIsMeasuredPerLineInsideOneBlock()
    {
        var sample = Sample();
        var mixed = sample with
        {
            Html = sample.Html.Replace("<div class=\"brand\" data-id=\"brand\" data-role=\"brand\">Зелёный дом</div>",
                "<div class=\"brand\" data-id=\"brand\" data-role=\"brand\"><div class=\"hi\">Зелёный дом</div><div class=\"lo\">Доставка по городу</div></div>"),
            Css = sample.Css + ".brand .hi { background: #CC0908; color: #FFFFFF; } .brand .lo { background: #FFFFFF; color: #111111; font-size: 56px; }",
        };

        Assert.Empty(await Lint(mixed));
    }

    [Fact]
    public async Task LowContrastLineInsideBlockIsNamed()
    {
        var sample = Sample();
        var mixed = sample with
        {
            Html = sample.Html.Replace("<div class=\"brand\" data-id=\"brand\" data-role=\"brand\">Зелёный дом</div>",
                "<div class=\"brand\" data-id=\"brand\" data-role=\"brand\"><div class=\"hi\">Зелёный дом</div><div class=\"lo\">Доставка по городу</div></div>"),
            Css = sample.Css + ".brand .hi { background: #CC0908; color: #FFFFFF; } .brand .lo { background: #FFFFFF; color: #DDDDDD; font-size: 56px; }",
        };

        var error = Assert.Single(await Lint(mixed), e => e.Code == "text.contrast");
        Assert.Equal("#brand", error.Path);
        Assert.Contains("\"Доставка по городу\"", error.Message);
    }

    [Fact]
    public async Task TextInsideSvgIsInspected()
    {
        var sample = Sample();
        var svg = sample with
        {
            Html = sample.Html + "<svg class=\"sum\" viewBox=\"0 0 600 200\"><text data-id=\"sum\" x=\"0\" y=\"150\" font-size=\"140\" fill=\"#F4F7F2\">520</text></svg>",
            Css = sample.Css + ".sum { left: 108px; top: 1180px; width: 600px; height: 200px; }",
        };
        await using var session = await Open(svg);

        var texts = await session.InspectAsync(1);

        Assert.Contains(texts, t => t.Id == "sum" && t.Text == "520");
    }

    [Fact]
    public async Task TextRevealedFromAMaskIsNeitherClippedNorCovered()
    {
        var sample = Sample();
        var masked = sample with
        {
            Html = sample.Html + "<div class=\"reveal\" data-id=\"reveal\"><div class=\"ln\"><span>Ведём дело в суде</span></div><div class=\"ln\"><span>выплата компенсации</span></div></div>",
            Css = sample.Css + ".reveal { left: 108px; top: 1150px; width: 800px; font: 700 60px/1.1 \"Manrope\", sans-serif; color: #FFFFFF; } .reveal .ln { overflow: hidden; } .reveal span { display: inline-block; }",
            Js = sample.Js + "Creative.timeline((tl) => { tl.fromTo('.reveal span', { yPercent: 110 }, { yPercent: 0, duration: 0.9, stagger: 0.4, ease: 'power3.out' }, 3); });",
        };

        var errors = await Lint(masked);

        Assert.DoesNotContain(errors, e => e.Path == "#reveal" && e.Code is "text.clipped" or "text.covered");
    }

    [Fact]
    public async Task SmallerLineAtTheBottomOfAMaskIsNotClipped()
    {
        var sample = Sample();
        var headline = sample with
        {
            Html = sample.Html + "<div class=\"masked\" data-id=\"masked\">Кроссовки<br><span>Весят 240 г</span></div>",
            Css = sample.Css + ".masked { left: 108px; top: 1150px; width: 760px; font: 700 93px/1.1 \"Manrope\", sans-serif; color: #FFFFFF; clip-path: inset(0%); } .masked span { font-size: 70px; }",
        };

        var errors = await Lint(headline);

        Assert.Empty(errors.Where(e => e.Path == "#masked" && e.Code == "text.clipped").Select(e => e.Message));
    }

    [Fact]
    public async Task OwnLayersOfAnElementDoNotCoverItsText()
    {
        var sample = Sample();
        var stamp = sample with
        {
            Html = sample.Html + "<div class=\"stamp\" data-id=\"stamp\"><svg viewBox=\"0 0 10 10\" aria-hidden=\"true\"><circle cx=\"5\" cy=\"5\" r=\"5\" fill=\"none\" stroke=\"#C9A227\" stroke-width=\"1\"/></svg><span>ЗАФИКСИРОВАНО</span></div>",
            Css = sample.Css + ".stamp { left: 300px; top: 1250px; width: 500px; height: 120px; font: 700 48px/120px \"Manrope\", sans-serif; color: #FFFFFF; text-align: center; } .stamp svg { position: absolute; inset: 0; width: 100%; height: 100%; }",
        };

        var errors = await Lint(stamp);

        Assert.DoesNotContain(errors, e => e.Path == "#stamp" && e.Code == "text.covered");
    }

    [Fact]
    public async Task NestedIdsAreNotOverlaps()
    {
        var sample = Sample();
        var nested = sample with { Html = sample.Html.Replace("<span class=\"num\">", "<span class=\"num\" data-id=\"price-number\">") };

        var errors = await Lint(nested);

        Assert.Empty(errors);
    }

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task LinterReportsBrokenComposition(string html, string css, string js, string code, string path)
    {
        var sample = Sample();
        var broken = sample with { Html = sample.Html + html, Css = sample.Css + css, Js = sample.Js + js };

        var errors = await Lint(broken);

        Assert.Contains(errors, e => e.Code == code && e.Path == path);
    }

    [Fact]
    public async Task LinterReportsWrongFormat()
    {
        var composition = Sample(format: "1x1");

        var errors = await Lint(composition);

        Assert.Contains(errors, e => e.Code == "composition.format");
    }

    [Fact]
    public async Task MotionReportListsTweensAndVisibleElements()
    {
        await using var session = await Open(Sample());

        var motion = await session.MotionAsync();

        var cta = Assert.Single(motion.Tweens, t => t.Target == "#cta" && t.Ease == "back.out(2)");
        Assert.Equal(11, cta.Start, 2);
        Assert.Equal(0.5, cta.Duration, 2);
        Assert.Contains("scale", cta.Properties);
        Assert.Contains(motion.Tweens, t => t.Target == "#hook" && t.Ease == "power3.in");
        Assert.DoesNotContain(motion.Tweens, t => t.Duration == 0);
        Assert.Equal(60, motion.Density.Count);
        Assert.InRange(motion.Density[0].Elements, 3, 6);
        Assert.True(motion.Density[56].Elements > motion.Density[0].Elements);
    }

    [Fact]
    public async Task ContactSheetPutsFramesInGrid()
    {
        await using var session = await Open(Sample());

        var png = await session.ContactSheetAsync([0, 2, 4, 6, 8, 10, 12, 14], columns: 4, cellWidth: 270);

        using var sheet = SkiaSharp.SKBitmap.Decode(png);
        Assert.Equal(1080, sheet.Width);
        Assert.Equal(960, sheet.Height);
    }

    [Fact]
    public async Task RendersCompositionToMp4MatchingProfile()
    {
        var target = TestTargets.Get("vk", "9x16", 5);
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", target.FileName);

        var sample = Sample(duration: 5);

        await SceneRenderer.RenderCompositionAsync((sample with { Css = sample.Css + ".price { display: none; }" }).ToJson(), Repo.Path("fixtures/scenes"), target, output);

        var info = await MediaProbe.ProbeAsync(output);
        Assert.Equal(5, info.Duration, 1);
        Assert.Empty(MediaCheck.Check(info, target, TestTargets.Profiles.Get("vk")));
    }

    [Fact]
    public async Task BrokenCompositionIsNotRendered()
    {
        var target = TestTargets.Get("vk", "9x16", 5);
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", "broken.mp4");
        var sample = Sample(duration: 5);

        var error = await Assert.ThrowsAsync<InvalidDocumentException>(() => SceneRenderer.RenderCompositionAsync((sample with { Js = sample.Js + "throw new Error('boom');" }).ToJson(), Repo.Path("fixtures/scenes"), target, output));

        Assert.Contains(error.Errors, e => e.Code == "composition.error");
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task QualityFindingsDoNotBlockTheRender()
    {
        var target = TestTargets.Get("vk", "9x16", 5);
        var output = Path.Combine(Path.GetTempPath(), $"creoteca-{Guid.NewGuid():N}", "small.mp4");
        var sample = Sample(duration: 5);

        await SceneRenderer.RenderCompositionAsync((sample with { Css = sample.Css + ".cta { font-size: 24px; }" }).ToJson(), Repo.Path("fixtures/scenes"), target, output);

        Assert.True(File.Exists(output));
    }

    [Fact]
    public async Task PlacementOfAnSvgElementIsMeasuredFromItsBox()
    {
        var sample = Sample();
        var withSvg = sample with { Html = sample.Html + "<svg data-id=\"mark\" class=\"mark\" viewBox=\"0 0 10 10\"><circle cx=\"5\" cy=\"5\" r=\"5\" fill=\"#C9A227\"/></svg>", Css = sample.Css + ".mark { position: absolute; left: 200px; top: 600px; width: 120px; height: 80px; }" };

        await using var session = await Open(withSvg);
        var placement = await session.PlacementAsync("mark", 1);

        Assert.NotNull(placement);
        Assert.Equal(200, placement!.X, 1);
        Assert.Equal(600, placement.Y, 1);
        Assert.Equal(120, placement.Width, 1);
    }

    [Fact]
    public async Task TimelineMovesAnElementIntoTheBoxOfAStepFromTheFormatGeometry()
    {
        var geometry = new Dictionary<string, IReadOnlyDictionary<string, GeometryBox>>
        {
            ["card"] = new Dictionary<string, GeometryBox> { ["step-1"] = new(100, 300, 200, 100), ["step-2"] = new(400, 700, 300, 150) },
        };
        var composition = new Composition("9x16", 15, "<div class=\"card\" data-id=\"card\"></div>",
            ".card { position: absolute; left: 100px; top: 300px; width: 200px; height: 100px; background: #C9A227; }",
            "Creative.timeline((tl, ctx) => { tl.to('[data-id=\"card\"]', { ...ctx.to('card', 'step-2'), transformOrigin: '0 0', duration: 1, ease: 'power2.inOut' }, 2); });",
            geometry);

        await using var session = await Open(composition);

        Assert.Equal("{\"x\":400,\"y\":700,\"w\":300,\"h\":150}", await session.EvaluateAsync<string>("() => JSON.stringify(window.__creoteca.ctx.box('card', 'step-2'))"));
        var before = await session.RectAsync("card", 1);
        var after = await session.RectAsync("card", 3.5);
        Assert.Equal(100, before!.X, 1);
        Assert.Equal(400, after!.X, 1);
        Assert.Equal(700, after.Y, 1);
        Assert.Equal(300, after.Width, 1);
        Assert.Equal(150, after.Height, 1);
    }
}
