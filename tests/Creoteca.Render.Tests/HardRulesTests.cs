using System.Text.RegularExpressions;
using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;
using Creoteca.Render.Validation;

namespace Creoteca.Render.Tests;

public class HardRulesTests
{
    static readonly RenderTarget Target = RenderTargets.Resolve(new Targets(["vk"], ["9x16"], [15]), PlatformProfiles.Load(Repo.Path("platforms"))).Targets.Single();

    [Fact]
    public void EveryErrorTheChecksRaiseHasARuleTheModelReads()
    {
        var sources = new[] { "src/Creoteca.Render/Validation/CompositionLinter.cs", "src/Creoteca.Generation/Stages/CompositionStage.cs", "src/Creoteca.Generation/Stages/PlanLayout.cs" }
            .Select(f => File.ReadAllText(Repo.Path(f)));
        var codes = sources.SelectMany(s => Regex.Matches(s, @"""((?:composition|text|safeZone|offer|motion|shape|layout)\.(?!json)[a-zA-Z]+)""").Select(m => m.Groups[1].Value)).ToHashSet();
        var known = HardRules.Composition(Target).Select(r => r.Code).ToHashSet();

        Assert.NotEmpty(codes);
        Assert.Empty(codes.Except(known));
    }

    [Fact]
    public void RulesCarryTheNumbersOfTheTarget()
    {
        var text = HardRules.Text(HardRules.Composition(Target));

        Assert.Contains("1080×1920", text);
        Assert.Contains(HardRules.SafeZone(Target), text);
        Assert.Contains("960 px в секунду", text);
        Assert.Contains("power2.inOut", text);
        Assert.Contains("480 px в секунду", HardRules.Text(HardRules.Plan(Target)));
        Assert.Contains("3:1", text);
    }
}
