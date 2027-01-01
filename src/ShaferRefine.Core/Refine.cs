using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using AberrationCalculator.Core.Glass;

namespace ShaferRefine;

/// <summary>How far the surfaces may leave Shafer's rules, and how the optimizer gets there.</summary>
public sealed class RefineSettings
{
    /// <summary>
    /// The weights of the penalty on leaving the rules, in the order they are used: each step starts from the last one's
    /// lens. The penalty is, for each surface, its change of sag at its rim as a fraction of the rim's height, times the
    /// Shafer lens's spot and the square root of the weight. At weight 1, moving one surface's sag by its whole rim height
    /// costs as much as the Shafer lens's whole spot; at 100, a tenth of the rim does. The last weight, 0, frees the
    /// surfaces entirely.
    /// </summary>
    public double[] Weights { get; set; } = { 1000, 100, 10, 1, 0 };

    /// <summary>Levenberg-Marquardt iterations per weight.</summary>
    public int Iterations { get; set; } = 60;

    /// <summary>Whether the thicknesses and air spaces, and the indices of model glasses, vary with the radii.</summary>
    public bool FreeThickness { get; set; } = true;
    public bool FreeIndex { get; set; } = true;
}

/// <summary>A lens to start the refinement from: a layout's Shafer lens, with model or real glasses.</summary>
public sealed record RefineStart(string Label, Layout Layout, Design Design, double Rms);

/// <summary>The lens at one weight of the penalty.</summary>
public sealed class RefineStep
{
    public required double Weight { get; init; }
    public required Design Design { get; init; }
    public required double Rms { get; init; }
    public required double[] FieldRms { get; init; }
    public required double Distortion { get; init; }
    public required double Length { get; init; }
    public required double BackFocus { get; init; }
    public required double ChiefAngle { get; init; }

    /// <summary>Each lens surface's change of sag at its rim from the Shafer lens, mm (0 at the stop).</summary>
    public required double[] SagChange { get; init; }
    public bool WithinLimits { get; init; }
}

public sealed class RefineCandidate
{
    public required RefineStart Start { get; init; }

    /// <summary>The Shafer lens's roles (C, A, S, B, M, ~ for a buried partner), one per lens surface.</summary>
    public required string[] Roles { get; init; }
    public required List<RefineStep> Path { get; init; }
    public RefineStep Final => Path[^1];
    public int Rank { get; set; }
    public string Order => Layouts.Order(Final.Design);
}

public sealed class RefineResult
{
    public required List<RefineCandidate> Ranked { get; init; }
    public required TimeSpan Elapsed { get; init; }
}

/// <summary>
/// The refinement. A Shafer lens is free of coma and astigmatism by construction, but its radii are fixed by the
/// rules, so only the thicknesses and indices are left to correct everything else. Here every curvature is a variable
/// too, c = c_rule + δ. The optimizer minimizes the real-ray spot at best focus, within the same limits as the layout
/// search, plus a penalty on δ (each surface's change of sag at its rim). The penalty's weight is lowered step by step
/// to zero, so the lens leaves its Shafer form gradually, along a path that is reported, instead of jumping to whatever
/// optimum is nearest. The last surface's curvature is not a variable: it is solved for the focal length at each step,
/// so the lens never needs scaling.
/// </summary>
public static class Refine
{
    public static RefineResult Run(LayoutSettings settings, RefineSettings free, IReadOnlyList<RefineStart> starts,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        var results = new ConcurrentBag<RefineCandidate>();
        int done = 0;
        Parallel.ForEach(starts, new ParallelOptions { CancellationToken = cancel }, s =>
        {
            if (Optimize(settings, free, s) is { } c) results.Add(c);
            progress?.Report((double)Interlocked.Increment(ref done) / starts.Count);
        });
        var ranked = results.OrderBy(c => c.Final.WithinLimits ? 0 : 1).ThenBy(c => c.Final.Rms).ToList();
        for (int i = 0; i < ranked.Count; i++) ranked[i].Rank = i + 1;
        return new RefineResult { Ranked = ranked, Elapsed = clock.Elapsed };
    }

    /// <summary>The lenses to refine: the best <paramref name="n"/> of <paramref name="ranked"/> (best first), and the
    /// best of each number of elements too, so that every size has a refined lens. How good a Shafer lens is hardly tells
    /// how good it gets refined, so the choice is wide rather than only the very best.</summary>
    public static List<T> Pick<T>(IEnumerable<T> ranked, int n, Func<T, int> elements)
    {
        var all = ranked.ToList();
        var picked = all.Take(n).ToList();
        foreach (var best in all.GroupBy(elements).Select(g => g.First()))
            if (!picked.Contains(best)) picked.Add(best);
        return picked;
    }

    /// <summary>The lens surfaces of a design, the cover glass, if any, left out.</summary>
    internal static int LensSurfaces(LayoutSettings settings, Design d) =>
        settings.SlabGlass is not null && settings.SlabThickness > 0 ? d.Count - 2 : d.Count;

