using Creoteca.Render.Capture;
using Creoteca.Render.Dictionaries;
using Creoteca.Render.Model;
using Creoteca.Render.Validation;
using Xunit;

namespace Creoteca.Render.Tests;

public class PresetTests
{
    const string Text = "Цена 41 543 ₽";
    const string Rest = "none|none|none|1|none|none|normal|none|" + Text;
    const string State = "() => { const el = document.querySelector('.p'); const s = getComputedStyle(el); return [s.translate, s.scale, s.rotate, s.opacity, s.filter, s.clipPath, s.letterSpacing, s.backgroundImage, el.textContent].join('|'); }";

    static Composition Probe(string js, string html = $"<div class=\"p\" data-id=\"p\">{Text}</div>") => new("9x16", 15, html,
        ".p { position: absolute; left: 200px; top: 600px; font-size: 60px; color: #fff; }", "Creative.timeline((tl, ctx) => {\n" + js + "\n});");

    static Task<PlayerSession> Open(Composition composition) =>
        PlayerSession.OpenCompositionAsync(composition, Repo.Path("fixtures/scenes"), TestTargets.Get("vk", "9x16", 15));

    static async Task<string> StateAt(PlayerSession session, double seconds)
    {
        await session.SeekAsync(seconds);
        return await session.EvaluateAsync<string>(State);
    }

    public static TheoryData<string> Enter => new(Vocabularies.Default.Enter.Ids);

    public static TheoryData<string> Effects => new(Vocabularies.Default.Effects.Ids);

    [Theory]
    [MemberData(nameof(Enter))]
    public async Task EnterPresetStartsHiddenRestsAndLeaves(string preset)
    {
        await using var session = await Open(Probe($"ctx.enter('.p', '{preset}', {{ at: 1 }}); ctx.exit('.p', '{preset}', {{ at: 6 }});"));

        Assert.Empty(await session.RuntimeErrorsAsync());
        Assert.Equal(Rest, await StateAt(session, 3));
        Assert.NotEqual(Rest, await StateAt(session, 0.5));
        Assert.NotEqual(Rest, await StateAt(session, 10));
        Assert.Equal(Rest, await StateAt(session, 4));
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public async Task EffectChangesTheElementInsideItsWindow(string preset)
    {
        await using var session = await Open(Probe($"ctx.effect('.p', '{preset}', {{ at: 2, duration: 6 }});"));

        Assert.Empty(await session.RuntimeErrorsAsync());
        Assert.NotEqual(await StateAt(session, 1), await StateAt(session, 4.3));
    }

    [Fact]
    public async Task ParametersOverrideTheDefaults()
    {
        await using var session = await Open(Probe("ctx.enter('.p', 'slideUp', { at: 1, duration: 1, ease: 'none', params: { distance: 0.2, fade: false } });"));

        Assert.StartsWith($"0px {0.2 * 1920 / 2}px|none|none|1|", await StateAt(session, 1.5));
    }

    [Theory]
    [InlineData("ctx.enter('.p', 'warp', { at: 1 });", "warp")]
    [InlineData("ctx.enter('.p', 'slideUp', { at: 1, params: { speed: 2 } });", "speed")]
    [InlineData("ctx.effect('.missing', 'sway', { at: 1, duration: 2 });", ".missing")]
    public async Task UnknownPresetOrParameterIsAnError(string js, string expected)
    {
        await using var session = await Open(Probe(js));

        Assert.Contains(await session.RuntimeErrorsAsync(), e => e.Code == "composition.error" && e.Message.Contains(expected));
    }

    [Fact]
    public async Task PresetsWithDefaultsKeepTheMotionRules()
    {
        var all = Vocabularies.Default.Enter.Ids.Select(id => ("enter", id)).Concat(Vocabularies.Default.Effects.Ids.Select(id => ("effect", id))).ToList();
        var html = string.Concat(all.Select((p, i) => $"<div class=\"p\" data-id=\"p{i}\" style=\"top: {150 + i * 85}px\">Проба {i}</div>"));
        var js = string.Join("\n", all.Select((p, i) => p.Item1 == "enter"
            ? FormattableString.Invariant($"ctx.enter('[data-id=p{i}]', '{p.Item2}', {{ at: {0.5 + i * 0.6} }}); ctx.exit('[data-id=p{i}]', '{p.Item2}', {{ at: {13 - i * 0.2} }});")
            : $"ctx.effect('[data-id=p{i}]', '{p.Item2}', {{ at: 1, duration: 12 }});"));
        var composition = Probe(js, html);
        await using var session = await Open(composition);

        var errors = await CompositionLinter.LintAsync(session, composition);

        Assert.DoesNotContain(errors, e => e.Code is "motion.fast" or "motion.zoom" or "motion.pulse" or "composition.error" or "composition.history");
    }
}
