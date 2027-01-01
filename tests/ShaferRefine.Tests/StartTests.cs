using Xunit;

namespace ShaferRefine.Tests;

/// <summary>Where the layout search's optimizations start: a screen of random candidates, half from a wide range.</summary>
public class StartTests
{
    private static readonly Layout Sca = new(new[] { "CA", "AC", "AC" }, 0);

    private static Random Seeded(Layout l) => new(l.ToString().Aggregate(17, (h, ch) => h * 31 + ch));

    [Fact]
    public void TheScreenStartsALayoutThatNoDrawFromTheOldRangeCanBuild()
    {
        // The original starts: the first of 20 draws that builds, four times. None builds for S CA AC AC.
        Assert.Empty(Layouts.Starts(new LayoutSettings { Screen = 0 }, Sca, Seeded(Sca), NativeKernel.Available));
        var settings = new LayoutSettings { MinElements = 3, MaxElements = 3 };
        var starts = Layouts.Starts(settings, Sca, Seeded(Sca), NativeKernel.Available);
        Assert.Equal(settings.Starts, starts.Count);
        var c = Layouts.Optimize(settings, Sca);
        Assert.NotNull(c);
        Assert.True(Math.Abs(c!.Distortion) <= settings.MaxDistortion + 1e-6 && c.Length <= settings.MaxLength * settings.Efl + 1e-6);
    }

    [Fact]
    public void TheStartsAreInOrderOfMeritAndNoTwoAreOneLens()
    {
        var settings = new LayoutSettings();
        var layout = new Layout(new[] { "CC", "AC", "AA" }, 1);
        var starts = Layouts.Starts(settings, layout, Seeded(layout), NativeKernel.Available);
        Assert.Equal(settings.Starts, starts.Count);
        var norms = starts.Select(x => Layouts.Evaluate(settings, layout, x)!.Norm).ToList();
        Assert.Equal(norms.OrderBy(v => v), norms);
        for (int i = 0; i < starts.Count; i++)
            for (int j = 0; j < i; j++)
                Assert.True(starts[i].Zip(starts[j]).Max(p => Math.Abs(p.First - p.Second)) > settings.ScreenSpread);
    }

    [Fact]
    public void WithTrialsTheBestOfTheShortOptimizationsGoOn()
    {
        var settings = new LayoutSettings { MinElements = 3, MaxElements = 3, Trials = 6, TrialIterations = 4 };
        var starts = Layouts.Starts(settings, Sca, Seeded(Sca), NativeKernel.Available);
        Assert.InRange(starts.Count, 1, settings.Starts);
        Assert.NotNull(Layouts.Optimize(settings, Sca));
    }
}
