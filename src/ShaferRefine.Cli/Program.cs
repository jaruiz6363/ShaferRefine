using System.Globalization;
using AberrationCalculator.Core.Glass;
using ShaferRefine;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
// Without this, Windows 11 throttles a search running in a background terminal.
WindowsPerformance.DisablePowerThrottling();

const string Usage = """
ShaferRefine: lens synthesis by surface order (after D. Shafer, Proc. SPIE 237, 1980).

  shafer-refine build  --order "<surfaces>" [options]    build one lens
  shafer-refine search --order "<surfaces>" [options]    try every catalog glass where the order says *
  shafer-refine layouts [options]                       every layout of air-spaced singlets at one wavelength

The surface order: surfaces separated by commas, each "ROLE GLASS THICKNESS"
  ROLE       C  concentric about the chief ray      A  aplanatic for the marginal ray
             M  centered on the marginal ray's axial point
             S  a stop plane                         F=radius  a fixed radius
             B  a buried surface (two glasses of one index, different dispersions), radius solved
             a trailing @ puts the stop on that surface
  GLASS      the medium after the surface: CATALOG:NAME, MODEL:index (no dispersion), air, = (the glass before again),
             =j (the glass after surface j again), or * (search it)
  THICKNESS  to the next surface, in any unit (the lens is scaled to --efl); omit on the last
Example, Shafer's Figure 1:   --order "C SCHOTT:N-SK16 1, A@ air"

Options:
  --efl 100          focal length
  --fno 8            f-number
  --hfov 3           half field of view, degrees (with --field-height, the object's height, mm)
  A finite object (the object at infinity without them):
  --mag -0.5         the magnification, negative: a real, inverted image
  --track 480        scale the lens to this object-to-image distance, mm, instead of to --efl
  --field-height     --hfov is the object's height, mm, not the chief ray's angle
                     The f-number is the one at infinity, as a lens is marked: the entrance pupil is --efl/--fno across
                     at every distance, and the cone at the image closes as the object comes in (the working f-number).
  --solve "petzval:2, lsa:1"   solve each aberration by varying the thickness after the surface named:
                     petzval, spherical (third order), lsa (real marginal ray at the paraxial focus), coma, astigmatism, distortion,
                     axial, lateral (paraxial color); rN varies the radius of surface N (a buried surface, B)
  --lambda 0.4861,0.5876,0.6563      wavelengths, um (the middle one is the design wavelength)
  --sa-zone 1        the pupil zone whose real ray lsa brings to the paraxial focus (0.85 balances better)
  --continuation     if the targets cannot be solved directly, bring them to zero in steps (slower to fail)
  --export <folder>  write the lens as .zmx, .seq, .len, .otx, .json and .lhlt
  --catalogs <folder>

Layouts options (model glasses, at the middle --lambda):
  --elements 5       most air-spaced singlets (--min-elements 1)   --starts 4   random starts per layout
  --screen 256       candidates judged per layout, half from a wide range
                     (0: the first of 20 random draws that can be built, the original starts)
  --trials 0         give that many picks --trial-iterations 8 each first, and go on with the best --starts of them
                     (slower: --trials 16 gave 1.70 um over the best 20 at f/6, in 2.5x the time, against 1.78)
  --index 1.45,1.80  the model glasses' index range   --max-distortion 1 (%)   --max-length 2 (focal lengths)
  --min-center 0.01  --min-edge 0.005  --min-bfl 0.1  --min-air 0.005  --min-air-edge 0.005 (focal lengths)
  --cover SCHOTT:N-BK7,1.1,0.5   a cover glass: glass, thickness mm, and gap mm from its back face to the image;
                     the back focus (--min-bfl) is the air path, the cover glass not counted
  --max-cra 5        largest angle, degrees, of the full-field chief ray at the image, either way (image-side telecentricity)
  --max-working-ratio 1.5   with --mag: the working f-number within this times a thin lens's, N(1 - m); 0 for no limit.
                     Without it the search finds lenses whose entrance pupil runs far off, the cone from the object nearly
                     closed. With --track and no --efl, the limits in focal lengths are in a thin lens's for that distance.
  --engine auto      native (the C++ kernel), managed (the C# code), or auto: the kernel if it loads
  --differences      the kernel takes forward-difference Jacobians, as the C# code does, not exact ones
  --color 50         then give the best N layouts (and the best of each size) real glasses and correct their color:
                     one element split by a C~ buried surface (axial color), at most one by an M~ (lateral color)
  --color-lambda 0.4861,0.5876,0.6563   --vendors SCHOTT,OHARA,HOYA,SUMITA,CDGM   --glass-tol 0.03 (index of the model glass)
  --buried-tol 0.01  --abbe-split 10  (the glasses either side of a buried surface)   --color-keep 16 (choices optimized per layout)
  --color-rounds 1   rounds of picking glasses: after the first, the best lenses have theirs picked again and are re-optimized
  --common           only common glasses: those their maker marks preferred, or melts most often (melt frequency 1 or 2)
  --refine 100       then refine the best N lenses and the best of each size (of the color stage, if it ran; else of
                     every layout within the limits, not only --top): their radii are freed from the rules, the
                     penalty on leaving them relaxed in steps: --refine-weights 1000,100,10,1,0  --refine-iterations 60
                     --refine-radii-only (hold the thicknesses and model indices)

Search options:
  --vendors SCHOTT,OHARA,HOYA,SUMITA,CDGM   --obsolete   --shortlist 3000   --top 50
  Buried surfaces (B *): --buried-base 200 (best monochromatic designs given them)
                         --buried-tol 0.01 (index match)   --abbe-split 10 (least Abbe difference)
  --out results      folder for the ranked CSV and exports   --export 5   write the best N
""";

