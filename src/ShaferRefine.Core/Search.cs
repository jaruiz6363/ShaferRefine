using System.Collections.Concurrent;
using System.Diagnostics;
using AberrationCalculator.Core.Glass;

namespace ShaferRefine;

/// <summary>A glass search over a surface order: every glass marked "*" is tried from the usable catalog glasses.</summary>
public sealed class SearchSettings
{
    public LensSpec Spec { get; set; } = new();
    public string[] Catalogs { get; set; } = GlassSet.DefaultCatalogs;
    public bool IncludeObsolete { get; set; }

    /// <summary>How many combinations, best by the spot of their third-order build, are rebuilt with every target.</summary>
    public int Shortlist { get; set; } = 3000;

    /// <summary>How many to rank.</summary>
    public int Top { get; set; } = 50;

    /// <summary>With buried surfaces: how many of the best monochromatic designs are given buried surfaces.</summary>
    public int BuriedBase { get; set; } = 200;

    /// <summary>A buried surface's second glass must have an index within this of the first's, at the design wavelength.</summary>
    public double BuriedIndexTolerance { get; set; } = 0.01;

    /// <summary>... and an Abbe number differing by at least this, or it does little for the color.</summary>
    public double BuriedMinAbbeSplit { get; set; } = 10;
}

/// <summary>One ranked design: its glasses (one per searched slot), its merit and its color.</summary>
public sealed class Candidate
{
    public required SearchGlass[] Glasses { get; init; }
    public required Design Design { get; init; }

    /// <summary>Real-ray RMS spot radius at best focus, over the field and every wavelength, mm.</summary>
    public required double Rms { get; init; }
    public required double[] FieldRms { get; init; }
    public required ParaxialColor Color { get; init; }
    public int Rank { get; set; }
    public string Ids => string.Join(" / ", Glasses.Select(g => g.Id));
    public double Length => Design.Thickness.Sum();
}

/// <summary>Paraxial color of a design: the shortest wavelength's focus less the longest's, and the same for the
/// full-field image height; mm.</summary>
public readonly record struct ParaxialColor(double Axial, double Lateral);

public sealed class SearchResult
{
    public required SearchSettings Settings { get; init; }
    public required List<Candidate> Ranked { get; init; }
    public required int[] SlotSurfaces { get; init; }
    public required int Usable { get; init; }
    public required long Combinations { get; init; }
    public required long Built { get; init; }
    public required int Shortlisted { get; init; }

