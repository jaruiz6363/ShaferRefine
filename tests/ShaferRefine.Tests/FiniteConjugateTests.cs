using AberrationCalculator.Core.Glass;
using AberrationCalculator.Core.RayTrace;
using Xunit;

namespace ShaferRefine.Tests;

/// <summary>
/// An object at a finite distance: the rules with a diverging marginal ray, the lens scaled to the focal length or to the
/// object-to-image distance, and its rays from the object, all checked against AberrationCalculator's finite trace.
/// </summary>
public class FiniteConjugateTests
{
    private static readonly GlassCatalog Catalog = CatalogLocator.LoadBundled();

    private const string Figure2 = "C SCHOTT:N-LAF2 4, C SCHOTT:N-BK7 3, S SCHOTT:N-BK7 3, A air";

    private static LensSpec Spec(string order, double m, double track = 0, bool height = false, double field = 3, string solve = "") => new()
    {
        Efl = 100, FNumber = 8, HalfField = field, Magnification = m, ObjectToImage = track, FieldIsHeight = height,
        Surfaces = Parser.Surfaces(order), Targets = Parser.Targets(solve),
    };

    [Theory]
    [InlineData(-1.0)]
    [InlineData(-0.25)]
    [InlineData(-3.0)]
    public void TheMagnificationAndFocalLengthAreAberrationCalculatorsToo(double m)
    {
        var d = Builder.Build(Spec(Figure2, m), Catalog);
        var a = Analysis.Run(d, Catalog, 2);
        var n = IndexResolver.Build(a.System, Catalog, LensSpec.LambdaD);
        var par = ParaxialTrace.Trace(a.System, n, d.Spec.HalfField);
        Assert.False(par.InfiniteConjugate);
        Assert.Equal(m, par.Magnification, 9);
        Assert.Equal(100, par.Efl, 9);
        Assert.Equal(100, d.Efl, 9);
    }

    [Fact]
    public void ScaledToTheObjectToImageDistance()
    {
        var d = Builder.Build(Spec(Figure2, -0.5, track: 480), Catalog);
        Assert.Equal(480, d.ObjectDistance + d.Thickness.Sum(), 9);
        var a = Analysis.Run(d, Catalog, 2);
        var n = IndexResolver.Build(a.System, Catalog, LensSpec.LambdaD);
        var par = ParaxialTrace.Trace(a.System, n, 3);
        Assert.Equal(-0.5, par.Magnification, 9);
        Assert.Equal(d.Efl, par.Efl, 9);
    }

    [Fact]
    public void EverySurfaceDoesItsJobAtTheConjugateByAberrationCalculatorsSeidelSums()
    {
        foreach (var (order, solve) in new[] { ("C SCHOTT:N-SK16 1, A@ air", ""), (Figure2, "spherical:1, petzval:3"), (Figure2, "lsa:1, petzval:3") })
        {
            var d = Builder.Build(Spec(order, -0.5, field: 5, solve: solve), Catalog);
            var s = Analysis.Run(d, Catalog, 2).Seidel;
            double scale = new[] { s.S1, s.S4, s.S5 }.SelectMany(v => v).Max(Math.Abs);
            for (int k = 0; k < d.Count; k++)
            {
                int i = k + 1;
                switch (d.Spec.Surfaces[k].Role)
                {
                    case Role.Concentric:
                        Assert.True(Math.Abs(s.S2[i]) + Math.Abs(s.S3[i]) + Math.Abs(s.S5[i]) < 1e-11 * scale, $"{order}: concentric surface {i} has field aberrations");
                        break;
                    case Role.Aplanatic:
                        Assert.True(Math.Abs(s.S1[i]) + Math.Abs(s.S2[i]) + Math.Abs(s.S3[i]) < 1e-11 * scale, $"{order}: aplanatic surface {i} has S1-S3");
                        break;
                }
            }
            Assert.True(Math.Abs(s.TotalS2) < 1e-11 * scale && Math.Abs(s.TotalS3) < 1e-11 * scale, $"{order}: coma or astigmatism left");
            if (solve.StartsWith("spherical")) Assert.True(Math.Abs(s.TotalS1) < 1e-10 * scale);
        }
    }