try
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { Console.WriteLine(Usage); return 0; }
    var opt = Options.Parse(args.Skip(1));
    return args[0] switch
    {
        "build" => Build(opt),
        "search" => SearchCommand(opt),
        "layouts" => LayoutsCommand(opt),
        _ => throw new ArgumentException($"unknown command '{args[0]}'; see --help"),
    };
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 2;
}

static int Build(Options opt)
{
    var catalog = LoadCatalog(opt.Get("catalogs", ""));
    var lambdas = opt.GetList("lambda", new[] { LensSpec.LambdaF, LensSpec.LambdaD, LensSpec.LambdaC });
    var fin = Finite(opt);
    var spec = new LensSpec
    {
        Efl = opt.GetD("efl", 100), FNumber = opt.GetD("fno", 8), HalfField = opt.GetD("hfov", 3), Magnification = fin.Mag, ObjectToImage = fin.Track, FieldIsHeight = fin.Height,
        Wavelengths = lambdas, DesignWavelength = lambdas[lambdas.Length / 2], SphericalZone = opt.GetD("sa-zone", 1.0), Continuation = opt.Has("continuation"),
        Surfaces = Parser.Surfaces(opt.Get("order", "") is { Length: > 0 } o ? o : throw new ArgumentException("give --order")),
        Targets = Parser.Targets(opt.Get("solve", "")),
    };
    var d = Builder.Build(spec, catalog);
    var r = Analysis.Run(d, catalog);

    Console.WriteLine($"Surface order {string.Join(" ", spec.Surfaces.Select(LensModel.Code))}: {SpecText(spec.Efl, spec.FNumber, spec.HalfField, spec.Magnification, spec.ObjectToImage, spec.FieldIsHeight)}");
    if (spec.Finite) Console.WriteLine("  " + Conjugates.Describe(d));
    if (spec.Targets.Count > 0)
        Console.WriteLine("Solved: " + string.Join(", ", spec.Targets.Select(t => t.Radius
            ? $"{t.What} by the radius of surface {t.Knob} = {d.Radius(t.Knob - 1):G6}"
            : $"{t.What} by the thickness after surface {t.Knob} = {d.Thickness[t.Knob - 1]:G6}")));
    Console.WriteLine();
    Console.WriteLine("  surf  role        radius       thickness    glass");
    for (int k = 0; k < d.Count; k++)
    {
        var s = spec.Surfaces[k];
        string rad = d.Curvature[k] == 0 ? "inf" : d.Radius(k).ToString("F4");
        Console.WriteLine($"  {k + 1,4}  {s.Role + (k == d.StopSurface ? " (stop)" : ""),-18} {rad,10}  {d.Thickness[k],12:F4}    {(d.Glass[k] is { } g ? $"{g.Catalog}:{g.Name}" : "air")}");
    }
    Console.WriteLine($"  Petzval sum {r.PetzvalSum:E3} /mm (Petzval radius {(Math.Abs(r.PetzvalSum) < 1e-12 ? "inf" : (-1 / r.PetzvalSum).ToString("F1"))} mm)");

    Console.WriteLine();
    Console.WriteLine("Seidel sums by surface (AberrationCalculator): each concentric surface should have no S2, S3, S5; each aplanatic no S1, S2, S3");
    Console.WriteLine("  surf  role        S1 spherical  S2 coma       S3 astig      S4 Petzval    S5 distort    CL axial     CT lateral");
    var sd = r.Seidel;
    for (int k = 0; k < d.Count; k++)
        Console.WriteLine($"  {k + 1,4}  {spec.Surfaces[k].Role,-10}  {sd.S1[k + 1],12:E2}  {sd.S2[k + 1],12:E2}  {sd.S3[k + 1],12:E2}  {sd.S4[k + 1],12:E2}  {sd.S5[k + 1],12:E2}  {sd.CL[k + 1],11:E2}  {sd.CT[k + 1],11:E2}");
    Console.WriteLine($"   sum              {sd.TotalS1,12:E2}  {sd.TotalS2,12:E2}  {sd.TotalS3,12:E2}  {sd.TotalS4,12:E2}  {sd.TotalS5,12:E2}  {sd.TotalCL,11:E2}  {sd.TotalCT,11:E2}");

    Console.WriteLine();
    Console.WriteLine($"Real-ray RMS spot radius on the paraxial image plane, um (Airy radius {r.AiryRadius * 1000:F2} um)");
    Console.WriteLine("  field deg  " + string.Join("  ", spec.Wavelengths.Select(l => $"{l:F4} um".PadLeft(10))) + "  polychromatic");
    foreach (var f in r.Spots)
        Console.WriteLine($"  {f.FieldDeg,9:F3}  " + string.Join("  ", f.PerWavelength.Select(v => (v * 1000).ToString("F2").PadLeft(10))) + $"  {f.Polychromatic * 1000,13:F2}");
    Console.WriteLine($"At best focus, {r.BestFocusShift:F4} mm from the paraxial image:");
    foreach (var f in r.BestSpots)
        Console.WriteLine($"  {f.FieldDeg,9:F3}  " + string.Join("  ", f.PerWavelength.Select(v => (v * 1000).ToString("F2").PadLeft(10))) + $"  {f.Polychromatic * 1000,13:F2}");
    if (r.Vignetted > 0) Console.WriteLine($"  {r.Vignetted} rays failed");
    foreach (var w in r.Warnings) Console.WriteLine("  warning: " + w);

    if (opt.Has("export"))
    {
        var warnings = new List<string>();
        string name = "order_" + string.Join("", spec.Surfaces.Select(LensModel.Code)).Replace("@", "s").Replace("~", "b");
        foreach (var f in Exporters.Write(r.System, catalog, opt.Get("export", "."), name, Exporters.AllFormats, warnings)) Console.WriteLine("  wrote " + f);
        foreach (var w in warnings) Console.WriteLine("  warning: " + w);
    }
    return 0;
}

