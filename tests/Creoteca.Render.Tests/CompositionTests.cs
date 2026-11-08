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

    static async Task<List<ValidationError>> Lint(Composition composition, IReadOnlyList<SubjectScale>? subjects = null)
    {
        await using var session = await Open(composition);
        return await CompositionLinter.LintAsync(session, composition, subjects: subjects);
    }

    [Fact]
    public async Task MarkedWrapperIsMeasuredByItsVisibleContent()
    {
        var sample = Sample();
        var wrapped = sample with
        {
            Html = sample.Html + "<div class=\"wide\" data-subject=\"step-5\"><div class=\"short\" data-id=\"short\">Мало</div></div>",
            Css = sample.Css + ".wide { left: 0; top: 1480px; width: 1080px; height: 100px; } .short { position: absolute; left: 108px; top: 0; font: 700 60px/1 \"Manrope\", sans-serif; }",
        };

        var errors = await Lint(wrapped, [new("step-5", 2, 8, 0.6)]);

        Assert.Single(errors, e => e.Code == "subject.small");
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
    public async Task MarkedSubjectsMustMatchPlannedScale()
    {
        var sample = Sample();
        var marked = sample with
        {
            Html = sample.Html
                .Replace("<img class=\"photo\" data-id=\"photo\"", "<img class=\"photo\" data-id=\"photo\" data-subject=\"step-2\"")
                .Replace("<div class=\"cta\" data-id=\"cta\"", "<div class=\"cta\" data-id=\"cta\" data-subject=\"step-3\""),
        };

        var errors = await Lint(marked, [new("step-2", 3, 8, 0.9), new("step-3", 11, 15, 0.9), new("step-4", 11, 15, 0.35)]);

        Assert.DoesNotContain(errors, e => e.Code.StartsWith("subject.") && e.Message.Contains("step-2"));
        var small = Assert.Single(errors, e => e.Code == "subject.small");
        Assert.Equal("#cta", small.Path);
        Assert.Contains("step-3", small.Message);
        Assert.Contains("90%", small.Message);
        var missing = Assert.Single(errors, e => e.Code == "subject.missing");
        Assert.Contains("step-4", missing.Message);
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

    static IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> Timeline(params (string Id, string Text, double From, double To)[] texts) =>
        [.. Enumerable.Range(0, 60).Select(i => i * CompositionLinter.Step).Select(t => (t, (IReadOnlyList<FrameText>)[.. texts.Where(x => t >= x.From && t < x.To).Select(x => new FrameText(x.Id, null, x.Text, 108, 300, 600, 80, 60, 1))]))];

    [Fact]
    public void TextsShownTogetherAreReadOneAfterAnother()
    {
        var errors = CompositionLinter.Reading(Timeline(
            ("menu", "Рамен 490 ₽, роллы 590 ₽, нигири 390 ₽, поке 450 ₽", 5, 9),
            ("ramen", "Рамен с курицей 490 ₽", 5, 6.5),
            ("rolls", "Роллы Филадельфия 8 шт 590 ₽", 6.5, 8)));

        Assert.All(errors, e => Assert.Equal("text.queue", e.Code));
        Assert.Equal(["#ramen", "#rolls"], errors.Select(e => e.Path));
    }

    [Fact]
    public void TextsShownOneByOneAreReadInTime() =>
        Assert.Empty(CompositionLinter.Reading(Timeline(
            ("hook", "Хочется роллов? Привезём за 45 минут", 0, 3),
            ("ramen", "Рамен", 3, 4.2),
            ("rolls", "Роллы", 4.2, 5.4),
            ("brand", "Рисовый кот", 5.4, 15))));

    [Fact]
    public void FinalCardMayHoldStillButTheMiddleMayNot()
    {
        var frames = Enumerable.Range(0, 60).Select(i => i * CompositionLinter.Step).Select(t => (t, t < 11.5 ? $"move-{t}" : "final")).ToList();
        Assert.Empty(CompositionLinter.Frozen(frames, 15));

        var stuck = frames.Select(f => (f.t, f.t is >= 5 and < 7 ? "middle" : f.Item2)).ToList();
        Assert.Equal("composition.frozen", Assert.Single(CompositionLinter.Frozen(stuck, 15)).Code);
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

    static IReadOnlyList<(double Time, IReadOnlyDictionary<string, double> Opacity)> Visibility(params (string Id, double From, double To)[] shown) =>
        [.. Enumerable.Range(0, 150).Select(i => i * 0.1).Select(t => (t, (IReadOnlyDictionary<string, double>)shown.ToDictionary(x => x.Id, x => t >= x.From - 1e-9 && t < x.To ? 1.0 : 0.0)))];

    [Fact]
    public void PlannedEventsHappenOnTime()
    {
        var plan = new PlannedEvent[] { new("own-card", 0, "hold"), new("copy-card", 0.8, "enter"), new("copy-badge", 1.4, "enter"), new("own-card", 3, "exit"), new("offer-plate", 2, "enter") };

        Assert.Empty(CompositionLinter.Events(Visibility(("own-card", 0, 3), ("copy-card", 0.9, 3), ("copy-badge", 1.4, 3), ("offer-plate", 2.1, 3)), plan));

        var errors = CompositionLinter.Events(Visibility(("own-card", 0, 5), ("copy-card", 0.8, 3), ("copy-badge", 2.5, 3)), plan);
        Assert.All(errors, e => Assert.Equal("plan.event", e.Code));
        Assert.Equal(["#copy-badge", "#own-card", "#offer-plate"], errors.Select(e => e.Path));
    }

    [Fact]
    public async Task LinterChecksThePlanAgainstThePlayer()
    {
        var sample = Sample();
        await using var session = await Open(sample);

        var errors = await CompositionLinter.LintAsync(session, sample, events: [new PlannedEvent("hook", 0, "hold"), new PlannedEvent("missing-card", 2, "enter")]);

        Assert.Equal("#missing-card", Assert.Single(errors, e => e.Code == "plan.event").Path);
    }

    [Fact]
    public void ElementsOutsideThePlanAreReportedOnce()
    {
        var frames = new (double, IReadOnlyList<string>)[] { (0, []), (0.5, ["div.grid"]), (1, ["div.grid", "#ticker"]), (1.5, ["div.grid"]), (2, []) };

        var error = Assert.Single(CompositionLinter.Extras(frames));

        Assert.Equal("plan.extra", error.Code);
        Assert.Equal("div.grid", error.Path);
    }

    [Fact]
    public async Task LinterFindsElementsThePlanDoesNotList()
    {
        var sample = Sample();
        await using var session = await Open(sample);

        var errors = await CompositionLinter.LintAsync(session, sample, cast: ["bg", "photo", "shade", "hook", "price", "brand", "cta"]);

        Assert.Contains(errors, e => e is { Code: "plan.extra", Path: "#ticker" });
    }

    [Fact]
    public void FaintElementsCountAsVisibleAtTheirOwnPeak()
    {
        var frames = Enumerable.Range(0, 150).Select(i => i * 0.1).Select(t => (t, (IReadOnlyDictionary<string, double>)new Dictionary<string, double> { ["paper-texture"] = 0.06 })).ToList();

        Assert.Empty(CompositionLinter.Events(frames, [new PlannedEvent("paper-texture", 0, "hold"), new PlannedEvent("paper-texture", 6, "hold")]));
    }

    [Fact]
    public async Task FinalCardMayBeNarrowerThanAStepLine()
    {
        var sample = Sample();
        var narrow = sample with { Css = sample.Css + ".brand { font-size: 60px; width: 420px; }", Js = sample.Js + "Creative.timeline((tl) => { tl.to('.price, .cta', { opacity: 0, duration: 0.2 }, 11.6); });" };

        var errors = await Lint(narrow);

        Assert.DoesNotContain(errors, e => e.Code == "text.hero");
    }

    [Fact]
    public void BlownUpOrCroppedSmallPhotosAreReported()
    {
        static IReadOnlyList<PhotoView> At(params PhotoView[] views) => views;
        var frames = new (double, IReadOnlyList<PhotoView>)[]
        {
            (0, At(new("#card", 336, 200, 2.4, 1), new("#crop", 336, 200, 1, 0.3), new("#big", 1600, 1200, 0.9, 0.4))),
            (0.5, At(new("#card", 336, 200, 2.4, 1), new("#crop", 336, 200, 1, 0.3), new("#big", 1600, 1200, 0.9, 0.4))),
            (1, At(new("#card", 336, 200, 2.4, 1), new("#crop", 336, 200, 1, 0.3), new("#big", 1600, 1200, 0.9, 0.4))),
        };

        var errors = CompositionLinter.Photos(frames);

        Assert.Equal(["#card image.upscaled", "#crop image.cropped"], errors.Select(e => $"{e.Path} {e.Code}"));
    }

    [Theory]
    [InlineData("width: 300px; height: 180px;", null)]
    [InlineData("width: 840px; height: 500px;", "image.upscaled")]
    [InlineData("width: 300px; height: 300px; object-fit: cover;", "image.cropped")]
    public async Task LinterMeasuresHowAPhotoIsShown(string size, string? code)
    {
        var sample = Sample();
        var shown = sample with
        {
            Html = sample.Html + "<img class=\"small\" data-id=\"small\" src=\"assets/small-photo.jpg\" alt=\"\">",
            Css = sample.Css + $".small {{ left: 600px; top: 1400px; {size} }}",
        };

        var errors = await Lint(shown);

        Assert.Equal(code, errors.FirstOrDefault(e => e.Path == "#small" && e.Code.StartsWith("image."))?.Code);
    }

    static IReadOnlyList<(double Time, IReadOnlyList<FrameText> Texts)> Fades(params (string Id, Func<double, double> Opacity)[] tracks) =>
        [.. Enumerable.Range(0, 40).Select(i => i * CompositionLinter.Step).Select(t => (t, (IReadOnlyList<FrameText>)[.. tracks.Select(x => (x.Id, Shown: x.Opacity(t))).Where(x => x.Shown > 0).Select(x => new FrameText(x.Id, null, x.Id, 0, 0, 100, 50, 60, x.Shown < 0.5 ? 1 : x.Shown, Partial: x.Shown < 0.5))]))];

    [Fact]
    public void TextsOfTwoScenesDoNotDissolveIntoEachOther()
    {
        var scenes = new Dictionary<string, int> { ["search-title"] = 1, ["ease-title"] = 2, ["practice-card"] = 3, ["term"] = 4 };
        static double Ramp(double t, double from, double to) => Math.Clamp((t - from) / (to - from), 0, 1);

        var crossfade = CompositionLinter.Crossfades(Fades(
            ("search-title", t => 1 - Ramp(t, 5, 6)),
            ("ease-title", t => Ramp(t, 5.2, 6.2))), scenes);
        var build = CompositionLinter.Crossfades(Fades(
            ("practice-card", t => t >= 2 ? 1 : 0),
            ("term", t => Ramp(t, 4, 4.3))), scenes);
        var clean = CompositionLinter.Crossfades(Fades(
            ("search-title", t => 1 - Ramp(t, 5, 5.3)),
            ("ease-title", t => Ramp(t, 5.4, 5.8))), scenes);

        Assert.Equal("scene.crossfade", Assert.Single(crossfade).Code);
        Assert.Empty(build);
        Assert.Empty(clean);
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

    public static TheoryData<string, string, string, string, string> Broken => new()
    {
        { "", "", "throw new Error('boom');", "composition.error", "js" },
        { "", "", "gsap.to('.hook', { x: 50, duration: 1 });", "composition.stray", "js" },
        { "<img src=\"https://example.com/a.png\" alt=\"\">", "", "", "composition.network", "html" },
        { "<div class=\"loose\">Без идентификатора</div>", ".loose { left: 200px; top: 600px; font-size: 60px; }", "", "text.id", "html" },
        { "", ".brand { left: 20px; }", "", "safeZone.violation", "#brand" },
        { "", ".cta { font-size: 24px; }", "", "text.small", "#cta" },
        { "", ".hook { color: #1E4D36; }", "", "text.contrast", "#hook" },
        { "", ".brand { top: 720px; }", "", "text.overlap", "#brand" },
        { "", ".price { width: 300px; white-space: normal; }", "", "text.wrap", "#price" },
        { "", ".ticker { display: none; }", "", "composition.frozen", "timeline" },
        { "<svg class=\"blob\" data-id=\"blob\" viewBox=\"0 0 10 10\"><circle cx=\"5\" cy=\"5\" r=\"5\" fill=\"#C9A227\"/></svg>", ".blob { left: 108px; top: 690px; width: 300px; height: 140px; }", "", "text.covered", "#price" },
        { "", ".hook { font-size: 30px; }", "", "text.hero", "#hook" },
        { "", "", "Creative.timeline((tl) => { tl.to('.hook', { opacity: 0, duration: 0.1 }, 0.4); });", "text.short", "#hook" },
        { "", ".price .num { font-size: 104px; }", "", "offer.small", "#price" },
        { "", ".cta { font-size: 44px; }", "", "cta.small", "#cta" },
        { "", "", "Creative.timeline((tl) => { tl.to('.price', { opacity: 0, duration: 0.2 }, 6).to('.price', { opacity: 1, duration: 0.2 }, 7.5); });", "frame.empty", "timeline" },
        { "", "", "Creative.timeline((tl) => { tl.to('.brand', { y: -1500, duration: 0.6, ease: 'none' }, 12); });", "motion.fast", "#brand" },
        { "", "", "Creative.timeline((tl) => { tl.to('.brand', { scale: 3, duration: 0.3, ease: 'none' }, 12); });", "motion.zoom", "#brand" },
        { "", "", "Creative.timeline((tl) => { tl.to('.brand', { scale: 1.6, duration: 0.5, ease: 'sine.inOut' }, 12).to('.brand', { scale: 1, duration: 0.5, ease: 'sine.inOut' }, 12.5); });", "motion.pulse", "#brand" },
        { "", ".price { font-size: 42px; }", "", "offer.detail", "#price" },
        { "<div class=\"line l1\" data-id=\"l1\">Первый шаг</div><div class=\"line l2\" data-id=\"l2\">Второй шаг</div><div class=\"line l3\" data-id=\"l3\">Третий шаг</div>",
          ".line { left: 108px; top: 1180px; font: 700 60px/1 \"Manrope\", sans-serif; opacity: 0; }",
          "Creative.timeline((tl) => { [5, 7, 9].forEach((t, i) => tl.to('.l' + (i + 1), { opacity: 1, duration: 0.2 }, t).to('.l' + (i + 1), { opacity: 0, duration: 0.2 }, t + 1.3)); });",
          "layout.repeat", "timeline" },
        { Mark, MarkCss, "Creative.timeline((tl) => { tl.to('.q', { attr: { d: 'M10 90 L90 10' }, duration: 0.8 }, 3); });", "shape.attr", "path.q" },
        { Mark, MarkCss, "Creative.timeline((tl) => { tl.to('.q', { morphSVG: 'M10 90 L90 10', duration: 0.8 }, 3).to('.q', { morphSVG: 'M10 10 L90 90', duration: 0.8 }, 6); });", "shape.repeat", "path.q" },
        { "<div class=\"half\" data-id=\"half\"><span>Первая часть</span> <span class=\"gone\">вторая часть</span></div>", ".half { left: 200px; top: 1050px; font-size: 60px; }", "Creative.timeline((tl) => { tl.to('.gone', { opacity: 0, duration: 0.3 }, 3); });", "text.partial", "#half" },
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

    static MotionReport Motion(int elements = 8, params string[] eases) => new(
        eases.Select((e, i) => new MotionTween("#a", i, 0.5, e, ["y"])).ToList(),
        Enumerable.Range(0, 60).Select(i => new MotionSample(i * 0.25, elements)).ToList());

    [Fact]
    public void RichMotionHasNoNotes()
    {
        Assert.Empty(CompositionLinter.Notes(Motion(8, "expo.out", "back.out(2)", "power3.in", "sine.inOut", "power2.out")));
    }

    [Fact]
    public void MonotoneEasesAreNoted()
    {
        var notes = CompositionLinter.Notes(Motion(8, "power2.out", "power2.out", "power2.out", "power2.out", "expo.out", "none"));

        var note = Assert.Single(notes);
        Assert.Equal("motion.eases", note.Code);
        Assert.Contains("power2.out", note.Message);
    }

    [Fact]
    public void SparseFramesAreNoted()
    {
        var notes = CompositionLinter.Notes(Motion(3, "expo.out", "back.out(2)", "power3.in"));

        Assert.Equal("motion.sparse", Assert.Single(notes).Code);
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
}