    /// <summary>With buried surfaces: the best monochromatic design before them, for comparison.</summary>
    public Candidate? BestWithoutBuried { get; init; }
    public required TimeSpan Elapsed { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

/// <summary>
/// Searches the glasses of a surface order. Once the glasses are chosen, a surface order whose free distances are all
/// solved for targets is one lens; so the search tries every combination, in Shafer's order of work: the monochromatic
/// design first, then color by buried surfaces.
/// <list type="number">
/// <item><b>Monochromatic phase.</b> Buried surfaces are left out (their second glass made the first, their radius
/// targets dropped). Every combination of the other searched glasses is built with third-order spherical aberration
/// standing in for real, and scored by the real-ray spot of that build (<see cref="SpotMerit"/>). The best
/// <see cref="SearchSettings.Shortlist"/> are built properly and judged by real-ray RMS spot at best focus over the field
/// (<see cref="SpotMerit"/>).</item>
/// <item><b>Buried phase</b>, if the order has buried surfaces whose second glass is searched: the best
/// <see cref="SearchSettings.BuriedBase"/> designs are rebuilt with every partner glass for each buried surface (an index
/// within <see cref="SearchSettings.BuriedIndexTolerance"/> of the glass before it, an Abbe number differing by
/// <see cref="SearchSettings.BuriedMinAbbeSplit"/>), every target solved, and judged the same way.</item>
/// </list>
/// </summary>
public static class Search
{
    public static SearchResult Run(SearchSettings settings, GlassCatalog catalog, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        var spec = settings.Spec;
        var notes = new List<string>();
        var left = new List<string>();
        var usable = GlassSet.Usable(catalog, settings.Catalogs, spec.DesignWavelength, spec.Wavelengths, settings.IncludeObsolete, left);
        if (left.Count > 0) notes.Add("left out: " + string.Join("; ", left));

        // Searched buried partners wait for the second phase; the monochromatic phase sees no buried surfaces at all.
        var buried = Enumerable.Range(0, spec.Surfaces.Count).Where(k => spec.Surfaces[k].IsBuried).ToArray();
        var partnerSlots = buried.Where(k => spec.Surfaces[k].Glass == Builder.Any).ToArray();
        var fixedGlass = Builder.ResolveGlasses(spec, catalog);
        var mono = spec.Copy();
        if (buried.Length > 0)
        {
            // A free-radius buried surface becomes a blank plane; one with a role keeps it, with no index break it does nothing.
            mono.Surfaces = spec.Surfaces.Select((s, k) => Array.IndexOf(buried, k) < 0 ? s : new SurfaceSpec
            {
                Role = s.Partner ? s.Role : Role.Buried, Partner = s.Partner, Glass = Builder.Same, Thickness = s.Thickness, Radius = 0,
            }).ToList();
            mono.Targets = spec.Targets.Where(g => !((g.Radius || g.Position) && Array.IndexOf(buried, g.Knob - 1) >= 0)).ToList();
        }
        var monoSlots = Enumerable.Range(0, mono.Surfaces.Count).Where(k => mono.Surfaces[k].Glass == Builder.Any).ToArray();
        if (monoSlots.Length == 0 && partnerSlots.Length == 0) throw new ArgumentException("nothing to search: mark the glasses to search with *");
        double share = buried.Length > 0 ? 0.7 : 1.0;

        // A searched glass that a buried surface follows must have a partner: one near its index, well apart in dispersion.
        // (The glass a buried surface pairs with is the medium before it: walk back over any "=" surfaces to where it is chosen.)
        var paired = buried.Select(k => Builder.Source(spec, k - 1))
            .Where(j => Array.IndexOf(monoSlots, j) >= 0).ToHashSet();
        var partnered = usable.Where(g => usable.Any(p => Math.Abs(p.NDesign - g.NDesign) <= settings.BuriedIndexTolerance
                                                          && Math.Abs(p.Data.Vd - g.Data.Vd) >= settings.BuriedMinAbbeSplit)).ToList();
        if (paired.Count > 0) notes.Add($"{partnered.Count} of {usable.Count} glasses have a buried partner; only they are tried before a buried surface");
        var phase1 = Monochromatic(settings, mono, monoSlots, k => paired.Contains(k) ? partnered : usable, catalog, buried.Length > 0 ? settings.BuriedBase : settings.Top,
            p => progress?.Report(share * p), cancel, out long combos, out long built, out int shortlisted);

        List<Candidate> ranked;
        Candidate? bestMono = null;
        if (buried.Length == 0) ranked = phase1;
        else
        {
            bestMono = phase1.FirstOrDefault();
            ranked = WithBuried(settings, spec, monoSlots, buried, partnerSlots, fixedGlass, phase1, usable, p => progress?.Report(share + (1 - share) * p), cancel, out int tried);
            notes.Add($"buried surfaces: {tried:N0} partner choices tried on the best {phase1.Count} monochromatic designs");
        }
        ranked = ranked.OrderBy(c => c.Rms).Take(settings.Top).ToList();
        for (int i = 0; i < ranked.Count; i++) ranked[i].Rank = i + 1;
        progress?.Report(1.0);
        return new SearchResult
        {
            Settings = settings, Ranked = ranked, SlotSurfaces = monoSlots.Concat(partnerSlots).OrderBy(k => k).Select(k => k + 1).ToArray(),
            Usable = usable.Count, Combinations = combos, Built = built, Shortlisted = shortlisted, BestWithoutBuried = bestMono,
            Elapsed = clock.Elapsed, Notes = notes,
        };
    }

    /// <summary>The monochromatic phase: every combination of the searched glasses, the best <paramref name="keep"/>
    /// by real rays, best first.</summary>
    private static List<Candidate> Monochromatic(SearchSettings settings, LensSpec spec, int[] slots, Func<int, List<SearchGlass>> choicesFor,
        GlassCatalog catalog, int keep, Action<double> progress, CancellationToken cancel, out long combos, out long builtCount, out int shortlisted)
    {
        var fixedGlass = Builder.ResolveGlasses(spec, catalog);
        var choices = slots.Select(choicesFor).ToArray();
        combos = choices.Aggregate(1L, (a, c) => a * c.Count);

        // The quick stand-in: third-order spherical aberration for real.
        var quick = spec.Copy();
        quick.Targets = Builder.ThirdOrderStandIn(spec.Targets);
        quick.Continuation = false;                         // every combination: failures must be fast

        GlassData?[] GlassesFor(int[] pick)
        {
            var g = (GlassData?[])fixedGlass.Clone();
            for (int k = 0; k < g.Length; k++)
            {
                int slot = Array.IndexOf(slots, k);
                if (slot >= 0) g[k] = choices[slot][pick[slot]].Data;
                else if (Builder.Tied(spec, k) is int j) g[k] = j >= 0 ? g[j] : null;
            }
            return g;
        }

        // Stage 1: every combination, scored by the real-ray spot of its third-order build; the best Shortlist kept.
        long built = 0, done = 0;
        var heaps = new ConcurrentBag<PriorityQueue<int[], double>>();
        int outer = slots.Length == 0 ? 1 : choices[0].Count;
        Parallel.For(0, outer, new ParallelOptions { CancellationToken = cancel },
            () => new PriorityQueue<int[], double>(),
            (first, _, heap) =>
            {
                foreach (var pick in Picks(first, choices.Select(c => c.Count).ToArray()))
                {
                    Design d;
                    try { d = Builder.Build(quick, GlassesFor(pick)); }
                    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { continue; }
                    Interlocked.Increment(ref built);
                    if (SpotMerit.Of(d) is not { } quickMerit || !double.IsFinite(quickMerit.Rms)) continue;
                    double score = quickMerit.Rms;
                    heap.Enqueue(pick, -score);
                    if (heap.Count > settings.Shortlist) heap.Dequeue();
                }
                progress(0.8 * Interlocked.Increment(ref done) / outer);
                return heap;
            },
            heap => heaps.Add(heap));
        builtCount = built;
        var shortlist = heaps.SelectMany(h => h.UnorderedItems).OrderByDescending(e => e.Priority).Take(settings.Shortlist)
            .Select(e => e.Element).ToList();
        shortlisted = shortlist.Count;

        // Stage 2: the shortlist built properly and judged by real rays.
        var candidates = new ConcurrentBag<Candidate>();
        int stage2 = 0;
        Parallel.ForEach(shortlist, new ParallelOptions { CancellationToken = cancel }, pick =>
        {
            if (Judge(spec, GlassesFor(pick), pick.Select((i, s) => choices[s][i]).ToArray()) is { } c) candidates.Add(c);
            progress(0.8 + 0.2 * Interlocked.Increment(ref stage2) / Math.Max(1, shortlist.Count));
        });
        return candidates.OrderBy(c => c.Rms).Take(keep).ToList();
    }

    /// <summary>The buried phase: each monochromatic design with every partner glass for each buried surface (the one
    /// given, if it is not searched).</summary>
    private static List<Candidate> WithBuried(SearchSettings settings, LensSpec spec, int[] monoSlots, int[] buried, int[] partnerSlots,
        GlassData?[] fixedGlass, List<Candidate> bases, List<SearchGlass> usable, Action<double> progress, CancellationToken cancel, out int tried)
    {
        var all = monoSlots.Concat(partnerSlots).OrderBy(k => k).ToArray();
        var results = new ConcurrentBag<Candidate>();
        int count = 0, done = 0;
        Parallel.ForEach(bases, new ParallelOptions { CancellationToken = cancel }, b =>
        {
            // Partners for each buried surface: near the index of the glass before it, well apart in dispersion.
            var options = buried.Select(k =>
            {
                if (spec.Surfaces[k].Glass != Builder.Any)
                {
                    var given = fixedGlass[k] ?? b.Design.Glass[k - 1];
                    return given is null ? new List<SearchGlass>() : new List<SearchGlass> { SearchGlass.From(given, spec.DesignWavelength, spec.Wavelengths) };
                }
                var before = b.Design.Glass[k - 1];
                if (before is null) return new List<SearchGlass>();
                double n0 = before.IndexAt(spec.DesignWavelength);
                return usable.Where(g => Math.Abs(g.NDesign - n0) <= settings.BuriedIndexTolerance
                                         && Math.Abs(g.Data.Vd - before.Vd) >= settings.BuriedMinAbbeSplit).ToList();
            }).ToArray();
            foreach (var pick in Product(options.Select(o => o.Count).ToArray()))
            {
                var glass = (GlassData?[])b.Design.Glass.Clone();
                var chosen = new SearchGlass[buried.Length];
                for (int s = 0; s < buried.Length; s++)
                {
                    chosen[s] = options[s][pick[s]];
                    glass[buried[s]] = chosen[s].Data;
                }
                // Every repeat ("=" or "=j") takes its glass again, now the partners are in.
                for (int k = 0; k < glass.Length; k++)
                    if (Builder.Tied(spec, k) is int j) glass[k] = j >= 0 ? glass[j] : null;
                Interlocked.Increment(ref count);
                var ids = all.Select(k => Array.IndexOf(monoSlots, k) is var m and >= 0 ? b.Glasses[m] : chosen[Array.IndexOf(buried, k)]).ToArray();
                if (Judge(spec, glass, ids) is { } c) results.Add(c);
            }
            progress((double)Interlocked.Increment(ref done) / bases.Count);
        });
        tried = count;
        return results.ToList();
    }

    /// <summary>Builds with every target and judges by real rays; null if it cannot be built or a ray fails.</summary>
    private static Candidate? Judge(LensSpec spec, GlassData?[] glass, SearchGlass[] ids)
    {
        try
        {
            var d = Builder.Build(spec, glass);
            if (SpotMerit.Of(d) is { } m && double.IsFinite(m.Rms))
                return new Candidate { Glasses = ids, Design = d, Rms = m.Rms, FieldRms = m.FieldRms, Color = ColorOf(d) };
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { }
        return null;
    }

    /// <summary>Every pick of one glass per slot, slot s ranging over 0 .. <paramref name="sizes"/>[s] - 1, whose first
    /// slot is <paramref name="first"/>.</summary>
    private static IEnumerable<int[]> Picks(int first, int[] sizes)
    {
        if (sizes.Length == 0) { yield return Array.Empty<int>(); yield break; }
        if (sizes.Skip(1).Any(s => s == 0)) yield break;
        var pick = new int[sizes.Length];
        pick[0] = first;
        while (true)
        {
            yield return (int[])pick.Clone();
            int k = sizes.Length - 1;
            while (k > 0 && ++pick[k] == sizes[k]) pick[k--] = 0;
            if (k == 0) yield break;
        }
    }

    /// <summary>Every pick of one index per slot, slot s ranging over 0 .. <paramref name="sizes"/>[s] - 1.</summary>
    private static IEnumerable<int[]> Product(int[] sizes)
    {
        if (sizes.Any(s => s == 0)) yield break;
        var pick = new int[sizes.Length];
        while (true)
        {
            yield return (int[])pick.Clone();
            int k = sizes.Length - 1;
            while (k >= 0 && ++pick[k] == sizes[k]) pick[k--] = 0;
            if (k < 0) yield break;
        }
    }

    /// <summary>Paraxial color of a built design, between its shortest and longest wavelengths.</summary>
    public static ParaxialColor ColorOf(Design d)
    {
        var spec = d.Spec;
        if (spec.Finite)
        {
            // From the axial object point, and from the full-field object point, as the layout search's color is taken.
            var (axial, lateral) = Aberrations.Color(spec, d.Glass, d.StopSurface, d.Thickness, d.Curvature, d.ObjectSlope);
            return new ParaxialColor(axial * d.Efl, lateral * d.Efl * Conjugates.ChiefSlope(d, d.Indices(spec.DesignWavelength)));
        }
        double lo = spec.Wavelengths.Min(), hi = spec.Wavelengths.Max();
        double Focus(double l)
        {
            var (y, u) = Builder.Marginal(spec, d.Indices(l), d.Curvature, d.Thickness);
            return -y / u;
        }
        double Height(double l)
        {
            var n = d.Indices(l);
            var (yb, ub) = Builder.ChiefRay(n, d.StopSurface, d.Thickness, d.Curvature);
            int k = d.Count - 1;
            double u = (n[k] * ub[k] - yb[k] * (n[k + 1] - n[k]) * d.Curvature[k]) / n[k + 1];
            return (yb[k] + d.Thickness[k] * u) * Math.Tan(spec.HalfField * Math.PI / 180);
        }
        return new ParaxialColor(Focus(lo) - Focus(hi), Height(lo) - Height(hi));
    }

    private static double Sq(double v) => v * v;


    /// <summary>Writes the ranked list as CSV; returns the path.</summary>
    public static string WriteCsv(SearchResult r, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var w = new StreamWriter(path);
        w.WriteLine("rank," + string.Join(",", r.SlotSurfaces.Select(k => $"glass_surface{k}"))
                    + ",rms_um," + string.Join(",", new[] { "0", "0.7", "1" }.Select(f => $"rms_{f}field_um"))
                    + ",axial_color_um,lateral_color_um,length_mm");
        foreach (var c in r.Ranked)
            w.WriteLine(string.Join(",", new[] { c.Rank.ToString() }
                .Concat(c.Glasses.Select(g => g.Label.Contains(',') ? $"\"{g.Label}\"" : g.Label))
                .Concat(new[] { c.Rms * 1000 }.Concat(c.FieldRms.Select(v => v * 1000))
                    .Concat(new[] { c.Color.Axial * 1000, c.Color.Lateral * 1000, c.Length }).Select(v => v.ToString("G6")))));
        return path;
    }
}