static int SearchCommand(Options opt)
{
    var catalog = LoadCatalog(opt.Get("catalogs", ""));
    var lambdas = opt.GetList("lambda", new[] { LensSpec.LambdaF, LensSpec.LambdaD, LensSpec.LambdaC });
    var fin = Finite(opt);
    var settings = new SearchSettings
    {
        Spec = new LensSpec
        {
            Efl = opt.GetD("efl", 100), FNumber = opt.GetD("fno", 8), HalfField = opt.GetD("hfov", 3), Magnification = fin.Mag, ObjectToImage = fin.Track, FieldIsHeight = fin.Height,
            Wavelengths = lambdas, DesignWavelength = lambdas[lambdas.Length / 2], SphericalZone = opt.GetD("sa-zone", 1.0), Continuation = opt.Has("continuation"),
            Surfaces = Parser.Surfaces(opt.Get("order", "") is { Length: > 0 } o ? o : throw new ArgumentException("give --order")),
            Targets = Parser.Targets(opt.Get("solve", "")),
        },
        Catalogs = opt.Get("vendors", string.Join(",", GlassSet.DefaultCatalogs)).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToUpperInvariant()).ToArray(),
        IncludeObsolete = opt.Has("obsolete"),
        Shortlist = (int)opt.GetD("shortlist", 3000),
        Top = (int)opt.GetD("top", 50),
        BuriedBase = (int)opt.GetD("buried-base", 200),
        BuriedIndexTolerance = opt.GetD("buried-tol", 0.01),
        BuriedMinAbbeSplit = opt.GetD("abbe-split", 10),
    };
    var spec = settings.Spec;
    Console.WriteLine($"Search: surface order {string.Join(" ", spec.Surfaces.Select(LensModel.Code))}, {SpecText(spec.Efl, spec.FNumber, spec.HalfField, spec.Magnification, spec.ObjectToImage, spec.FieldIsHeight)}; "
                      + (spec.Targets.Count > 0 ? "solving " + string.Join(", ", spec.Targets.Select(t => $"{t.What} by surface {t.Knob}")) : "nothing solved"));
    var r = Search.Run(settings, catalog, new ConsoleProgress());
    Console.WriteLine($"\r  {r.Usable} usable glasses; {r.Combinations:N0} combinations, {r.Built:N0} built; {r.Shortlisted} judged by real rays; {r.Elapsed.TotalSeconds:F1} s");
    foreach (var n in r.Notes) Console.WriteLine("  " + n);
    if (r.BestWithoutBuried is { } m)
        Console.WriteLine($"  best without buried surfaces: {m.Rms * 1000:F2} um RMS ({m.FieldRms[0] * 1000:F2} / {m.FieldRms[1] * 1000:F2} / {m.FieldRms[2] * 1000:F2}), lateral color {m.Color.Lateral * 1000:F1} um, {m.Ids}");
    if (r.Ranked.Count == 0) { Console.WriteLine("No design could be built."); return 1; }

    double airy = 1.22 * spec.DesignWavelength * Working(spec.FNumber, spec.Magnification);
    Console.WriteLine();
    Console.WriteLine($"  rank   RMS spot um at best focus        color um          length  glasses (surfaces {string.Join(", ", r.SlotSurfaces)})");
    Console.WriteLine($"         all   0 fld  0.7 fld  1 fld   axial  lateral   mm      (Airy radius {airy:F2} um)");
    foreach (var c in r.Ranked.Take(25))
        Console.WriteLine($"  {c.Rank,4}  {c.Rms * 1000,6:F2}  {c.FieldRms[0] * 1000,6:F2}  {c.FieldRms[1] * 1000,6:F2}  {c.FieldRms[2] * 1000,6:F2}  {c.Color.Axial * 1000,7:F1}  {c.Color.Lateral * 1000,6:F2}  {c.Length,7:F1}  {c.Ids}");

    string outDir = opt.Get("out", "results");
    Console.WriteLine();
    Console.WriteLine("Ranked list: " + Search.WriteCsv(r, Path.Combine(outDir, "search_" + string.Join("", spec.Surfaces.Select(LensModel.Code)).Replace("@", "s").Replace("~", "b") + ".csv")));
    int export = (int)opt.GetD("export", 5);
    foreach (var c in r.Ranked.Take(export))
    {
        var a = Analysis.Run(c.Design, catalog);
        var warnings = new List<string>();
        string name = $"rank{c.Rank:D3}_" + string.Join("_", c.Glasses.Select(g => Safe(g.Data.Name)));
        Exporters.Write(a.System, catalog, Path.Combine(outDir, name), name, Exporters.AllFormats, warnings);
        if (c.Rank == 1)
            Console.WriteLine($"Rank 1 by AberrationCalculator's trace: RMS spot at best focus {string.Join(" / ", a.BestSpots.Select(s => (s.Polychromatic * 1000).ToString("F2")))} um at 0 / 0.7 / 1 field");
        foreach (var w in warnings) Console.WriteLine($"  {name}: {w}");
    }
    if (export > 0) Console.WriteLine($"Exported the best {Math.Min(export, r.Ranked.Count)} to {Path.GetFullPath(outDir)}");
    return 0;
}

