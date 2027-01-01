using AberrationCalculator.Core.Glass;
using Xunit;
using Xunit.Abstractions;

namespace ShaferRefine.Tests;

/// <summary>the refinement: a Shafer lens's radii freed, the penalty on leaving the rules relaxed to zero.</summary>
public class RefineTests(ITestOutputHelper output)
{
    private static readonly GlassCatalog Catalog = CatalogLocator.LoadBundled();

    private static (LayoutSettings Settings, LayoutCandidate Shafer) TwoElements()
    {
        var settings = new LayoutSettings { MinElements = 2, MaxElements = 2, FNumber = 6 };
        var layout = new Layout(new[] { "CC", "AC" }, 1);
        return (settings, Layouts.Optimize(settings, layout)!);
    }

    [Fact]
    public void TheStartIsTheShaferLensItself()
    {
        var (settings, shafer) = TwoElements();
        var p = new Refine.Problem(settings, new RefineSettings(), shafer.Design);
        var d = p.Lens(p.Start()!)!;
        for (int q = 0; q < d.Count; q++)
        {
            Assert.Equal(shafer.Design.Curvature[q] * settings.Efl, d.Curvature[q] * settings.Efl, 9);
            Assert.Equal(shafer.Design.Thickness[q], d.Thickness[q], 7);
        }
        // With every weight's penalty zero at the start, it is judged as the layout search judged it.
        Assert.Equal(shafer.Rms, p.Evaluate(p.Start()!, 1, 1)!.Merit.Rms, 9);
    }

    [Fact]
    public void FreeingTheRadiiImprovesTheSpotWithinTheLimits()
    {
        var (settings, shafer) = TwoElements();
        var free = new RefineSettings();
        var c = Refine.Optimize(settings, free, new RefineStart("CC S AC", shafer.Layout, shafer.Design, shafer.Rms))!;
        output.WriteLine($"Shafer {shafer.Rms * 1000:F3} um; {shafer.Order}");
        foreach (var s in c.Path)
            output.WriteLine($"w {s.Weight,6}: {s.Rms * 1000:F3} um ({string.Join(" / ", s.FieldRms.Select(v => (v * 1000).ToString("F2")))}), "
                             + $"sag change um {string.Join(" ", s.SagChange.Select(v => (v * 1000).ToString("F1")))}, within {s.WithinLimits}");
        Assert.Equal(free.Weights.Length, c.Path.Count);
        Assert.True(c.Final.WithinLimits);
        Assert.True(c.Final.Rms < 0.9 * shafer.Rms, $"refined {c.Final.Rms * 1000:F2} um against Shafer's {shafer.Rms * 1000:F2} um");
        // Each lighter penalty can only help the spot, within rounding of the optimizer's stopping.
        for (int i = 1; i < c.Path.Count; i++) Assert.True(c.Path[i].Rms <= c.Path[i - 1].Rms * 1.02);
        // The heaviest penalty keeps the lens close to Shafer's; the freest moves further.
        Assert.True(c.Path[0].SagChange.Max(Math.Abs) <= c.Final.SagChange.Max(Math.Abs) + 1e-9);
        Assert.Equal(settings.Efl, Efl(c.Final.Design), 6);
    }

    [Fact]
    public void TheRefinedOrderRebuildsTheSameLens()
    {
        var (settings, shafer) = TwoElements();
        var c = Refine.Optimize(settings, new RefineSettings { Weights = new[] { 0.0 }, Iterations = 15 },
            new RefineStart("CC S AC", shafer.Layout, shafer.Design, shafer.Rms))!;
        var d = c.Final.Design;
        var again = Builder.Build(new LensSpec
        {
            Efl = settings.Efl, FNumber = settings.FNumber, HalfField = settings.HalfField, Wavelengths = new[] { LensSpec.LambdaD },
            DesignWavelength = LensSpec.LambdaD, Surfaces = Parser.Surfaces(c.Order),
        }, Catalog);
        // The order gives model indices to four decimals, so the rebuild agrees to a few parts in a million.
        for (int k = 0; k < d.Count; k++) Assert.True(Math.Abs(d.Curvature[k] - again.Curvature[k]) <= 1e-4 * Math.Abs(d.Curvature[k]) + 1e-9, $"surface {k + 1}");
    }

    private static double Efl(Design d)
    {
        var n = d.Indices(d.Spec.DesignWavelength);
        var (_, u) = Builder.Marginal(d.Spec, n, d.Curvature, d.Thickness);
        return -1 / u;
    }

    [Fact]
    public void PickTakesTheBestAndTheBestOfEverySize()
    {
        // (name, elements), best first: the best 2 are both 3-element lenses.
        var ranked = new[] { ("a", 3), ("b", 3), ("c", 2), ("d", 1), ("e", 2), ("f", 1) };
        var picked = Refine.Pick(ranked, 2, r => r.Item2).Select(r => r.Item1).ToArray();
        Assert.Equal(new[] { "a", "b", "c", "d" }, picked);
        Assert.Equal(new[] { "a", "b", "c", "d", "e", "f" }, Refine.Pick(ranked, 10, r => r.Item2).Select(r => r.Item1));
    }
}
