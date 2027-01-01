using AberrationCalculator.Core.Glass;
using Xunit;

namespace ShaferRefine.Tests;

/// <summary>The glass search: its fast merit against AberrationCalculator's analysis, and its ranking against brute force.</summary>
public class SearchTests
{
    private static readonly GlassCatalog Catalog = CatalogLocator.LoadBundled();

    private const string Figure2 = "C SCHOTT:N-LASF40 4, C SCHOTT:N-FK51A 3, S = 3, A air";

    private static LensSpec Spec(string order) => new()
    {
        Efl = 150, FNumber = 5.6, HalfField = 8, Surfaces = Parser.Surfaces(order), Targets = Parser.Targets("lsa:1, petzval:3"),
    };

    [Fact]
    public void TheFastSkewTraceAgreesWithAberrationCalculatorsTrace()
    {
        var d = Builder.Build(Spec(Figure2), Catalog);
        var nD = d.Indices(LensSpec.LambdaD);
        var (yb, _) = Builder.ChiefRay(nD, d.StopSurface, d.Thickness, d.Curvature);
        var a = Analysis.Run(d, Catalog, 2);
        var sys = a.System;
        var n = AberrationCalculator.Core.Glass.IndexResolver.Build(sys, Catalog, LensSpec.LambdaD);
        // The same rays, through the same paraxial entrance pupil, land in the same place.
        foreach (double field in new[] { 0.0, 5.6, 8.0 })
        {
            var par = AberrationCalculator.Core.RayTrace.ParaxialTrace.Trace(sys, n, field);
            foreach (var (px, py) in new[] { (0.0, 1.0), (0.0, -1.0), (0.7, 0.3), (-0.5, -0.5) })
            {
                var mine = SkewTrace.Trace(nD, d.Thickness, d.Curvature, field, px, py, -yb[0], d.Spec.Efl / (2 * d.Spec.FNumber));
                var ac = AberrationCalculator.Core.RayTrace.RealRayTrace.Trace(sys, n, par, field, py, px, false);
                Assert.True(mine.Ok && ac.Ok);
                Assert.Equal(ac.Y, mine.Y, 9);
                Assert.Equal(ac.Z, mine.X, 9);
            }
        }
    }

    [Fact]
    public void TheSearchMeritIsCloseToTheFullAnalysisAtBestFocus()
    {
        var d = Builder.Build(Spec(Figure2), Catalog);
        var fast = SpotMerit.Of(d)!.Value;
        var full = Analysis.Run(d, Catalog, 40);
        for (int f = 0; f < 3; f++)
            Assert.Equal(full.BestSpots[f].Polychromatic, fast.FieldRms[f], 0.05 * full.BestSpots[f].Polychromatic);
    }

    [Fact]
    public void WithEveryBuiltDesignShortlistedTheRankingIsBruteForce()
    {
        var settings = new SearchSettings
        {
            Spec = Spec("C * 4, C * 3, S = 3, A air"), Catalogs = new[] { "MISC", "CORNING_FS" }, Shortlist = 100_000, Top = 100_000,
        };
        var r = Search.Run(settings, Catalog);
        Assert.NotEmpty(r.Ranked);
        Assert.Equal(r.Ranked.Select(c => c.Rms).OrderBy(v => v), r.Ranked.Select(c => c.Rms));

        var usable = GlassSet.Usable(Catalog, settings.Catalogs, LensSpec.LambdaD, settings.Spec.Wavelengths, false);
        var brute = new List<(string Ids, double Rms)>();
        foreach (var a in usable)
            foreach (var b in usable)
            {
                var spec = Spec($"C {a.Id} 4, C {b.Id} 3, S = 3, A air");
                try
                {
                    if (SpotMerit.Of(Builder.Build(spec, Catalog)) is { } m) brute.Add(($"{a.Id} / {b.Id}", m.Rms));
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { }
            }
        brute = brute.OrderBy(x => x.Rms).ToList();
        Assert.Equal(brute.Count, r.Ranked.Count);
        Assert.Equal(brute[0].Ids, r.Ranked[0].Ids);
        for (int i = 0; i < brute.Count; i++) Assert.Equal(brute[i].Rms, r.Ranked[i].Rms, 12);
    }

    [Fact]
    public void BuriedPartnersAreSearchedAfterTheMonochromaticDesign()
    {
        var settings = new SearchSettings
        {
            Spec = new LensSpec
            {
                Efl = 150, FNumber = 5.6, HalfField = 8,
                Surfaces = Parser.Surfaces("C * 2, B * 2, C SCHOTT:N-FK51A 3, S = 3, A air"),
                Targets = Parser.Targets("lsa:1, petzval:4, lateral:r2"),
            },
            Catalogs = new[] { "SCHOTT" }, BuriedBase = 20, Top = 1000,
        };
        var r = Search.Run(settings, Catalog);
        Assert.NotNull(r.BestWithoutBuried);
        Assert.NotEmpty(r.Ranked);
        Assert.Equal(new[] { 1, 2 }, r.SlotSurfaces);
        foreach (var c in r.Ranked)
        {
            // The partner is near the glass before it in index, and well apart in dispersion; lateral color is solved.
            var (before, partner) = (c.Glasses[0], c.Glasses[1]);
            Assert.True(Math.Abs(partner.NDesign - before.NDesign) <= settings.BuriedIndexTolerance);
            Assert.True(Math.Abs(partner.Data.Vd - before.Data.Vd) >= settings.BuriedMinAbbeSplit);
            Assert.True(Math.Abs(c.Color.Lateral) < 1e-7, $"{c.Ids}: lateral color {c.Color.Lateral}");
        }
    }

    [Fact]
    public void ColorIsTheShortestWavelengthsFocusLessTheLongests()
    {
        var d = Builder.Build(Spec(Figure2), Catalog);
        var col = Search.ColorOf(d);
        var (yF, uF) = Builder.Marginal(d.Spec, d.Indices(LensSpec.LambdaF), d.Curvature, d.Thickness);
        var (yC, uC) = Builder.Marginal(d.Spec, d.Indices(LensSpec.LambdaC), d.Curvature, d.Thickness);
        Assert.Equal(-yF / uF - -yC / uC, col.Axial, 12);
    }
}
