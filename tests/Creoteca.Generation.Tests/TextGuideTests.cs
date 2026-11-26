using Creoteca.Generation.Stages;
using Xunit;

namespace Creoteca.Generation.Tests;

public class TextGuideTests
{
    [Fact]
    public void SceneWithoutAVisibleBackgroundIsNoted()
    {
        var plan = SceneCompilerTests.Plan();
        var hook = plan.Scenes[0];
        var faint = hook with { Layout = hook.Layout + """ [data-slot="hook-bg"] { opacity: 0.12; }""" };
        plan = plan with { Scenes = [faint, .. plan.Scenes.Skip(1)] };

        var notes = TextGuide.Backgrounds(plan).ToList();

        Assert.Contains(notes, n => n.StartsWith("scene hook"));
        Assert.Contains(notes, n => n.StartsWith("scene promise"));
        Assert.DoesNotContain(notes, n => n.StartsWith("scene team"));
    }
}