static int LayoutsCommand(Options opt)
{
    var lambdas = opt.GetList("lambda", new[] { LensSpec.LambdaD });
    var range = opt.GetList("index", new[] { 1.45, 1.80 });
    var settings = new LayoutSettings
    {
        Efl = opt.GetD("efl", 150), FNumber = opt.GetD("fno", 5.6), HalfField = opt.GetD("hfov", 8),
        Wavelength = lambdas[lambdas.Length / 2],
        MinElements = (int)opt.GetD("min-elements", 1), MaxElements = (int)opt.GetD("elements", 5),
        IndexMin = range[0], IndexMax = range[^1],
        Starts = (int)opt.GetD("starts", 4),
        MaxDistortion = opt.GetD("max-distortion", 1) / 100, MaxLength = opt.GetD("max-length", 2),
        MinCenter = opt.GetD("min-center", 0.01), MinEdge = opt.GetD("min-edge", 0.005), MinBackFocus = opt.GetD("min-bfl", 0.1), MinAirCenter = opt.GetD("min-air", 0.005),
        MinAirEdge = opt.GetD("min-air-edge", 0.005),
        Top = (int)opt.GetD("top", 50),
        Engine = Enum.Parse<Engine>(opt.Get("engine", "auto"), ignoreCase: true),
        Screen = (int)opt.GetD("screen", 256),
        ExactDerivatives = !opt.Has("differences"),
        Trials = (int)opt.GetD("trials", 0), TrialIterations = (int)opt.GetD("trial-iterations", 8),
    };
    var catalog = LoadCatalog(opt.Get("catalogs", ""));
    if (opt.Has("cover"))
    {
        // --cover GLASS,THICKNESS[,GAP]: a plane cover glass, THICKNESS mm, its back face GAP mm (0.5) in front of the image.
        var parts = opt.Get("cover", "").Split(',', StringSplitOptions.TrimEntries);
        settings.SlabGlass = catalog.Find(parts[0]) ?? throw new ArgumentException($"--cover: glass '{parts[0]}' not found; name it CATALOG:NAME");
        settings.SlabThickness = parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : throw new ArgumentException("--cover: give GLASS,THICKNESS[,GAP]");
        if (parts.Length > 2) settings.SlabGap = double.Parse(parts[2], CultureInfo.InvariantCulture);
    }
    settings.MaxChiefAngle = opt.GetD("max-cra", 0);
    var fin = Finite(opt);
    settings.Magnification = fin.Mag;
    settings.ObjectToImage = fin.Track;
    settings.FieldIsHeight = fin.Height;
    settings.MaxWorkingFNumberRatio = opt.GetD("max-working-ratio", settings.MaxWorkingFNumberRatio);
    // Scaled to an object-to-image distance, the lens has no focal length given: the limits in focal lengths are then in
    // a thin lens's for that distance and magnification, unless --efl names the unit.
    if (fin.Track > 0 && !opt.Has("efl")) settings.Efl = Conjugates.NominalFocalLength(fin.Mag, fin.Track);
    Console.WriteLine($"Layouts: {settings.MinElements} to {settings.MaxElements} air-spaced singlets, {SpecText(settings.Efl, settings.FNumber, settings.HalfField, settings.Magnification, settings.ObjectToImage, settings.FieldIsHeight)}, "
                      + $"{settings.Wavelength} um; model glasses {settings.IndexMin}-{settings.IndexMax}; distortion within {settings.MaxDistortion * 100}%, length within {settings.MaxLength} f, "
                      + $"back focus at least {settings.MinBackFocus} f"
                      + (settings.SlabGlass is { } cg && settings.SlabThickness > 0 ? $"; cover glass {Layouts.Id(cg)} {settings.SlabThickness} mm, {settings.SlabGap} mm from the image" : "")
                      + (settings.MaxChiefAngle != 0 ? $"; chief ray within ±{Math.Abs(settings.MaxChiefAngle)} deg at the image" : ""));
    var r = Layouts.Run(settings, new ConsoleProgress());
    Console.WriteLine($"\r  {r.Layouts:N0} layouts, {r.Feasible:N0} within the limits; {r.Elapsed.TotalSeconds:F1} s, {(settings.Engine != Engine.Managed && Layouts.NativeAvailable ? "native kernel" : "C# code")}");
    if (Conjugates.ShortLengthNote(settings) is { } shortLength) Console.WriteLine("  note: " + shortLength.Replace("max length", "--max-length"));
    if (r.Ranked.Count == 0) { Console.WriteLine("No layout could be built within the limits."); return 1; }

    double airy = 1.22 * settings.Wavelength * Working(settings.FNumber, settings.Magnification);
    void Row(string label, LayoutCandidate c) =>
        Console.WriteLine($"  {label,4}  {c.Rms * 1000,6:F2}  {c.FieldRms[0] * 1000,6:F2}  {c.FieldRms[1] * 1000,6:F2}  {c.FieldRms[2] * 1000,6:F2}  {c.Distortion * 100,6:F2}  {c.Length,6:F1}  {c.Layout,-22}  {string.Join(" ", c.Indices.Select(v => v.ToString("F3")))}");
    string head = $"         all   0 fld  0.7 fld  1 fld      %      mm  (Airy radius {airy:F2} um)";
    Console.WriteLine();
    Console.WriteLine("  best of each size: RMS spot um at best focus   distortion  length  layout                  indices");
    Console.WriteLine(head);
    foreach (var (k, c) in r.BestByElements) Row($"{k} el", c);
    Console.WriteLine();
    Console.WriteLine("  rank  RMS spot um at best focus   distortion  length  layout                  indices");
    Console.WriteLine(head);
    foreach (var c in r.Ranked.Take(25)) Row(c.Rank.ToString(), c);

    string outDir = opt.Get("out", "results");
    Console.WriteLine();
    Console.WriteLine("Ranked list: " + Layouts.WriteCsv(r, Path.Combine(outDir, "layouts.csv")));
    int export = (int)opt.GetD("export", 5);
    var picks = r.Ranked.Take(export).Concat(r.BestByElements.Values).Distinct();
    foreach (var c in picks)
    {
        var a = Analysis.Run(c.Design, catalog);
        var warnings = new List<string>();
        string name = (c.Rank > 0 ? $"rank{c.Rank:D3}_" : $"best{c.Layout.Elements}_") + c.Layout.ToString().Replace(" ", "-");
        Exporters.Write(a.System, catalog, Path.Combine(outDir, name), name, Exporters.AllFormats, warnings);
        Console.WriteLine($"  {name}: AberrationCalculator's trace, RMS spot at best focus {string.Join(" / ", a.BestSpots.Select(s => (s.Polychromatic * 1000).ToString("F2")))} um");
        if (a.Design.Spec.Finite) Console.WriteLine("    " + Conjugates.Describe(a.Design));
        foreach (var w in warnings) Console.WriteLine($"    {w}");
    }
    Console.WriteLine($"Exported to {Path.GetFullPath(outDir)}");

    if (!opt.Has("color"))
        return opt.Has("refine") ? RefineStage(opt, settings, catalog, Refine.Pick(r.All, (int)opt.GetD("refine", 100), c => c.Layout.Elements).Select(c => new RefineStart(c.Layout.ToString(), c.Layout, c.Design, c.Rms)).ToList(), outDir, export) : 0;
    settings.ColorLayouts = (int)opt.GetD("color", 50);
    var colorLambdas = opt.GetList("color-lambda", settings.ColorWavelengths);
    settings.ColorWavelengths = colorLambdas;
    if (opt.Has("vendors")) settings.Catalogs = opt.Get("vendors", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    settings.GlassIndexTolerance = opt.GetD("glass-tol", settings.GlassIndexTolerance);
    settings.PairIndexTolerance = opt.GetD("buried-tol", settings.PairIndexTolerance);
    settings.PairMinAbbeSplit = opt.GetD("abbe-split", settings.PairMinAbbeSplit);
    settings.ColorKeep = (int)opt.GetD("color-keep", settings.ColorKeep);
    settings.ColorRounds = (int)opt.GetD("color-rounds", settings.ColorRounds);
    if (opt.Has("common"))
    {
        string folder = opt.Get("catalogs", "") is { Length: > 0 } given ? given : CatalogLocator.Find() ?? "";
        var melt = GlassSet.MeltFrequencies(folder);
        settings.GlassFilter = g => GlassSet.IsCommon(g, melt);
    }
    var bases = r.Ranked.Take(settings.ColorLayouts).Concat(r.BestByElements.Values).Distinct().ToList();
    Console.WriteLine();
    Console.WriteLine($"Color: {bases.Count} layouts given real glasses ({string.Join(",", settings.Catalogs)}{(opt.Has("common") ? ", common glasses only" : "")}, index within {settings.GlassIndexTolerance}), "
                      + (colorLambdas.Distinct().Count() > 1 ? "a C~ buried surface for axial color and at most one M~ for lateral; "
                                                             : "one wavelength, so single glasses, the nearest in index, and no buried surfaces; ")
                      + $"{string.Join(", ", colorLambdas)} um");
    var cr = LayoutColor.Run(settings, bases, catalog, new ConsoleProgress());
    Console.WriteLine($"\r  {cr.Usable} glasses; {cr.Screened:N0} glass choices screened by paraxial color, {cr.Optimized} optimized by real rays, "
                      + $"{cr.Ranked.Count} within the limits; {cr.Elapsed.TotalSeconds:F1} s");
    if (cr.Ranked.Count == 0) { Console.WriteLine("No colored lens within the limits."); return 1; }
    double airyC = 1.22 * colorLambdas[colorLambdas.Length / 2] * Working(settings.FNumber, settings.Magnification);
    void ColorRow(string label, ColorCandidate c) =>
        Console.WriteLine($"  {label,4}  {c.Rms * 1000,6:F2}  {c.FieldRms[0] * 1000,6:F2}  {c.FieldRms[1] * 1000,6:F2}  {c.FieldRms[2] * 1000,6:F2}  "
                          + $"{c.AxialColor * 1000,7:F1}  {c.LateralColor * 1000,6:F2}  {c.Distortion * 100,6:F2}  {c.Length,6:F1}  {c.Layout,-18}  {c.Glasses}");
    string colorHead = $"         all   0 fld  0.7 fld  1 fld   axial  lateral   dist  length   (Airy radius {airyC:F2} um; color in um)";
    Console.WriteLine();
    Console.WriteLine("  best glasses for each layout: polychromatic RMS spot um at best focus");
    Console.WriteLine(colorHead);
    var bestPerLayout = cr.Ranked.GroupBy(c => c.Layout.ToString()).Select(g => g.First()).OrderBy(c => c.Rms).ToList();
    foreach (var c in bestPerLayout) ColorRow(c.Rank.ToString(), c);

    string colorDir = Path.Combine(outDir, "color");
    Directory.CreateDirectory(colorDir);
    Console.WriteLine("Ranked list: " + LayoutColor.WriteCsv(cr.Ranked, Path.Combine(colorDir, "color.csv")));
    foreach (var c in bestPerLayout.Take(export))
    {
        var a = Analysis.Run(c.Design, catalog);
        var warnings = new List<string>();
        string name = $"color{c.Rank:D3}_" + c.Layout.ToString().Replace(" ", "-");
        Exporters.Write(a.System, catalog, Path.Combine(colorDir, name), name, Exporters.AllFormats, warnings);
        Console.WriteLine($"  {name}: AberrationCalculator's trace, polychromatic RMS spot at best focus {string.Join(" / ", a.BestSpots.Select(s => (s.Polychromatic * 1000).ToString("F2")))} um");
        if (a.Design.Spec.Finite) Console.WriteLine("    " + Conjugates.Describe(a.Design));
        Console.WriteLine($"    {c.Order}");
        foreach (var wn in warnings) Console.WriteLine($"    {wn}");
    }
    return opt.Has("refine") ? RefineStage(opt, settings, catalog, Refine.Pick(bestPerLayout, (int)opt.GetD("refine", 100), c => c.Layout.Elements).Select(c => new RefineStart(c.Layout.ToString(), c.Layout, c.Design, c.Rms)).ToList(), outDir, export) : 0;
}


/// <summary>The refinement on the best lenses of the last stage: their radii freed from Shafer's rules, the penalty
/// on leaving them relaxed step by step; the path printed and the freest lenses exported.</summary>
static int RefineStage(Options opt, LayoutSettings settings, GlassCatalog catalog, List<RefineStart> starts, string outDir, int export)
{
    var refine = new RefineSettings
    {
        Weights = opt.GetList("refine-weights", new RefineSettings().Weights),
        Iterations = (int)opt.GetD("refine-iterations", new RefineSettings().Iterations),
        FreeThickness = !opt.Has("refine-radii-only"), FreeIndex = !opt.Has("refine-radii-only"),
    };
    Console.WriteLine();
    Console.WriteLine($"Refine: the radii of {starts.Count} lenses freed from the rules, the penalty on leaving them weighted "
                      + $"{string.Join(", ", refine.Weights)} in turn" + (refine.FreeThickness ? "; thicknesses and model indices free too" : ""));
    var fr = Refine.Run(settings, refine, starts, new ConsoleProgress());
    Console.WriteLine($"\r  {fr.Ranked.Count(c => c.Final.WithinLimits)} of {starts.Count} within the limits; {fr.Elapsed.TotalSeconds:F1} s");
    if (fr.Ranked.Count == 0) { Console.WriteLine("No refined lens could be judged."); return 1; }
    double airy = 1.22 * settings.Wavelength * Working(settings.FNumber, settings.Magnification);
    Console.WriteLine();
    Console.WriteLine($"  rank  start um  -> refined um (0 / 0.7 / 1 field)    dist %  length  largest sag change um  layout   (Airy radius {airy:F2} um)");
    foreach (var c in fr.Ranked.Take(25))
    {
        var s = c.Final;
        Console.WriteLine($"  {c.Rank,4}  {c.Start.Rms * 1000,8:F2}  -> {s.Rms * 1000,6:F2} ({string.Join(" / ", s.FieldRms.Select(v => (v * 1000).ToString("F2")))})"
                          + $"  {s.Distortion * 100,6:F2}  {s.Length,6:F1}  {s.SagChange.Max(Math.Abs) * 1000,10:F0}{(s.WithinLimits ? "" : " (outside the limits)"),-22}  {c.Start.Label}");
    }
    var best = fr.Ranked[0];
    Console.WriteLine();
    Console.WriteLine($"  the path of rank 1, {best.Start.Label}: weight, RMS spot um, each surface's sag change um");
    Console.WriteLine($"    Shafer  {best.Start.Rms * 1000,7:F2}   roles {string.Join(" ", best.Roles)}");
    foreach (var s in best.Path)
        Console.WriteLine($"    {s.Weight,6:G4}  {s.Rms * 1000,7:F2}   {string.Join(" ", s.SagChange.Select(v => (v * 1000).ToString("F0")))}");

    string dir = Path.Combine(outDir, "refine");
    Directory.CreateDirectory(dir);
    Console.WriteLine("Ranked list, every step of every path: " + Refine.WriteCsv(fr, Path.Combine(dir, "refine.csv")));
    foreach (var c in fr.Ranked.Take(export))
    {
        var a = Analysis.Run(c.Final.Design, catalog);
        var warnings = new List<string>();
        string name = $"refined{c.Rank:D3}_" + c.Start.Label.Replace(" ", "-");
        Exporters.Write(a.System, catalog, Path.Combine(dir, name), name, Exporters.AllFormats, warnings);
        Console.WriteLine($"  {name}: AberrationCalculator's trace, RMS spot at best focus {string.Join(" / ", a.BestSpots.Select(s => (s.Polychromatic * 1000).ToString("F2")))} um");
        if (a.Design.Spec.Finite) Console.WriteLine("    " + Conjugates.Describe(a.Design));
        Console.WriteLine($"    {c.Order}");
        foreach (var wn in warnings) Console.WriteLine($"    {wn}");
    }
    return 0;
}
static string Safe(string s) => string.Concat(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_'));

/// <summary>A finite object from --mag (negative: a real, inverted image), --track (the object-to-image distance, mm, to
/// scale to instead of --efl) and --field-height (--hfov is the object's height, mm); (0, 0, false) at infinity.</summary>
static (double Mag, double Track, bool Height) Finite(Options opt)
{
    double m = opt.GetD("mag", 0), track = opt.GetD("track", 0);
    bool height = opt.Has("field-height");
    if (m > 0) throw new ArgumentException("--mag: give a negative magnification, a real, inverted image");
    if (m == 0 && (track != 0 || height)) throw new ArgumentException("--track and --field-height need --mag");
    if (track < 0) throw new ArgumentException("--track: give the object-to-image distance, mm");
    return (m, track, height);
}

/// <summary>The first order as a header says it.</summary>
static string SpecText(double efl, double fno, double field, double m, double track, bool height) =>
    m == 0 ? $"f {efl}, f/{fno}, half field {field} deg"
           : $"magnification {m}, " + (track > 0 ? $"object to image {track} mm" : $"f {efl}") + $", f/{fno} (at infinity; working about f/{Working(fno, m):G3}), "
             + (height ? $"object height {field} mm" : $"half field {field} deg");

/// <summary>A thin lens's working f-number at the magnification m, the f-number at infinity N: N(1 − m). The Airy radius
/// the tables quote is at it; each lens's own, which the pupil magnification moves, is in its description.</summary>
static double Working(double fno, double m) => fno * (1 - m);

static GlassCatalog LoadCatalog(string folder)
{
    string? dir = folder.Length > 0 ? folder : CatalogLocator.Find();
    if (dir is null || !Directory.Exists(dir))
        throw new ArgumentException("no glass catalogs found; looked in " + string.Join(", ", CatalogLocator.SearchedPlaces()));
    var catalog = new GlassCatalog();
    catalog.LoadFolder(dir);
    return catalog;
}

/// <summary>--name value pairs; a name with no value is a flag.</summary>
sealed class Options
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public static Options Parse(IEnumerable<string> args)
    {
        var o = new Options();
        var list = args.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            if (!list[i].StartsWith("--")) throw new ArgumentException($"unexpected '{list[i]}'");
            string name = list[i][2..];
            bool hasValue = i + 1 < list.Count && !list[i + 1].StartsWith("--");
            o._values[name] = hasValue ? list[++i] : "";
        }
        return o;
    }

    public bool Has(string name) => _values.ContainsKey(name);
    public string Get(string name, string fallback) => _values.TryGetValue(name, out var v) ? v : fallback;

    public double GetD(string name, double fallback) =>
        !_values.TryGetValue(name, out var v) || v.Length == 0 ? fallback
        : double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
        : throw new ArgumentException($"--{name} {v}: not a number");

    public double[] GetList(string name, double[] fallback) =>
        !_values.TryGetValue(name, out var v) ? fallback
        : v.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x =>
            double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
            : throw new ArgumentException($"--{name} {v}: not a list of numbers")).ToArray();
}

/// <summary>Whole percentages on one console line, never going backwards (the search reports from several threads).</summary>
sealed class ConsoleProgress : IProgress<double>
{
    private int _shown = -1;
    private readonly object _lock = new();

    public void Report(double value)
    {
        int pct = (int)Math.Floor(value * 100);
        lock (_lock)
        {
            if (pct <= _shown) return;
            _shown = pct;
            Console.Write($"\r  {pct,3}%");
        }
    }
}