    [Fact]
    public void TheRealSphericalTargetBringsTheRealMarginalRayFromTheObjectToTheParaxialImage()
    {
        var d = Builder.Build(Spec(Figure2, -0.5, solve: "lsa:1, petzval:3"), Catalog);
        var a = Analysis.Run(d, Catalog, 2);
        var n = IndexResolver.Build(a.System, Catalog, LensSpec.LambdaD);
        var par = ParaxialTrace.Trace(a.System, n, 0);
        // On the paraxial image plane, the rim ray of the axial point crosses the axis.
        var rim = RealRayTrace.Trace(a.System, n, par, 0, 1, 0, false);
        Assert.True(rim.Ok);
        Assert.True(Math.Abs(rim.Y) < 1e-9 * d.Efl, $"the rim ray lands {rim.Y:E2} from the axis");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFastSkewTraceAgreesWithAberrationCalculatorsFiniteTrace(bool height)
    {
        var d = Builder.Build(Spec(Figure2, -0.5, height: height, field: height ? 20 : 4), Catalog);
        var nD = d.Indices(LensSpec.LambdaD);
        var (pz, pr) = Conjugates.Pupil(d, nD);
        var a = Analysis.Run(d, Catalog, 2);
        var sys = a.System;
        var n = IndexResolver.Build(sys, Catalog, LensSpec.LambdaD);
        foreach (double fraction in new[] { 0.0, 0.7, 1.0 })
        {
            double field = fraction * d.Spec.HalfField;
            var par = ParaxialTrace.Trace(sys, n, field);
            foreach (var (px, py) in new[] { (0.0, 1.0), (0.0, -1.0), (0.7, 0.3), (-0.5, -0.5) })
            {
                var (x, y, z, l, m, nn) = Conjugates.Ray(d, fraction, px, py, pz, pr);
                var mine = SkewTrace.Trace(nD, d.Thickness, d.Curvature, x, y, z, l, m, nn);
                // An object height puts AberrationCalculator's object above the axis, where the search puts it below: the
                // same ray mirrored, the pupil point with it.
                var ac = RealRayTrace.Trace(sys, n, par, field, height ? -py : py, px, false);
                Assert.True(mine.Ok && ac.Ok);
                Assert.Equal(height ? -ac.Y : ac.Y, mine.Y, 9);
                Assert.Equal(ac.Z, mine.X, 9);
            }
        }
    }

    [Fact]
    public void TheSearchMeritIsCloseToTheFullAnalysisAtBestFocus()
    {
        var d = Builder.Build(Spec(Figure2, -1, field: 4), Catalog);
        var fast = SpotMerit.Of(d)!.Value;
        var full = Analysis.Run(d, Catalog, 40);
        for (int f = 0; f < 3; f++)
            Assert.Equal(full.BestSpots[f].Polychromatic, fast.FieldRms[f], 0.05 * full.BestSpots[f].Polychromatic);
    }

    [Fact]
    public void AsTheObjectRecedesTheLensBecomesTheOneAtInfinity()
    {
        var far = Builder.Build(Spec(Figure2, -1e-7), Catalog);
        var inf = Builder.Build(Spec(Figure2, 0), Catalog);
        for (int k = 0; k < far.Count; k++)
            Assert.True(Math.Abs(far.Curvature[k] - inf.Curvature[k]) < 1e-5 * Math.Abs(inf.Curvature[k]) + 1e-15, $"surface {k + 1}");
        Assert.Equal(inf.Thickness[^1], far.Thickness[^1], 4);
        Assert.Equal(1e9, far.ObjectDistance, 1e9 * 1e-3);
    }

    [Fact]
    public void TheEntrancePupilIsTheOneAtInfinityAndTheWorkingFNumberGrows()
    {
        // The f-number is the one at infinity, as a lens is marked: at 1:1 the image-side cone is about f/16.
        var d = Builder.Build(Spec(Figure2, -1), Catalog);
        var a = Analysis.Run(d, Catalog, 2);
        Assert.Equal(100 / 8.0, a.System.Aperture.Value, 12);
        double working = Conjugates.WorkingFNumber(d);
        Assert.InRange(working, 12, 24);
        Assert.Equal(1.22 * LensSpec.LambdaD * 1e-3 * working, a.AiryRadius, 12);
    }

    [Fact]
    public void OnlyARealInvertedImageIsBuilt()
    {
        Assert.Throws<ArgumentException>(() => Builder.Build(Spec(Figure2, 0.5), Catalog));
    }

    [Fact]
    public void TheLayoutSearchRunsWithAFiniteObjectAndTriesAFirstAplanaticElement()
    {
        // 4^N (N + 1) layouts of N elements with a near object, 3 · 4^(N−1) (N + 1) with one at infinity.
        Assert.Equal(4 * 2 + 16 * 3, Layouts.All(1, 2, finite: true).Count());
        Assert.Equal(3 * 2 + 12 * 3, Layouts.All(1, 2).Count());
        Assert.Contains(Layouts.All(1, 2, finite: true), l => l.Kinds[0] == "AA");
        var settings = new LayoutSettings
        {
            Efl = 100, FNumber = 8, HalfField = 10, Magnification = -1, FieldIsHeight = true, MinElements = 2, MaxElements = 2,
            Engine = Engine.Auto, Screen = 64, Starts = 2, Iterations = 20, MaxLength = 3,
        };
        var r = Layouts.Run(settings);
        Assert.True(r.Feasible > 0);
        var best = r.Ranked[0];
        Assert.Equal(-1, best.Design.Spec.Magnification);
        // The f-number is the one at infinity; the cone at the image is held to 1.5 times a thin lens's, N(1 − m).
        Assert.True(Conjugates.WorkingFNumber(best.Design) <= 1.5 * 8 * 2 * (1 + 1e-3), $"working f/{Conjugates.WorkingFNumber(best.Design):F1}");
        // The search's figures are the full analysis's, at the conjugate.
        var full = Analysis.Run(best.Design, Catalog, 40);
        Assert.Equal(full.BestSpots.Average(s => s.Polychromatic * s.Polychromatic), best.Rms * best.Rms, 0.1 * best.Rms * best.Rms);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(420.0)]
    public void RefinementHoldsTheMagnificationAndTheFocalLengthOrTheObjectToImageDistance(double track)
    {
        var settings = new LayoutSettings
        {
            Efl = 100, FNumber = 6, HalfField = 8, Magnification = -1, FieldIsHeight = true, ObjectToImage = track, MaxLength = 3,
            MinElements = 2, MaxElements = 2,
        };
        var layout = new Layout(new[] { "CA", "AC" }, 1);
        var shafer = Layouts.Optimize(settings, layout)!;
        // The start is the Shafer lens itself, its object where it was.
        var p = new Refine.Problem(settings, new RefineSettings(), shafer.Design);
        var d0 = p.Lens(p.Start()!)!;
        Assert.Equal(shafer.Design.ObjectDistance, d0.ObjectDistance, 6);
        for (int q = 0; q < d0.Count; q++) Assert.Equal(shafer.Design.Thickness[q], d0.Thickness[q], 6);

        var c = Refine.Optimize(settings, new RefineSettings(), new RefineStart(layout.ToString(), layout, shafer.Design, shafer.Rms))!;
        Assert.True(c.Final.WithinLimits);
        Assert.True(c.Final.Rms < shafer.Rms, $"refined {c.Final.Rms * 1000:F2} um against Shafer's {shafer.Rms * 1000:F2} um");
        var d = c.Final.Design;
        var a = Analysis.Run(d, Catalog, 2);
        var par = ParaxialTrace.Trace(a.System, IndexResolver.Build(a.System, Catalog, d.Spec.DesignWavelength), d.Spec.HalfField);
        Assert.Equal(-1, par.Magnification, 9);
        if (track > 0) Assert.Equal(track, d.ObjectDistance + d.Thickness.Sum(), 6);
        else Assert.Equal(100, par.Efl, 6);
        Assert.Equal(d.Efl, par.Efl, 6);
    }

    private static LensSpec With(LensSpec s, double m, bool height) { var c = s.Copy(); c.Magnification = m; c.FieldIsHeight = height; return c; }

    [Fact]
    public void TheDrawingShowsTheObjectPlaneWhenTheObjectIsNear()
    {
        var spec = new LensSpec
        {
            Efl = 100, FNumber = 8, HalfField = 5, Magnification = -1, FieldIsHeight = true,
            Surfaces = Parser.Surfaces("C MODEL:1.6 5, A air 10, S air 10, A MODEL:1.6 5, C air"),
        };
        var near = LensDrawing.Of(Builder.Build(spec, Catalog));
        Assert.NotNull(near.ObjectZ);
        Assert.Contains("magnification -1", near.ObjectNote);
        // Every ray starts on the object plane, at most the object's height from the axis.
        foreach (var (_, points) in near.Rays)
        {
            Assert.Equal(near.ObjectZ!.Value, points[0].Z, 9);
            Assert.True(Math.Abs(points[0].Y) <= near.ObjectHalf * (1 + 1e-9));
        }
        // Far off, the object is named, not drawn; at infinity, neither.
        var far = LensDrawing.Of(Builder.Build(With(spec, -0.01, true), Catalog));
        Assert.Null(far.ObjectZ);
        Assert.Contains("off the drawing", far.ObjectNote);
        var infinity = LensDrawing.Of(Builder.Build(With(spec, 0, false), Catalog));
        Assert.Null(infinity.ObjectZ);
        Assert.Null(infinity.ObjectNote);
    }

    [Fact]
    public void ALengthLimitShorterThanTheImageDistanceIsPointedOut()
    {
        // At −5 the image lies about 6 f behind the lens: 2 f cannot be met, and nothing is within it.
        var settings = new LayoutSettings { Efl = 150, FNumber = 5.6, HalfField = 8, Magnification = -5, MaxLength = 2, MinElements = 1, MaxElements = 2 };
        var note = Conjugates.ShortLengthNote(settings);
        Assert.NotNull(note);
        Assert.Contains("900 mm", note);
        Assert.Equal(0, Layouts.Run(settings).Feasible);
        // With room, or at 1:1 (the image 2 f behind), or at infinity, nothing is said.
        settings.MaxLength = 9;
        Assert.Null(Conjugates.ShortLengthNote(settings));
        Assert.Null(Conjugates.ShortLengthNote(new LayoutSettings { Magnification = -0.9, MaxLength = 2 }));
        Assert.Null(Conjugates.ShortLengthNote(new LayoutSettings { MaxLength = 0.5 }));
    }
}
