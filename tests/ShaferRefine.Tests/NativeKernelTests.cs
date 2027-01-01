using AberrationCalculator.Core.Glass;
using Xunit;

namespace ShaferRefine.Tests;

/// <summary>The native kernel against the C# code it mirrors. Skipped where the kernel is not built (not Windows, or no
/// CMake and C++ compiler).</summary>
public class NativeKernelTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly GlassCatalog Catalog = CatalogLocator.LoadBundled();

    private static IEnumerable<(Layout Layout, double[] X)> RandomLenses(int elements, int perLayout, int seed, bool finite = false)
    {
        var rng = new Random(seed);
        foreach (var layout in Layouts.All(elements, elements, finite).Where((_, i) => i % 7 == 0))
            for (int s = 0; s < perLayout; s++)
            {
                int k = layout.Elements;
                var x = new double[3 * k];
                for (int i = 0; i < k; i++)
                {
                    x[i] = Math.Log(0.1 + 0.9 * rng.NextDouble());
                    x[k + i] = Math.Log(0.05 * Math.Pow(60, rng.NextDouble()));
                    double f = 0.1 + 0.8 * rng.NextDouble();
                    x[2 * k + i] = Math.Log(f / (1 - f));
                }
                yield return (layout, x);
            }
    }

    private static void AgreeEverywhere(LayoutSettings settings, int elements, int perLayout, int seed)
    {
        int judged = 0, refused = 0;
        foreach (var (layout, x) in RandomLenses(elements, perLayout, seed, settings.Magnification != 0))
        {
            var managed = Layouts.Evaluate(settings, layout, x, weight: 3);
            var native = NativeKernel.Evaluate(settings, layout, x, weight: 3);
            Assert.True((managed is null) == (native is null), $"{layout}: C# {(managed is null ? "refuses" : "judges")} it, the kernel {(native is null ? "refuses" : "judges")} it");
            if (managed is null) { refused++; continue; }
            judged++;
            var (s, r) = native!.Value;
            Assert.Equal(managed.Residuals.Length, r.Length);
            double scale = managed.Residuals.Max(Math.Abs) + 1e-12;
            for (int i = 0; i < r.Length; i++)
                Assert.True(Math.Abs(managed.Residuals[i] - r[i]) <= 1e-9 * scale, $"{layout}, residual {i}: {managed.Residuals[i]} against {r[i]}");
            Assert.Equal(managed.Merit.Rms, s.Rms, 12);
            Assert.Equal(managed.Distortion, s.Distortion, 10);
            Assert.Equal(managed.Length, s.Length, 8);
            Assert.Equal(managed.Violation, s.Violation, 9);
            Assert.Equal(managed.ChiefAngle, s.ChiefAngle, 8);
        }
        Assert.True(judged > 20 && refused > 0, $"{judged} judged, {refused} refused: the sample should have both");
    }

    /// <summary>CI sets SHAFERREFINE_REQUIRE_NATIVE, so that a kernel that did not build or load fails there instead of
    /// the tests below passing on the C# code alone.</summary>
    [Fact]
    public void TheKernelLoadsWhereItIsRequired()
    {
        if (Environment.GetEnvironmentVariable("SHAFERREFINE_REQUIRE_NATIVE") is not ("1" or "true")) return;
        Assert.True(NativeKernel.Available, "the native kernel (sfkernel) did not load");
    }

    [Fact]
    public void TheKernelJudgesEveryLensAsTheCSharpCodeDoes()
    {
        if (!NativeKernel.Available) return;
        AgreeEverywhere(new LayoutSettings(), 3, 12, 11);
        AgreeEverywhere(new LayoutSettings { FNumber = 4, HalfField = 14 }, 4, 6, 12);
    }

    [Fact]
    public void WithACoverGlassAndATelecentricityLimitTooTheyAgree()
    {
        if (!NativeKernel.Available) return;
        var settings = new LayoutSettings
        {
            SlabGlass = Catalog.Find("SCHOTT:N-BK7"), SlabThickness = 2, SlabGap = 0.5, MaxChiefAngle = 6, MaxDistortion = 0.005,
        };
        AgreeEverywhere(settings, 3, 6, 13);
    }

    [Fact]
    public void TheKernelsOptimizationEndsWhereTheCSharpOnesDoesOrBetter()
    {
        if (!NativeKernel.Available) return;
        var managed = new LayoutSettings { MinElements = 3, MaxElements = 3, Engine = Engine.Managed };
        var native = new LayoutSettings { MinElements = 3, MaxElements = 3, Engine = Engine.Native, ExactDerivatives = false };
        foreach (var layout in new[] { new Layout(new[] { "CC", "AC", "AA" }, 1), new Layout(new[] { "CA", "CC", "AC" }, 2) })
        {
            var a = Layouts.Optimize(managed, layout)!;
            var b = Layouts.Optimize(native, layout)!;
            // The same starts and the same arithmetic, but a few last bits apart, so Levenberg-Marquardt may take a slightly
            // different path: the two end within a percent.
            Assert.True(Math.Abs(a.Rms - b.Rms) <= 0.01 * a.Rms, $"{layout}: C# {a.Rms * 1000:F4} um, kernel {b.Rms * 1000:F4} um");
        }
    }

    [Fact]
    public void TheExactJacobianIsTheLimitOfCentralDifferences()
    {
        if (!NativeKernel.Available) return;
        var settings = new LayoutSettings
        {
            SlabGlass = Catalog.Find("SCHOTT:N-BK7"), SlabThickness = 2, SlabGap = 0.5, MaxChiefAngle = 6, MaxDistortion = 0.005,
        };
        ExactAgainstCentral(settings, RandomLenses(3, 12, 21).Concat(RandomLenses(4, 4, 22)));
    }

    /// <summary>Each exact entry against central differences of the kernel's residuals, at each of <paramref name="steps"/>
    /// (the closest counts): with a finite object the residuals carry the noise of one more Newton solve, a few parts in
    /// 1e13, which differences at one step amplify past the tolerance while the exact entry sits within their scatter.</summary>
    private void ExactAgainstCentral(LayoutSettings settings, IEnumerable<(Layout Layout, double[] X)> sample, params double[] steps)
    {
        if (steps.Length == 0) steps = new[] { 1e-6 };
        int lenses = 0, entries = 0, off = 0;
        var worst = new List<string>();
        foreach (var (layout, x) in sample)
        {
            if (NativeKernel.Jacobian(settings, layout, x, weight: 3) is not { } jac) continue;
            lenses++;
            int m = jac.GetLength(0), nv = jac.GetLength(1);
            for (int j = 0; j < nv; j++)
            {
                var central = new List<double[]>();
                foreach (double h in steps)
                {
                    var plus = (double[])x.Clone(); plus[j] += h;
                    var minus = (double[])x.Clone(); minus[j] -= h;
                    if (NativeKernel.Evaluate(settings, layout, plus, 3) is not { } a || NativeKernel.Evaluate(settings, layout, minus, 3) is not { } b
                        || a.Residuals.Length != m || b.Residuals.Length != m) continue;
                    central.Add(Enumerable.Range(0, m).Select(i => (a.Residuals[i] - b.Residuals[i]) / (2 * h)).ToArray());
                }
                if (central.Count == 0) continue;
                double scale = 1e-12;
                for (int i = 0; i < m; i++) scale = Math.Max(scale, Math.Abs(jac[i, j]));
                for (int i = 0; i < m; i++)
                {
                    double fd = central.Select(c => c[i]).MinBy(v => Math.Abs(v - jac[i, j]));
                    entries++;
                    if (Math.Abs(fd - jac[i, j]) > 1e-5 * scale + 1e-4 * Math.Abs(fd))
                    {
                        off++;
                        if (worst.Count < 12) worst.Add($"{layout} var {j} residual {i}/{m}: exact {jac[i, j]:G6}, central {fd:G6}");
                    }
                }
            }
        }
        output.WriteLine($"{lenses} lenses, {entries} entries, {off} apart by more than 1e-5 of their column and 1e-4 of themselves");
        foreach (var s in worst) output.WriteLine(s);
        Assert.True(lenses > 20);
        // A difference that straddles a kink (a limit becoming active, a rim changing ray) differs; those are rare.
        Assert.True(off <= entries / 1000, $"{off} of {entries} entries differ");
    }

    /// <summary>Finite objects: magnifications near and far, the field as an angle and as a height, the lens scaled to the
    /// focal length and to an object-to-image distance, and a cover glass.</summary>
    private static readonly LayoutSettings[] Finite =
    {
        new() { Magnification = -1, FieldIsHeight = true, HalfField = 12, MaxLength = 3 },
        new() { Magnification = -0.2, HalfField = 6, ObjectToImage = 700 },
        new() { Magnification = -4, FieldIsHeight = true, HalfField = 3, FNumber = 8, SlabGlass = Catalog.Find("SCHOTT:N-BK7"), SlabThickness = 1, MaxChiefAngle = 8 },
    };

    [Fact]
    public void WithAFiniteObjectTheKernelJudgesEveryLensAsTheCSharpCodeDoes()
    {
        if (!NativeKernel.Available) return;
        for (int s = 0; s < Finite.Length; s++) AgreeEverywhere(Finite[s], 3, 8, 31 + s);
        AgreeEverywhere(Finite[0], 2, 12, 41);
    }

    [Fact]
    public void WithAFiniteObjectTheKernelsOptimizationEndsWhereTheCSharpOnesDoes()
    {
        if (!NativeKernel.Available) return;
        foreach (var layout in new[] { new Layout(new[] { "AA", "CC", "AC" }, 2), new Layout(new[] { "CA", "CC", "AC" }, 2) })
        {
            var managed = new LayoutSettings { Magnification = -1, FieldIsHeight = true, HalfField = 12, MaxLength = 3, MinElements = 3, MaxElements = 3, Engine = Engine.Managed };
            var native = new LayoutSettings { Magnification = -1, FieldIsHeight = true, HalfField = 12, MaxLength = 3, MinElements = 3, MaxElements = 3, Engine = Engine.Native, ExactDerivatives = false };
            var a = Layouts.Optimize(managed, layout);
            var b = Layouts.Optimize(native, layout);
            Assert.True((a is null) == (b is null), $"{layout}: one optimization ends within the limits, the other not");
            if (a is null) continue;
            Assert.True(Math.Abs(a.Rms - b!.Rms) <= 0.01 * a.Rms, $"{layout}: C# {a.Rms * 1000:F4} um, kernel {b.Rms * 1000:F4} um");
        }
    }

    [Fact]
    public void WithAFiniteObjectTheExactJacobianIsTheLimitOfCentralDifferences()
    {
        if (!NativeKernel.Available) return;
        foreach (var settings in Finite)
            ExactAgainstCentral(settings, RandomLenses(3, 8, 51, finite: true).Concat(RandomLenses(2, 8, 52, finite: true)), 1e-4, 1e-5, 1e-6);
    }
}