    /// <summary>One start through every weight; null if the start itself cannot be judged.</summary>
    public static RefineCandidate? Optimize(LayoutSettings settings, RefineSettings free, RefineStart start)
    {
        var problem = new Problem(settings, free, start.Design);
        if (problem.Start() is not { } x) return null;
        var path = new List<RefineStep>();
        foreach (double w in free.Weights)
        {
            var e = Layouts.Minimize((v, limitWeight) => problem.Evaluate(v, w, limitWeight), x, free.Iterations);
            if (e is null) break;
            x = e.X;
            if (problem.Evaluate(x, w, 1) is not { } final) break;
            path.Add(problem.Step(final, w));
        }
        if (path.Count == 0) return null;
        return new RefineCandidate { Start = start, Roles = problem.Roles, Path = path };
    }

    /// <summary>The variables of one start, and the lens they make.</summary>
    internal sealed class Problem
    {
        private readonly LayoutSettings settings;
        private readonly Design start;
        private readonly int lens;
        private readonly double f;
        private readonly int[] curvatureVar, thicknessVar, indexVar;
        private readonly double[] c0, rim0;
        private readonly int count;
        public readonly string[] Roles;

        public Problem(LayoutSettings settings, RefineSettings free, Design start)
        {
            this.settings = settings;
            this.start = start;
            lens = LensSurfaces(settings, start);
            f = start.Efl;
            c0 = start.Curvature[..lens];
            curvatureVar = new int[lens];
            thicknessVar = new int[lens];
            indexVar = new int[lens];
            int v = 0;
            for (int q = 0; q < lens; q++)
            {
                // The stop is a plane, and the last surface is solved for the focal length.
                curvatureVar[q] = start.Spec.Surfaces[q].Role == Role.Stop || q == lens - 1 ? -1 : v++;
            }
            for (int q = 0; q < lens; q++) thicknessVar[q] = free.FreeThickness && q < lens - 1 ? v++ : -1;
            for (int q = 0; q < lens; q++) indexVar[q] = free.FreeIndex && start.Glass[q] is { } g && g.Catalog == GlassSet.ModelCatalog ? v++ : -1;
            count = v;
            Roles = start.Spec.Surfaces.Take(lens).Select(LensModel.Code).ToArray();
            // The penalty's rims and spot are the start's, fixed, so the penalty is a plain quadratic in the curvatures. The
            // start is judged as rebuilt from its variables, without the cover glass its design already carries.
            var judged = Start() is { } x && Lens(x) is { } d ? Layouts.Judge(settings, d) : null;
            rim0 = judged?.Rims ?? Enumerable.Repeat(f / (2 * settings.FNumber), lens).ToArray();
            rms0 = judged?.Merit.Rms ?? 0;
        }

        /// <summary>The start's spot, mm: the penalty's unit.</summary>
        private readonly double rms0;

        public double[]? Start()
        {
            var x = new double[count];
            for (int q = 0; q < lens; q++)
            {
                if (curvatureVar[q] >= 0) x[curvatureVar[q]] = c0[q] * f;
                if (thicknessVar[q] >= 0)
                {
                    if (!(start.Thickness[q] > 0)) return null;
                    x[thicknessVar[q]] = Math.Log(start.Thickness[q] / f);
                }
                if (indexVar[q] >= 0)
                {
                    double frac = Math.Clamp((start.Glass[q]!.Nd - settings.IndexMin) / (settings.IndexMax - settings.IndexMin), 1e-6, 1 - 1e-6);
                    x[indexVar[q]] = Math.Log(frac / (1 - frac));
                }
            }
            return x;
        }

