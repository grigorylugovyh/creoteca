using Creoteca.Generation.Runs;
using Creoteca.Generation.Stages;
using Creoteca.Render.Dictionaries;
using Xunit;

namespace Creoteca.Generation.Tests;

public class DirectingTests
{
    static readonly Vocabularies All = Vocabularies.Default;

    [Fact]
    public void SameSeedGivesTheSameChoice() =>
        Assert.Equal(Directing.Choose(All, 42, []), Directing.Choose(All, 42, []));

    [Fact]
    public void EveryAxisAndTheAccentAreChosenFromTheDictionaries()
    {
        var choice = Directing.Choose(All, 7, []);

        Assert.Equal(All.Axes.Keys.Append(Directing.Accent).Order(), choice.Keys.Order());
        foreach (var (axis, variant) in choice.Where(c => c.Key != Directing.Accent))
            Assert.Contains(variant, All.Axes[axis].Ids);
        Assert.Contains(choice[Directing.Accent], SceneDirectionStage.Devices(All).Ids);
    }

    [Fact]
    public void SeedsSpreadOverTheVariants() =>
        Assert.True(Enumerable.Range(0, 40).Select(seed => Directing.Choose(All, seed, [])["opening"]).Distinct().Count() > 1);

    [Theory]
    [InlineData("opening")]
    [InlineData("finale")]
    public void EveryOpeningAndFinaleKeepsTheHeroInTheFrame(string axis)
    {
        foreach (var variant in All.Axes[axis].Entries)
            Assert.Contains("главный предмет", variant.What, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FinaleAroundThePriceNeedsAPrice()
    {
        var withoutPrice = Enumerable.Range(0, 60).Select(seed => Directing.Choose(All, seed, [])["finale"]).ToHashSet();
        var withPrice = Enumerable.Range(0, 60).Select(seed => Directing.Choose(All, seed, [], new HashSet<string> { Directing.Price })["finale"]).ToHashSet();

        Assert.DoesNotContain("price-center", withoutPrice);
        Assert.Contains("price-center", withPrice);
    }

    [Fact]
    public void StruckPriceNeedsAnOldPrice()
    {
        var without = Enumerable.Range(0, 200).Select(seed => Directing.Choose(All, seed, [], new HashSet<string> { Directing.Price })[Directing.Accent]).ToHashSet();
        var with = Enumerable.Range(0, 200).Select(seed => Directing.Choose(All, seed, [], new HashSet<string> { Directing.Price, Directing.OldPrice })[Directing.Accent]).ToHashSet();

        Assert.DoesNotContain("price-strike", without);
        Assert.Contains("price-strike", with);
    }

    [Fact]
    public void VariantsOfTheLastVideosAreLeftOut()
    {
        var recent = new List<IReadOnlyDictionary<string, string>> { Directing.Choose(All, 1, []), Directing.Choose(All, 2, []) };

        for (var seed = 0; seed < 30; seed++)
        {
            var choice = Directing.Choose(All, seed, recent);
            foreach (var axis in All.Axes.Keys.Where(a => All.Axes[a].Entries.Count > recent.Select(r => r[a]).Distinct().Count()))
                Assert.DoesNotContain(choice[axis], recent.Select(r => r[axis]));
        }
    }

    [Fact]
    public void AnAxisWithEveryVariantUsedRecentlyStillGetsOne()
    {
        var recent = new List<IReadOnlyDictionary<string, string>> { new Dictionary<string, string> { ["structure"] = "scenes" }, new Dictionary<string, string> { ["structure"] = "one-scene" } };

        Assert.Contains(Directing.Choose(All, 3, recent)["structure"], All.Axes["structure"].Ids);
    }

    [Fact]
    public void RecentChoicesAreReadFromTheLastSceneDirectionRuns()
    {
        var runs = new RunStore(Path.Combine(Path.GetTempPath(), $"creoteca-runs-{Guid.NewGuid():N}"));
        foreach (var (stage, opening) in new[] { ("SceneDirection", "type-hit"), ("Script", "x"), ("SceneDirection", "photo-close"), ("SceneDirection", "contrast") })
        {
            var run = runs.Start(stage, "scenes", 2, "m", 0.9, new { axes = new Dictionary<string, string> { ["opening"] = opening } });
            run.Complete(true, null);
            Thread.Sleep(20);
        }

        var recent = Directing.Recent(runs);

        Assert.Equal(["contrast", "photo-close"], recent.Select(r => r["opening"]));
    }

    [Fact]
    public void ConflictingVariantsAreNeverChosenTogether()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var choice = Directing.Choose(All, seed, []);
            foreach (var (axis, variant) in choice.Where(c => c.Key != Directing.Accent))
                foreach (var conflict in All.Axes[axis].Find(variant)!.Conflicts ?? [])
                    Assert.NotEqual(conflict, $"{conflict.Split('/')[0]}/{choice[conflict.Split('/')[0]]}");
        }
    }

    [Fact]
    public void ChoiceIsDescribedForThePrompt()
    {
        var choice = Directing.Choose(All, 5, []);

        var text = Directing.Describe(All, choice);

        Assert.Contains(All.AxisNames.Find("opening")!.Name!, text);
        Assert.Contains(All.Axes["opening"].Find(choice["opening"])!.What!, text);
        Assert.Contains(choice[Directing.Accent], text);
    }

    [Fact]
    public void EveryLayoutVariantShowsHowToLayItOut()
    {
        foreach (var variant in All.Axes["layout"].Entries)
        {
            var text = Directing.Describe(All, new Dictionary<string, string> { ["layout"] = variant.Id });

            Assert.False(string.IsNullOrWhiteSpace(variant.How), variant.Id);
            Assert.Contains(variant.How!, text);
        }
    }
}
