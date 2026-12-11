using System.Text.Json;
using Creoteca.Generation.Llm;
using Creoteca.Generation.Stages;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Creoteca.Render.Validation;
using Xunit;

namespace Creoteca.Generation.Tests;

public class SceneCompilerTests(ITestOutputHelper output)
{
    static readonly Dictionary<string, string> Assets = new() { ["image-19"] = "assets/photo-greenhouse.jpg", ["image-16"] = "assets/gallery-1.jpg" };

    static string AssetRoot => Repo.Path("fixtures/scenes");

    public static SceneDirection Plan()
    {
        var plan = JsonSerializer.Deserialize<SceneDirection>(File.ReadAllText(Repo.Path("fixtures/scene-plans/leaf.json")), JsonReply.Options)!;
        var drawn = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(Repo.Path("fixtures/scene-plans/leaf-graphics.json")))!;
        var graphics = plan.Graphics.ToDictionary(g => g.Key, g => g.Value with { Svg = drawn[g.Key].GetProperty("svg").GetString(), Values = drawn[g.Key].GetProperty("values").Clone() });
        return plan with { Graphics = graphics };
    }

    static RenderTarget Target(string format, int duration) =>
        RenderTargets.Resolve(new Targets(["vk"], [format], [duration]), PlatformProfiles.Default).Targets.Single();

    async Task<CompiledScenes> Compile(string format, int duration)
    {
        var compiled = await SceneCompiler.CompileAsync(Plan(), Target(format, duration), AssetRoot, Assets);
        output.WriteLine(string.Join("\n", compiled.Errors));
        return compiled;
    }

    static Task<PlayerSession> Open(CompiledScenes compiled, string format, int duration) =>
        PlayerSession.OpenCompositionAsync(compiled.Composition, AssetRoot, Target(format, duration));

    static async Task<string> TextsAt(PlayerSession session, double seconds) =>
        string.Join(" | ", (await session.InspectAsync(seconds)).Where(t => t.Opacity > 0.5).Select(t => t.Text));

    [Theory]
    [InlineData("Восьмая заповедь · vosmaya-zapoved.ru", "Восьмая заповедь · vosmaya-⁠zapoved.ru")]
    [InlineData("8 (800) 500-01-96", "8 (800) 500-⁠01-⁠96")]
    [InlineData("Средняя компенсация 41 543 ₽", "Средняя компенсация 41 543 ₽")]
    [InlineData("520 000 ₽", "520 000 ₽")]
    [InlineData("до 1 200 000 ₽ за фото", "до 1 200 000 ₽ за фото")]
    [InlineData("50–500 тыс. ₽ и 98%", "50–500 тыс. ₽ и 98%")]
    [InlineData("Работаем по всей стране", "Работаем по всей стране")]
    [InlineData("Покупаете б/у авто?", "Покупаете б/⁠у авто?")]
    [InlineData("далее 800 ₽ каждые 7 дней", "далее 800 ₽ каждые 7 дней")]
    [InlineData("за 5 минут", "за 5 минут")]
    public void DomainsPhonesAndAmountsAreNotBrokenAcrossLines(string text, string unbroken)
    {
        Assert.Equal(unbroken, SceneCompiler.Unbroken(text));
    }

    [Fact]
    public void SheetShowsEachSceneAndTheMiddleOfEachTransition()
    {
        var times = SceneCompiler.Times(Plan(), Target("9x16", 15));

        Assert.Equal([0.4, 1.3, 2.1, 2.5, 3.2, 4.6, 6.1, 6.7, 7.5, 8.7, 10.3, 10.8, 11.6, 12.9, 14.9], times);
    }

    [Fact]
    public async Task SheetIsAContactSheetOfTheCompiledVideo()
    {
        var sheet = await SceneCompiler.SheetAsync(Plan(), Target("1x1", 15), AssetRoot, Assets);

        Assert.True(sheet.Length > 10_000);
    }

    [Fact]
    public async Task ElementSizeComesFromItsLaidOutBoxAndBreakpointsWork()
    {
        var compiled = await Compile("9x16", 15);

        Assert.Contains("#stage { container: frame / size; }", compiled.Composition.Css);
        Assert.Contains("aspect-ratio: auto !important", compiled.Composition.Css);
    }

    [Theory]
    [InlineData("1x1", 486)]
    [InlineData("9x16", 648)]
    public async Task PicturesOfACanvasSceneLiveOutsideTheSafeZoneAndTheHeroIsLarge(string format, double side)
    {
        var plan = Plan();
        plan = plan with
        {
            Scenes = [.. plan.Scenes.Select(s => s.Id != "hook" ? s : s with
            {
                Layout = """.canvas { display: flex; justify-content: flex-end; align-items: flex-end; } .safe { display: flex; align-items: flex-start; } [data-slot="hook-text"] { font-size: 7cqw; color: #F3F0E6; } [data-slot="hook-leaf"] { width: 20cqw; aspect-ratio: 4 / 5; margin: 0 -10cqw -10cqh 0; }""",
            })],
        };

        var compiled = await SceneCompiler.CompileAsync(plan, Target(format, 15), AssetRoot, Assets);

        Assert.Empty(compiled.Errors);
        var leaf = compiled.Elements.Single(e => e.Id == "hook-leaf").Box!;
        var text = compiled.Elements.Single(e => e.Id == "hook-text").Box!;
        var target = Target(format, 15);
        Assert.InRange(Math.Min(leaf.W, leaf.H), side - 0.5, side + 3);
        Assert.InRange(leaf.X + leaf.W, target.Width * 1.1 - 2, target.Width * 1.1 + 2);
        Assert.InRange(leaf.Y + leaf.H, target.Height + target.Height * 0.1 - 2, target.Height + target.Height * 0.1 + 2);
        Assert.True(text.Y < target.Height * 0.5, $"{text.Y}");
    }

    [Fact]
    public async Task SiteSvgIsNeverCroppedAndItsBoxHasItsProportions()
    {
        var plan = Plan();
        var poster = plan.Scenes.Single(s => s.Role == "poster");
        var logo = new SceneElement("poster-wide-logo", "логотип", "бренд", Asset: "image-7", Layer: 2);
        plan = plan with { Scenes = [.. plan.Scenes.Select(s => s != poster ? s : s with { Elements = [.. s.Elements, logo], Layout = s.Layout + """ [data-slot="poster-wide-logo"] { width: 40cqw; aspect-ratio: 4 / 1; }""" })] };
        var assets = new Dictionary<string, string>(Assets) { ["image-7"] = "assets/wide-logo.svg" };

        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, assets);

        var box = compiled.Elements.Single(e => e.Id == "poster-wide-logo").Box!;
        Assert.Equal(6, box.W / box.H, 1);
        await using var session = await Open(compiled, "1x1", 15);
        var fits = await session.EvaluateAsync<string>("() => ['poster-wide-logo', 'hook-bg'].map(id => getComputedStyle(document.querySelector(`[data-id=\"${id}\"] img`)).objectFit).join('|')");
        Assert.Equal("contain|cover", fits);
    }

    [Fact]
    public async Task SmallPictureOfThePictureLayerOverATextGoesIntoTheTextFlow()
    {
        var plan = Plan();
        var poster = plan.Scenes.Single(s => s.Role == "poster");
        var logo = new SceneElement("poster-wide-logo", "логотип", "бренд", Asset: "image-7", Layer: 2);
        var layout = """.canvas { display: flex; align-items: center; justify-content: center; } .safe { display: flex; flex-direction: column; justify-content: center; align-items: center; gap: 2cqh; } [data-slot] { color: #F3F0E6; font-size: 5cqw; } [data-slot="poster-leaf"] { width: 30cqw; aspect-ratio: 1; } [data-slot="poster-price"] { font-size: 9cqw; } [data-slot="poster-wide-logo"] { width: 30cqw; }""";
        plan = plan with { Scenes = [.. plan.Scenes.Select(s => s != poster ? s : s with { Elements = [.. s.Elements, logo], Layout = layout })] };
        var assets = new Dictionary<string, string>(Assets) { ["image-7"] = "assets/wide-logo.svg" };

        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, assets);

        output.WriteLine(string.Join("\n", compiled.Errors));
        Assert.DoesNotContain(compiled.Errors, e => e.Contains("small picture"));
        var placed = compiled.Elements.Single(e => e.Id == "poster-wide-logo").Box!;
        foreach (var text in compiled.Elements.Where(e => e.Text is not null && poster.Elements.Any(p => p.Id == e.Id)))
            Assert.False(placed.X < text.Box!.X + text.Box.W && text.Box.X < placed.X + placed.W && placed.Y < text.Box.Y + text.Box.H && text.Box.Y < placed.Y + placed.H, $"#{text.Id} {text.Box} under the logo {placed}");
        Assert.Contains(compiled.Notes, n => n.Contains("#poster-wide-logo") && n.Contains("text flow"));
    }

    static SceneDirection WithPoster(SceneDirection plan, Func<DirectedScene, DirectedScene> change) =>
        plan with { Scenes = [.. plan.Scenes.Select(s => s.Role == "poster" ? change(s) : s)] };

    [Theory]
    [InlineData("1x1")]
    [InlineData("9x16")]
    public async Task TheLeafPlanHasNoCollisions(string format)
    {
        var compiled = await Compile(format, 15);

        Assert.Empty(compiled.Collisions);
    }

    [Fact]
    public async Task TextThatRunsOntoAnotherTextIsACollision()
    {
        var plan = WithPoster(Plan(), s => s with { Layout = s.Layout + """ .safe { display: grid; place-items: center; } [data-slot="poster-brand"], [data-slot="poster-price"] { grid-area: 2 / 1; }""" });

        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);

        Assert.Contains(compiled.Collisions, c => c.Contains("#poster-price") && c.Contains("#poster-brand"));
    }

    [Fact]
    public async Task PictureUnderATextIsACollisionAtAnyLayer()
    {
        var logo = new SceneElement("poster-wide-logo", "логотип", "бренд", Asset: "image-7", Layer: 0);
        var plan = WithPoster(Plan(), s => s with { Elements = [.. s.Elements, logo], Layout = s.Layout + """ .safe { display: grid; place-items: center; } [data-slot="poster-wide-logo"] { width: 40cqw; } [data-slot="poster-site"], [data-slot="poster-wide-logo"] { grid-area: 4 / 1; }""" });
        var assets = new Dictionary<string, string>(Assets) { ["image-7"] = "assets/wide-logo.svg" };

        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, assets);

        Assert.Contains(compiled.Collisions, c => c.Contains("#poster-site") && c.Contains("#poster-wide-logo"));
    }

    static SceneDirection PhotoOverPosterTexts(string? on) => WithPoster(Plan(), s => s with
    {
        Elements = [.. s.Elements.Where(e => e.Graphic is null).Select(e => e with { On = on }), new SceneElement("poster-photo", "фото", "живые люди", Asset: "image-16", Layer: 1)],
        Layout = s.Layout + """ .canvas { display: flex; align-items: center; justify-content: center; } [data-slot="poster-photo"] { width: 80cqw; aspect-ratio: 1; }""",
    });

    [Fact]
    public async Task PhotoOfThePictureLayerOverATextGoesIntoTheTextFlow()
    {
        var compiled = await SceneCompiler.CompileAsync(PhotoOverPosterTexts(null), Target("1x1", 15), AssetRoot, Assets);

        Assert.Empty(compiled.Collisions);
        Assert.Contains(compiled.Notes, n => n.Contains("#poster-photo") && n.Contains("text flow"));
    }

    [Fact]
    public async Task TextPutOnAPhotoOnPurposeStaysOnIt()
    {
        var compiled = await SceneCompiler.CompileAsync(PhotoOverPosterTexts("poster-photo"), Target("1x1", 15), AssetRoot, Assets);

        Assert.Empty(compiled.Collisions);
        Assert.DoesNotContain(compiled.Notes, n => n.Contains("#poster-photo"));
        Assert.Equal(Target("1x1", 15).Width * 0.8, compiled.Elements.Single(e => e.Id == "poster-photo").Box!.W, 0);
    }

    [Theory]
    [InlineData("1x1")]
    [InlineData("9x16")]
    public async Task PictureThatTheLayoutPutsOutsideTheFrameGoesIntoTheTextFlow(string format)
    {
        var plan = Plan();
        var poster = plan.Scenes.Single(s => s.Role == "poster");
        var logo = new SceneElement("poster-wide-logo", "логотип", "бренд", Asset: "image-7", Layer: 2);
        var layout = """.canvas { display: grid; grid-template-columns: 100%; grid-template-rows: 100%; align-items: end; justify-items: start; } .safe { display: flex; flex-direction: column; justify-content: flex-start; align-items: flex-start; gap: 2cqh; } [data-slot] { color: #F3F0E6; font-size: 5cqw; } [data-slot="poster-leaf"] { grid-area: 1 / 1; width: 30cqw; aspect-ratio: 1; } [data-slot="poster-price"] { font-size: 9cqw; } [data-slot="poster-wide-logo"] { width: 30cqw; }""";
        plan = plan with { Scenes = [.. plan.Scenes.Select(s => s != poster ? s : s with { Elements = [.. s.Elements, logo], Layout = layout })] };
        var assets = new Dictionary<string, string>(Assets) { ["image-7"] = "assets/wide-logo.svg" };
        var target = Target(format, 15);

        var compiled = await SceneCompiler.CompileAsync(plan, target, AssetRoot, assets);

        output.WriteLine(string.Join("\n", compiled.Errors.Concat(compiled.Notes)));
        var box = compiled.Elements.Single(e => e.Id == "poster-wide-logo").Box!;
        var seen = Math.Max(0, Math.Min(box.X + box.W, target.Width) - Math.Max(box.X, 0)) * Math.Max(0, Math.Min(box.Y + box.H, target.Height) - Math.Max(box.Y, 0));
        Assert.True(seen >= box.W * box.H * 0.99, $"logo {box} is not in the frame {target.Width}x{target.Height}");
        Assert.Contains(compiled.Notes, n => n.Contains("#poster-wide-logo") && n.Contains("outside the frame"));
    }

    [Fact]
    public async Task CompiledScenesExposeLaidOutElements()
    {
        var compiled = await Compile("1x1", 30);

        Assert.NotNull(compiled.Elements.Single(e => e.Id == "poster-price").Box);
        Assert.Equal(Plan().Scenes.Sum(s => s.Elements.Count), compiled.Elements.Count);
    }

    [Fact]
    public async Task FifteenSecondsLeaveOutTheThirtyOnlyScenes()
    {
        var compiled = await Compile("9x16", 15);

        Assert.Empty(compiled.Errors);
        Assert.Equal(15, compiled.Composition.Duration);
        Assert.Contains("data-scene=\"offer\"", compiled.Composition.Html);
        Assert.DoesNotContain("data-scene=\"proof\"", compiled.Composition.Html);
    }

    [Fact]
    public async Task EachSceneIsShownInItsOwnTime()
    {
        var compiled = await Compile("9x16", 15);
        await using var session = await Open(compiled, "9x16", 15);

        Assert.Empty(await session.RuntimeErrorsAsync());
        var hook = await TextsAt(session, 1.5);
        var promise = await TextsAt(session, 4.5);
        var offer = await TextsAt(session, 10);
        var poster = await TextsAt(session, 14.5);

        Assert.Contains("Листья в офисе желтеют?", hook);
        Assert.DoesNotContain("Разберём", hook);
        Assert.Contains("Разберём, почему растения грустят", promise);
        Assert.DoesNotContain("Листья", promise);
        Assert.Contains("Онлайн-консультация", offer);
        Assert.Contains("3-day.ru", poster);
    }

    [Fact]
    public async Task ThirtySecondsShiftTheLaterScenes()
    {
        var compiled = await Compile("1x1", 30);
        await using var session = await Open(compiled, "1x1", 30);

        Assert.Contains("data-scene=\"proof\"", compiled.Composition.Html);
        Assert.Contains("Смотрим свет, полив и почву", await TextsAt(session, 8));
        Assert.DoesNotContain("Онлайн-консультация", await TextsAt(session, 8.5));
        Assert.Contains("Онлайн-консультация", await TextsAt(session, 24.5));
    }

    [Fact]
    public async Task GraphicGoesThroughItsStates()
    {
        var compiled = await Compile("9x16", 15);
        await using var session = await Open(compiled, "9x16", 15);
        const string Fill = "() => getComputedStyle(document.querySelector('[data-id=\"hook-leaf\"] [data-part=\"blade\"]')).fill";

        await session.SeekAsync(0.5);
        Assert.Equal("rgb(201, 164, 59)", await session.EvaluateAsync<string>(Fill));
        await session.SeekAsync(2.5);
        Assert.Equal("rgb(94, 158, 90)", await session.EvaluateAsync<string>(Fill));
    }

    [Fact]
    public async Task GraphicStartsInItsStateBeforeItsSceneComesIn()
    {
        var compiled = await Compile("9x16", 30);
        await using var session = await Open(compiled, "9x16", 30);
        const string Ring = "() => getComputedStyle(document.querySelector('[data-id=\"proof-check\"] [data-part=\"ring\"]')).opacity";

        await session.SeekAsync(6.3);

        Assert.Equal("0", await session.EvaluateAsync<string>(Ring));
    }

    [Fact]
    public async Task GraphicInTheWholeFrameCoversATallFrame()
    {
        var plan = Plan();
        plan = plan with { Scenes = [.. plan.Scenes.Select(s => s with { Elements = [.. s.Elements.Select(e => e.Id == "promise-leaf" ? e with { Bleed = true } : e)] })] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("9x16", 15), AssetRoot, Assets);
        await using var session = await Open(compiled, "9x16", 15);

        var fits = await session.EvaluateAsync<string>("() => [...document.querySelectorAll('[data-id] svg')].map(s => s.closest('[data-id]').dataset.id + ':' + s.preserveAspectRatio.baseVal.meetOrSlice).join(' ')");

        Assert.Contains("promise-leaf:2", fits);
        Assert.Contains("hook-leaf:1", fits);
    }

    [Fact]
    public async Task EachInstanceOfAGraphicHasItsOwnIds()
    {
        var plan = Plan();
        var leaf = plan.Graphics["leaf"];
        var svg = leaf.Svg!.Replace("<path data-part=\"vein\"", "<defs><linearGradient id=\"g\"><stop offset=\"0\" stop-color=\"#fff\"/></linearGradient></defs><path data-part=\"vein\" fill=\"url(#g)\"");
        plan = plan with { Graphics = new(plan.Graphics) { ["leaf"] = leaf with { Svg = svg } } };

        var compiled = await SceneCompiler.CompileAsync(plan, Target("9x16", 15), AssetRoot, Assets);
        var html = compiled.Composition.Html;

        foreach (var id in new[] { "hook-leaf", "promise-leaf", "poster-leaf" })
        {
            Assert.Contains($"id=\"{id}-g\"", html);
            Assert.Contains($"fill=\"url(#{id}-g)\"", html);
        }
        Assert.DoesNotContain("id=\"g\"", html);
    }

    [Fact]
    public async Task ElementMovesToItsBoxInTheNextStep()
    {
        var compiled = await Compile("9x16", 30);
        await using var session = await Open(compiled, "9x16", 30);

        var first = await session.RectAsync("proof-check", 9.5);
        var second = await session.RectAsync("proof-check", 12.5);

        Assert.NotNull(first);
        Assert.True(second!.Width > first!.Width * 1.4, $"{first} → {second}");
    }

    [Fact]
    public async Task TextsOfTwoScenesDoNotMeetInATransitionButTheFrameIsNeverLongWithoutText()
    {
        var compiled = await Compile("9x16", 15);
        await using var session = await Open(compiled, "9x16", 15);

        var silent = 0;
        for (var time = 1.8; time < 3.6; time += 0.1)
        {
            var shown = (await session.InspectAsync(time)).Where(t => t.Opacity > 0.1).Select(t => t.Text).ToList();
            Assert.False(shown.Any(t => t.Contains("Листья")) && shown.Any(t => t.Contains("Разберём")), $"both scenes at {time:0.0} s");
            silent = shown.Count == 0 ? silent + 1 : 0;
            Assert.True(silent <= 4, $"no text for {silent / 10.0} s at {time:0.0} s");
        }
    }

    const string Pictures = """
        () => [...document.querySelectorAll('.scene')].filter(s => getComputedStyle(s).display !== 'none')
          .flatMap(s => [...s.querySelectorAll(':scope > [data-id]')])
          .filter(e => e.querySelector('.el > img, .el > svg') && e.offsetWidth * e.offsetHeight >= 0.05 * document.querySelector('#stage').offsetWidth * document.querySelector('#stage').offsetHeight)
          .map(e => { const s = getComputedStyle(e.querySelector('.el')); return `${e.dataset.id}=${s.translate}|${s.scale}|${s.rotate}`; })
        """;

    [Theory]
    [InlineData("1x1", 30)]
    [InlineData("9x16", 15)]
    public async Task EveryPictureMovesWhileItsSceneIsShown(string format, int duration)
    {
        var compiled = await Compile(format, duration);
        await using var session = await Open(compiled, format, duration);

        for (var time = 0.2; time < duration - 0.5; time += 0.5)
        {
            await session.SeekAsync(time);
            var before = await session.EvaluateAsync<string[]>(Pictures);
            await session.SeekAsync(time + 0.3);
            var after = (await session.EvaluateAsync<string[]>(Pictures)).ToHashSet();
            foreach (var still in before.Where(after.Contains))
                Assert.Fail($"{still.Split('=')[0]} stands still from {time:0.0} s to {time + 0.3:0.0} s");
        }
    }

    static async Task<double> ContrastOf(PlayerSession session, string id, double time)
    {
        var text = (await session.InspectAsync(time)).Single(t => t.Id == id);
        var part = new TextPart(text.Text, text.X, text.Y, text.Width, text.Height, text.Luminance, text.FontSize);
        var background = (await session.BackgroundLuminanceAsync(await session.CaptureWithoutTextAsync(time), [part]))[0]!.Value;
        return (Math.Max(text.Luminance!.Value, background) + 0.05) / (Math.Min(text.Luminance!.Value, background) + 0.05);
    }

    [Fact]
    public async Task UnreadableTextTakesTheReadablePaletteColor()
    {
        var plan = Plan();
        var promise = plan.Scenes[1];
        plan = plan with { Scenes = [plan.Scenes[0], promise with { Layout = promise.Layout.Replace("color: #F3F0E6", "color: #2A4A38") }, .. plan.Scenes.Skip(2)] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);
        await using var session = await Open(compiled, "1x1", 15);

        var contrast = await ContrastOf(session, "promise-text", 4);
        Assert.True(contrast >= 3, contrast.ToString());
        Assert.Contains(compiled.Notes, n => n.Contains("#promise-text"));
    }

    [Theory]
    [InlineData("background: #F3F0E6;", 2, false)]
    [InlineData("background: rgba(243, 240, 230, 0.5);", 2, true)]
    [InlineData("background: #F3F0E6;", 0, false)]
    public async Task TextOnAGraphicIsPutOnAPlateByTheCode(string plate, int layer, bool byCode)
    {
        var plan = Plan();
        var hook = plan.Scenes[0];
        hook = hook with { Layout = hook.Layout + $$""" .canvas { display: flex; align-items: center; justify-content: center; } [data-slot="hook-leaf"] { width: 90cqw; } [data-slot="hook-text"] { {{plate}} }""", Elements = [.. hook.Elements.Select(e => e.Id == "hook-text" ? e with { Layer = layer } : e)] };
        plan = plan with { Scenes = [hook, .. plan.Scenes.Skip(1)] };

        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);

        Assert.DoesNotContain(compiled.Errors, e => e.Contains("lies on graphic"));
        Assert.Equal(byCode, compiled.Notes.Any(n => n.Contains("#hook-text") && n.Contains("plate")));
    }

    [Fact]
    public async Task TextHalfOnLightHalfOnDarkGetsAPlate()
    {
        var plan = Plan();
        var promise = plan.Scenes[1];
        plan = plan with { Scenes = [plan.Scenes[0], promise with { Layout = promise.Layout + """ [data-slot="promise-text"] { background: linear-gradient(90deg, #FFFFFF 50%, #000000 50%); }""" }, .. plan.Scenes.Skip(2)] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);

        Assert.Contains(compiled.Notes, n => n.StartsWith("#promise-text: on a"));
    }

    [Fact]
    public async Task RuleOfASceneForAllItsElementsStaysInThatScene()
    {
        var plan = Plan();
        var poster = plan.Scenes[^1];
        plan = plan with { Scenes = [.. plan.Scenes.SkipLast(1), poster with { Layout = poster.Layout + " [data-slot] { color: #FF0000; }" }] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);
        await using var session = await Open(compiled, "1x1", 15);

        await session.SeekAsync(4);
        var color = await session.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('[data-id=\"promise-text\"] > .el')).color");

        Assert.Equal("rgb(243, 240, 230)", color);
    }

    [Fact]
    public async Task TextThatNoPaletteColorMakesReadableGetsAPlate()
    {
        var plan = Plan() with { Palette = new DirectionPalette("#808080", "#8A8A8A", "#767676", []) };
        plan = plan with { Scenes = [.. plan.Scenes.Select(s => s with { Layout = s.Layout.Replace("#F3F0E6", "#8A8A8A") })] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);
        await using var session = await Open(compiled, "1x1", 15);

        var plated = await ContrastOf(session, "promise-text", 4);
        Assert.True(plated >= 3, plated.ToString());
    }

    [Fact]
    public async Task PhotoIsNotDimmedBelowTheFloor()
    {
        var plan = Plan();
        var hook = plan.Scenes[0];
        plan = plan with { Scenes = [hook with { Layout = hook.Layout + """ [data-slot="hook-bg"] { filter: brightness(0.5) saturate(0.8); opacity: .5; }""" }, .. plan.Scenes.Skip(1)] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);
        await using var session = await Open(compiled, "1x1", 15);

        await session.SeekAsync(1);
        var style = await session.EvaluateAsync<string>("() => { const s = getComputedStyle(document.querySelector('[data-id=\"hook-bg\"] > .el')); return s.filter + '|' + s.opacity; }");

        Assert.Equal("brightness(0.8) saturate(0.8)|0.8", style);
    }

    [Fact]
    public async Task TimidCameraIsRaisedToTheCameraSpeed()
    {
        var plan = Plan();
        var hook = plan.Scenes[0];
        var bg = hook.Elements.First(e => e.Id == "hook-bg");
        var timid = bg with { Effects = [bg.Effects![0] with { Params = JsonSerializer.SerializeToElement(new { zoom = 1.01, shift = 0 }) }] };
        plan = plan with { Scenes = [hook with { Elements = [.. hook.Elements.Select(e => e.Id == "hook-bg" ? timid : e)] }, .. plan.Scenes.Skip(1)] };
        var compiled = await SceneCompiler.CompileAsync(plan, Target("1x1", 15), AssetRoot, Assets);
        await using var session = await Open(compiled, "1x1", 15);

        await session.SeekAsync(2);
        var scale = await session.EvaluateAsync<string>("() => getComputedStyle(document.querySelector('[data-id=\"hook-bg\"] > .el')).scale");

        Assert.True(double.Parse(scale, System.Globalization.CultureInfo.InvariantCulture) > 1.02, scale);
    }

    [Theory]
    [InlineData("9x16", 15)]
    [InlineData("1x1", 30)]
    public async Task CompiledVideoHasNoBreakage(string format, int duration)
    {
        var compiled = await Compile(format, duration);
        await using var session = await Open(compiled, format, duration);

        var errors = await CompositionLinter.LintAsync(session, compiled.Composition);

        output.WriteLine(string.Join("\n", errors.Select(e => $"{e.Code}: {e.Message}")));
        Assert.DoesNotContain(errors, e => HardRules.Breakage.Contains(e.Code) || e.Code.StartsWith("motion.") || e.Code == "text.overlap");
    }
}