        /// <summary>The lens of <paramref name="x"/>, at the focal length; with a finite object at the magnification too, the
        /// object moved to hold it, and scaled to the object-to-image distance if that is the one given. Without the cover
        /// glass; null if no curvature of the last surface, or no real object, gives them.</summary>
        public Design? Lens(double[] x)
        {
            var c = new double[lens];
            var t = new double[lens];
            var glass = new GlassData?[lens];
            for (int q = 0; q < lens; q++)
            {
                c[q] = curvatureVar[q] >= 0 ? x[curvatureVar[q]] / f : start.Spec.Surfaces[q].Role == Role.Stop ? 0 : c0[q];
                t[q] = thicknessVar[q] >= 0 ? f * Math.Exp(x[thicknessVar[q]]) : start.Thickness[q];
                glass[q] = indexVar[q] >= 0
                    ? GlassSet.Model(settings.IndexMin + (settings.IndexMax - settings.IndexMin) / (1 + Math.Exp(-x[indexVar[q]])))
                    : start.Glass[q];
            }
            var n = Builder.Indices(glass, start.Spec.DesignWavelength);
            // The last surface bends the ray in parallel at height 1 to the slope −1/f: the focal length is held.
            double y = 1, u = 0;
            for (int q = 0; q < lens - 1; q++)
            {
                u = (n[q] * u - y * (n[q + 1] - n[q]) * c[q]) / n[q + 1];
                y += t[q] * u;
            }
            int last = lens - 1;
            double dn = n[last + 1] - n[last];
            if (Math.Abs(y) < 1e-9 || Math.Abs(dn) < 1e-9) return null;
            c[last] = (n[last] * u + n[last + 1] / f) / (y * dn);
            if (!(Math.Abs(c[last] * f) < 12)) return null;
            double efl = f, distance = double.PositiveInfinity;
            if (!start.Spec.Finite)
                t[last] = y * f;                          // the back focal distance: y / (1/f)
            else
            {
                // With a finite object, the magnification is held too, by the object's distance: the marginal ray's slope
                // out, u' = A + B u0 for a slope u0 in at height 1, gives the magnification u0/u' = m at u0 = m A/(1 − m B).
                double m = start.Spec.Magnification;
                var (_, a0) = Builder.Marginal(start.Spec, n, c, t, 0);
                var (_, a1) = Builder.Marginal(start.Spec, n, c, t, 1);
                double u0 = m * a0 / (1 - m * (a1 - a0));
                if (!(u0 > 0)) return null;
                var (yo, uo) = Builder.Marginal(start.Spec, n, c, t, u0);
                t[last] = -yo / uo;                       // to the image
                distance = 1 / u0;
                // Scaled to the object-to-image distance, if it is the one given; the magnification does not change.
                if (start.Spec.ObjectToImage > 0)
                {
                    double track = distance + t.Sum();
                    if (!(track > 0)) return null;
                    double s = start.Spec.ObjectToImage / track;
                    for (int q = 0; q < lens; q++) { c[q] /= s; t[q] *= s; }
                    distance *= s;
                    efl *= s;
                }
            }
            if (!(t[last] > 0)) return null;

            var spec = start.Spec.Copy();
            spec.Surfaces = Enumerable.Range(0, lens).Select(q => new SurfaceSpec
            {
                Role = start.Spec.Surfaces[q].Role == Role.Stop ? Role.Stop : Role.Fixed,
                IsStop = start.Spec.Surfaces[q].IsStop, Partner = start.Spec.Surfaces[q].Partner,
                Glass = glass[q] is { } g ? Layouts.Id(g) : "", Thickness = t[q], Radius = c[q] == 0 ? 0 : 1 / c[q],
            }).ToList();
            spec.Targets = new List<Target>();
            return new Design
            {
                Spec = spec, Curvature = c, Thickness = t, Glass = glass, StopSurface = start.StopSurface, SolvedThickness = t, Efl = efl,
                ObjectDistance = distance,
            };
        }

        /// <summary>Each lens surface's change of sag at its rim from the start, mm, to first order in the curvature.</summary>
        private double[] SagChange(Design d) =>
            Enumerable.Range(0, lens).Select(q => (d.Curvature[q] - c0[q]) * rim0[q] * rim0[q] / 2).ToArray();

        public Layouts.Evaluation? Evaluate(double[] x, double weight, double limitWeight)
        {
            if (Lens(x) is not { } d || Layouts.Judge(settings, d, weight: limitWeight) is not { } j) return null;
            // Each surface's change of sag as a fraction of its rim, in units of the start's spot.
            double s = Math.Sqrt(weight) * rms0;
            var residuals = j.Residuals.Concat(SagChange(d).Select((v, q) => s * v / rim0[q])).ToArray();
            var indices = d.Glass.Where(g => g is not null).Select(g => g!.Nd).ToArray();
            return new Layouts.Evaluation(x, j.Design, indices, residuals, j.Merit, j.Distortion, j.Length, j.Violation, j.BackFocus, j.ChiefAngle);
        }

        public RefineStep Step(Layouts.Evaluation e, double weight) => new()
        {
            Weight = weight, Design = e.Design, Rms = e.Merit.Rms, FieldRms = e.Merit.FieldRms, Distortion = e.Distortion, Length = e.Length,
            BackFocus = e.BackFocus, ChiefAngle = e.ChiefAngle, SagChange = SagChange(e.Design), WithinLimits = e.Violation <= 1e-4,
        };
    }

    /// <summary>Writes the ranked list as CSV, a row per candidate and weight; returns the path.</summary>
    public static string WriteCsv(RefineResult r, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var w = new StreamWriter(path);
        string F(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
        w.WriteLine("rank,start,layout,start_rms_um,weight,rms_um,rms_0field_um,rms_0.7field_um,rms_1field_um,distortion_percent,length_mm,within_limits,sag_change_um,order");
        foreach (var c in r.Ranked)
            foreach (var s in c.Path)
                w.WriteLine(string.Join(",", c.Rank, c.Start.Label, c.Start.Layout, F(c.Start.Rms * 1000), F(s.Weight), F(s.Rms * 1000),
                    string.Join(",", s.FieldRms.Select(v => F(v * 1000))), F(s.Distortion * 100), F(s.Length), s.WithinLimits,
                    string.Join(" ", s.SagChange.Select(v => F(v * 1000))), $"\"{Layouts.Order(s.Design)}\""));
        return path;
    }
}
