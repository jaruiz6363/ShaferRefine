using ShaferRefine;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using AberrationCalculator.Core.Glass;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ShaferRefine.App.ViewModels;

public partial class WavelengthRow : ObservableObject
{
    [ObservableProperty] private double _micrometers;
    [ObservableProperty] private double _weight = 1.0;
}

public partial class CheckItem : ObservableObject
{
    public string Name { get; init; } = "";
    [ObservableProperty] private bool _isSelected;
}

/// <summary>One row of the table of lenses with real glasses.</summary>
public sealed class ColorRow
{
    public required ColorCandidate Candidate { get; init; }
    public int Rank => Candidate.Rank;
    public string Layout => Candidate.Layout.ToString();
    public int Elements => Candidate.Layout.Elements;
    public double Rms => Candidate.Rms * 1000;
    /// <summary>The Airy radius at the primary wavelength, µm, and the RMS spot as a multiple of it.</summary>
    public required double Airy { get; init; }
    public double RmsPerAiry => Rms / Airy;
    public double Rms0 => Candidate.FieldRms[0] * 1000;
    public double Rms07 => Candidate.FieldRms[1] * 1000;
    public double Rms1 => Candidate.FieldRms[2] * 1000;
    public double Axial => Candidate.AxialColor * 1000;
    public double Lateral => Candidate.LateralColor * 1000;
    public double Distortion => Candidate.Distortion * 100;
    public double Length => Candidate.Length;
    public double BackFocus => Candidate.BackFocus;
    public double ChiefAngle => Candidate.ChiefAngle;
    public string Glasses => Candidate.Glasses;
}

/// <summary>One row of the table of layouts with model glasses, at the design wavelength.</summary>
public sealed class LayoutRow
{
    public required LayoutCandidate Candidate { get; init; }
    public int Rank => Candidate.Rank;
    public string Layout => Candidate.Layout.ToString();
    public int Elements => Candidate.Layout.Elements;
    public double Rms => Candidate.Rms * 1000;
    /// <summary>The Airy radius at the primary wavelength, µm, and the RMS spot as a multiple of it.</summary>
    public required double Airy { get; init; }
    public double RmsPerAiry => Rms / Airy;
    public double Rms0 => Candidate.FieldRms[0] * 1000;
    public double Rms07 => Candidate.FieldRms[1] * 1000;
    public double Rms1 => Candidate.FieldRms[2] * 1000;
    public double Distortion => Candidate.Distortion * 100;
    public double Length => Candidate.Length;
    public double BackFocus => Candidate.BackFocus;
    public double ChiefAngle => Candidate.ChiefAngle;
    public string Indices => string.Join(" ", Candidate.Indices.Select(v => v.ToString("F3", CultureInfo.InvariantCulture)));
}

/// <summary>One row of the table of refined lenses: a Shafer lens with its radii freed from the rules.</summary>
public sealed class RefinedRow
{
    public required RefineCandidate Candidate { get; init; }
    public int Rank => Candidate.Rank;
    public string Layout => Candidate.Start.Label;
    public int Elements => Candidate.Start.Layout.Elements;
    /// <summary>The Shafer lens's spot it started from, µm.</summary>
    public double StartRms => Candidate.Start.Rms * 1000;
    public double Rms => Candidate.Final.Rms * 1000;
    public required double Airy { get; init; }
    public double RmsPerAiry => Rms / Airy;
    public double Rms0 => Candidate.Final.FieldRms[0] * 1000;
    public double Rms07 => Candidate.Final.FieldRms[1] * 1000;
    public double Rms1 => Candidate.Final.FieldRms[2] * 1000;
    public double Distortion => Candidate.Final.Distortion * 100;
    public double Length => Candidate.Final.Length;
    public double BackFocus => Candidate.Final.BackFocus;
    public double ChiefAngle => Candidate.Final.ChiefAngle;
    /// <summary>The largest change of any surface's sag at its rim from the Shafer lens, µm.</summary>
    public double SagChange => Candidate.Final.SagChange.Select(Math.Abs).DefaultIfEmpty(0).Max() * 1000;
    public string Limits => Candidate.Final.WithinLimits ? "" : "outside";
    /// <summary>The real glasses, or the model indices at the design wavelength.</summary>
    public required string Glasses { get; init; }
}

/// <summary>
/// The specification and search settings as the window edits them, in millimeters and degrees, and the last result: the
/// layouts with model glasses at the design wavelength, then the best of them with real glasses and their color corrected.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    // ── Lens ────────────────────────────────────────────────────────────────────
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FocalLengthGiven))] private double _focalLength = 150;
    [ObservableProperty] private double _fNumber = 5.6;
    [ObservableProperty] private double _halfField = 8;

    /// <summary>A finite object: the magnification (negative, a real inverted image), and the lens scaled to the focal
    /// length or to an object-to-image distance; the field an angle or the object's height. The f-number is the one at
    /// infinity, as a lens is marked.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FocalLengthGiven), nameof(FieldLabel))] private bool _finiteObject;
    [ObservableProperty] private double _magnification = -1;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FocalLengthGiven))] private bool _scaleToTrack;
    [ObservableProperty] private double _objectToImage = 600;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FieldLabel))] private bool _fieldIsHeight;
    [ObservableProperty] private double _maxWorkingRatio = 1.5;

    /// <summary>Whether the focal length is given, not left to follow from an object-to-image distance.</summary>
    public bool FocalLengthGiven => !(FiniteObject && ScaleToTrack);
    public string FieldLabel => FiniteObject && FieldIsHeight ? "Object height (mm)" : "Half field (deg)";

    /// <summary>The wavelengths and their weights; the primary row is the design wavelength, at
    /// which the layouts are found with model glasses. Color is corrected over them all.</summary>
    public ObservableCollection<WavelengthRow> Wavelengths { get; } = new()
    {
        new WavelengthRow { Micrometers = LensSpec.LambdaF }, new WavelengthRow { Micrometers = LensSpec.LambdaD },
        new WavelengthRow { Micrometers = LensSpec.LambdaC },
    };
    [ObservableProperty] private WavelengthRow? _selectedWavelength;
    [ObservableProperty] private int _primaryWavelength = 2;

    [RelayCommand]
    private void AddWavelength()
    {
        var row = new WavelengthRow { Micrometers = 0.55 };
        Wavelengths.Add(row);
        SelectedWavelength = row;
    }

    [RelayCommand]
    private void RemoveWavelength()
    {
        if (SelectedWavelength is null || Wavelengths.Count <= 1) return;
        int at = Wavelengths.IndexOf(SelectedWavelength);
        var primary = PrimaryWavelength >= 1 && PrimaryWavelength <= Wavelengths.Count ? Wavelengths[PrimaryWavelength - 1] : null;
        Wavelengths.RemoveAt(at);
        PrimaryWavelength = primary is not null && Wavelengths.Contains(primary) ? Wavelengths.IndexOf(primary) + 1 : Math.Min(PrimaryWavelength, Wavelengths.Count);
    }

    /// <summary>Sorts the rows by wavelength, the primary following its row.</summary>
    [RelayCommand]
    private void SortWavelengths()
    {
        var primary = PrimaryWavelength >= 1 && PrimaryWavelength <= Wavelengths.Count ? Wavelengths[PrimaryWavelength - 1] : null;
        var sorted = Wavelengths.OrderBy(w => w.Micrometers).ToList();
        Wavelengths.Clear();
        foreach (var w in sorted) Wavelengths.Add(w);
        if (primary is not null) PrimaryWavelength = Wavelengths.IndexOf(primary) + 1;
    }

    // ── Specifications ──────────────────────────────────────────────────────────
    [ObservableProperty] private double _minBackFocus = 15;
    [ObservableProperty] private double _maxLength = 300;
    [ObservableProperty] private double _maxDistortion = 1;
    [ObservableProperty] private bool _limitChiefAngle;
    [ObservableProperty] private double _maxChiefAngle = 10;
    [ObservableProperty] private bool _coverGlass;
    [ObservableProperty] private string _coverGlassName = "SCHOTT:N-BK7";
    [ObservableProperty] private double _coverThickness = 1.1;
    [ObservableProperty] private double _coverGap = 0.5;

    // ── Construction ────────────────────────────────────────────────────────────
    [ObservableProperty] private int _minElements = 1;
    [ObservableProperty] private int _maxElements = 5;
    [ObservableProperty] private double _indexMin = 1.45;
    [ObservableProperty] private double _indexMax = 1.80;
    [ObservableProperty] private double _minCenter = 1.5;
    [ObservableProperty] private double _minEdge = 0.75;
    [ObservableProperty] private double _minAir = 0.75;
    [ObservableProperty] private double _minAirEdge = 0.75;
    [ObservableProperty] private int _starts = 4;

    // ── Color ──────────────────────────────────────────────────────────────────
    [ObservableProperty] private bool _correctColor = true;
    [ObservableProperty] private int _colorLayouts = 50;
    [ObservableProperty] private bool _commonGlasses;
    public ObservableCollection<CheckItem> Vendors { get; } =
        new(GlassSet.DefaultCatalogs.Select(c => new CheckItem { Name = c, IsSelected = true }));

    // ── Refinement ─────────────────────────────────────────────────────────────
    [ObservableProperty] private bool _refineLenses = true;
    [ObservableProperty] private int _refineCount = 100;
    [ObservableProperty] private bool _refineRadiiOnly;

    // ── Export ──────────────────────────────────────────────────────────────────
    [ObservableProperty] private int _exportCount = 3;
    [ObservableProperty] private string _outputFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ShaferRefine", "results");

    // ── State ───────────────────────────────────────────────────────────────────
    [ObservableProperty] private string _statusText = "Set the specification and press Run.";
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(CancelCommand))] private bool _isRunning;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanExport))] private bool _hasResults;
    public bool CanExport => HasResults && !IsRunning;

    public ObservableCollection<RefinedRow> RefinedResults { get; } = new();
    public ObservableCollection<ColorRow> ColorResults { get; } = new();
    public ObservableCollection<LayoutRow> LayoutResults { get; } = new();
    [ObservableProperty] private RefinedRow? _selectedRefined;
    [ObservableProperty] private ColorRow? _selectedColor;
    [ObservableProperty] private LayoutRow? _selectedLayout;
    /// <summary>The tabs of the results, in order.</summary>
    public const int RefinedTab = 0, ColorTab = 1, LayoutTab = 2;
    [ObservableProperty] private int _resultsTab;
    /// <summary>Every choice of glasses found, or (the default) the best of each layout only.</summary>
    [ObservableProperty] private bool _allGlassChoices;
    private List<ColorCandidate> _allColor = new();
    [ObservableProperty] private LensDrawing? _drawing;
    [ObservableProperty] private string _selectedText = "";

    private GlassCatalog? _catalog;
    private CancellationTokenSource? _cancel;
    private LayoutSettings? _lastSettings;
    /// <summary>The last run's Airy radius, 1.22 λ N(1 − m) at the primary wavelength, µm.</summary>
    private double _airy = 1;

    public string Title => "ShaferRefine";

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(CanExport));
    partial void OnAllGlassChoicesChanged(bool value) => FillColor();

    /// <summary>The table of lenses with real glasses: the best of each layout, or every choice of glasses (the best 500).</summary>
    private void FillColor()
    {
        ColorResults.Clear();
        var rows = AllGlassChoices ? _allColor.Take(500) : _allColor.GroupBy(c => c.Layout.ToString()).Select(g => g.First());
        foreach (var c in rows) ColorResults.Add(new ColorRow { Candidate = c, Airy = _airy });
    }
    partial void OnSelectedColorChanged(ColorRow? value) { if (value is not null) Show(value.Candidate.Design, Describe(value.Candidate)); }
    partial void OnSelectedLayoutChanged(LayoutRow? value) { if (value is not null) Show(value.Candidate.Design, Describe(value.Candidate)); }
    partial void OnSelectedRefinedChanged(RefinedRow? value) { if (value is not null) Show(value.Candidate.Final.Design, Describe(value)); }

    private string Describe(RefinedRow r)
    {
        var s = r.Candidate.Final;
        return $"{r.Layout}   refined: RMS spot {r.Rms:F2} µm, {r.RmsPerAiry:F2} × the Airy radius {_airy:F2} µm ({r.Rms0:F2} / {r.Rms07:F2} / {r.Rms1:F2} at 0 / 0.7 / 1 field), "
               + $"from {r.StartRms:F2} µm as a Shafer lens{(s.WithinLimits ? "" : ", outside the limits")}; distortion {r.Distortion:F2}%, length {r.Length:F1} mm, "
               + $"back focus {r.BackFocus:F1} mm, chief ray {r.ChiefAngle:F1}° at the image; surfaces moved from their rules by up to {r.SagChange:F0} µm of sag "
               + $"({string.Join(" ", s.SagChange.Select(v => (v * 1000).ToString("F0")))})\n{r.Glasses}\n{r.Candidate.Order}";
    }

    private void Show(Design d, string text)
    {
        try { Drawing = LensDrawing.Of(d); }
        catch (Exception) { Drawing = null; }
        SelectedText = d.Spec.Finite ? text + "\n" + Conjugates.Describe(d) : text;
    }

    private string Describe(ColorCandidate c) =>
        $"{c.Layout}   RMS spot {c.Rms * 1000:F2} µm, {c.Rms * 1000 / _airy:F2} × the Airy radius {_airy:F2} µm ({string.Join(" / ", c.FieldRms.Select(v => (v * 1000).ToString("F2")))} at 0 / 0.7 / 1 field), "
        + $"axial color {c.AxialColor * 1000:F1} µm, lateral {c.LateralColor * 1000:F2} µm, distortion {c.Distortion * 100:F2}%, "
        + $"length {c.Length:F1} mm, back focus {c.BackFocus:F1} mm, chief ray {c.ChiefAngle:F1}° at the image\n{c.Glasses}\n{c.Order}";

    private string Describe(LayoutCandidate c) =>
        $"{c.Layout}   RMS spot {c.Rms * 1000:F2} µm, {c.Rms * 1000 / _airy:F2} × the Airy radius {_airy:F2} µm ({string.Join(" / ", c.FieldRms.Select(v => (v * 1000).ToString("F2")))} at 0 / 0.7 / 1 field) "
        + $"at the design wavelength, model glasses {string.Join(" ", c.Indices.Select(v => v.ToString("F3")))}, distortion {c.Distortion * 100:F2}%, "
        + $"length {c.Length:F1} mm, back focus {c.BackFocus:F1} mm, chief ray {c.ChiefAngle:F1}° at the image\n{c.Order}";

    private GlassCatalog Catalog => _catalog ??= CatalogLocator.LoadBundled();

    /// <summary>Each element's model index at the design wavelength, as the model-glass table shows them (a cover glass,
    /// a real glass, left out).</summary>
    private static string Indices(Design d, double wavelength) =>
        string.Join(" ", d.Glass.Where(g => g?.Catalog == GlassSet.ModelCatalog)
            .Select(g => g!.IndexAt(wavelength).ToString("F3", CultureInfo.InvariantCulture)));

    /// <summary>The settings for the search, from the window's: lengths in millimeters become fractions of the focal length.</summary>
    private LayoutSettings Settings()
    {
        if (FiniteObject && !(Magnification < 0)) throw new ArgumentException("The magnification must be negative: a real, inverted image.");
        if (FiniteObject && ScaleToTrack && !(ObjectToImage > 0)) throw new ArgumentException("The object-to-image distance must be positive.");
        if (FiniteObject && !(MaxWorkingRatio >= 0)) throw new ArgumentException("The working f-number ratio must be 0 (no limit) or more.");
        // Scaled to an object-to-image distance, the limits in millimeters are taken in a thin lens's focal length for it.
        double f = FocalLengthGiven ? FocalLength : Conjugates.NominalFocalLength(Magnification, ObjectToImage);
        if (!(f > 0)) throw new ArgumentException("The focal length must be positive.");
        if (!(FNumber > 0)) throw new ArgumentException("The f-number must be positive.");
        if (MinElements < 1 || MaxElements < MinElements || MaxElements > 6) throw new ArgumentException("Elements: from 1 to at most 6, the least first.");
        if (!(IndexMin >= 1.3 && IndexMax > IndexMin)) throw new ArgumentException("The model glass index range must rise from at least 1.3.");
        if (Wavelengths.Count == 0) throw new ArgumentException("Give at least one wavelength.");
        if (Wavelengths.Any(w => !(w.Micrometers > 0.2 && w.Micrometers < 3)))
            throw new ArgumentException("Every wavelength must be in micrometers, between 0.2 and 3.");
        if (Wavelengths.Any(w => !(w.Weight >= 0)) || Wavelengths.All(w => w.Weight == 0)) throw new ArgumentException("Weights must be 0 or more, not all 0.");
        if (PrimaryWavelength < 1 || PrimaryWavelength > Wavelengths.Count)
            throw new ArgumentException($"The primary wavelength is a row number, 1 to {Wavelengths.Count}.");
        double design = Wavelengths[PrimaryWavelength - 1].Micrometers;
        var rows = Wavelengths.OrderBy(w => w.Micrometers).ToArray();
        var s = new LayoutSettings
        {
            Efl = f, FNumber = FNumber, HalfField = HalfField, Wavelength = design,
            Magnification = FiniteObject ? Magnification : 0, ObjectToImage = FiniteObject && ScaleToTrack ? ObjectToImage : 0,
            FieldIsHeight = FiniteObject && FieldIsHeight, MaxWorkingFNumberRatio = MaxWorkingRatio,
            ColorWavelengths = rows.Select(w => w.Micrometers).ToArray(), ColorWeights = rows.Select(w => w.Weight).ToArray(),
            MinElements = MinElements, MaxElements = MaxElements, IndexMin = IndexMin, IndexMax = IndexMax, Starts = Math.Max(1, Starts),
            MaxDistortion = MaxDistortion / 100, MaxLength = MaxLength / f, MinBackFocus = MinBackFocus / f,
            MinCenter = MinCenter / f, MinEdge = MinEdge / f, MinAirCenter = MinAir / f, MinAirEdge = MinAirEdge / f,
            MaxChiefAngle = LimitChiefAngle ? MaxChiefAngle : 0,
            ColorLayouts = CorrectColor ? ColorLayouts : 0,
            Catalogs = Vendors.Where(v => v.IsSelected).Select(v => v.Name).ToArray(),
            Top = 200,
        };
        if (CorrectColor && s.Catalogs.Length == 0) throw new ArgumentException("Select at least one glass vendor.");
        if (CoverGlass)
        {
            s.SlabGlass = Catalog.Find(CoverGlassName.Trim())
                          ?? throw new ArgumentException($"Cover glass '{CoverGlassName}' not found: name it CATALOG:NAME, e.g. SCHOTT:N-BK7.");
            s.SlabThickness = CoverThickness;
            s.SlabGap = CoverGap;
        }
        if (CommonGlasses && CatalogLocator.Find() is { } folder)
        {
            var melt = GlassSet.MeltFrequencies(folder);
            s.GlassFilter = g => GlassSet.IsCommon(g, melt);
        }
        return s;
    }

    private bool CanRun() => !IsRunning;
    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        LayoutSettings settings;
        try { settings = Settings(); }
        catch (ArgumentException ex) { StatusText = ex.Message; return; }

        IsRunning = true;
        Progress = 0;
        // Nothing of the last run stays on view while this one works.
        _allColor = new();
        SelectedRefined = null;
        SelectedColor = null;
        SelectedLayout = null;
        RefinedResults.Clear();
        ColorResults.Clear();
        LayoutResults.Clear();
        Drawing = null;
        SelectedText = "";
        SummaryText = "";
        HasResults = false;
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        var clock = Stopwatch.StartNew();
        // At a thin lens's working f-number, N(1 − m); each lens's own is in its description.
        _airy = 1.22 * settings.Wavelength * settings.FNumber * (1 - settings.Magnification);
        bool color = settings.ColorLayouts > 0, refine = RefineLenses && RefineCount > 0;
        // The progress bar: the layouts, then the color, then the refinement, each its share.
        double monoShare = 70, colorShare = color ? 20 : 0, refineShare = refine ? 10 : 0, total = monoShare + colorShare + refineShare;
        var monoProgress = new Progress<double>(p => Progress = 100 * monoShare / total * p);
        var colorProgress = new Progress<double>(p => Progress = 100 * (monoShare + colorShare * p) / total);
        var refineProgress = new Progress<double>(p => Progress = 100 * (monoShare + colorShare + refineShare * p) / total);
        try
        {
            int count = Layouts.All(settings.MinElements, settings.MaxElements, settings.Magnification != 0).Count();
            StatusText = $"Optimizing {count:N0} layouts with model glasses at {settings.Wavelength} µm...";
            var r = await Task.Run(() => Layouts.Run(settings, monoProgress, token), token);
            foreach (var c in r.Ranked) LayoutResults.Add(new LayoutRow { Candidate = c, Airy = _airy });
            string summary = $"{r.Layouts:N0} layouts, {r.Feasible:N0} within the limits ({r.Elapsed.TotalSeconds:F0} s). Best with model glasses: "
                             + string.Join(", ", r.BestByElements.Select(kv => $"{kv.Key} el {kv.Value.Rms * 1000:F2} µm"));
            var shortLength = Conjugates.ShortLengthNote(settings);
            if (shortLength is not null) summary = shortLength + "\n" + summary;
            if (color && r.Ranked.Count > 0)
            {
                var bases = r.Ranked.Take(settings.ColorLayouts).Concat(r.BestByElements.Values).Distinct().ToList();
                StatusText = settings.ColorWavelengths.Distinct().Count() > 1
                    ? $"Giving the best {bases.Count} layouts real glasses and correcting their color..."
                    : $"Giving the best {bases.Count} layouts real glasses (one wavelength: the nearest single glasses)...";
                var cr = await Task.Run(() => LayoutColor.Run(settings, bases, Catalog, colorProgress, token), token);
                _allColor = cr.Ranked;
                FillColor();
                summary += $"\nReal glasses: {cr.Usable} glasses, {cr.Screened:N0} choices screened, {cr.Ranked.Count} lenses within the limits "
                           + $"({cr.Elapsed.TotalSeconds:F0} s)."
                           + (cr.Ranked.Count > 0
                               ? " Best with real glasses: " + string.Join(", ", cr.Ranked.GroupBy(c => c.Layout.Elements).OrderBy(g => g.Key)
                                   .Select(g => $"{g.Key} el {g.Min(c => c.Rms) * 1000:F2} µm"))
                               : "");
            }
            if (refine && (color ? _allColor.Count > 0 : r.All.Count > 0))
            {
                // With real glasses, the best of each layout with them; otherwise every layout within the limits.
                var starts = color
                    ? Refine.Pick(_allColor.GroupBy(c => c.Layout.ToString()).Select(g => g.First()), RefineCount, c => c.Layout.Elements)
                        .Select(c => (Start: new RefineStart(c.Layout.ToString(), c.Layout, c.Design, c.Rms), c.Glasses)).ToList()
                    : Refine.Pick(r.All, RefineCount, c => c.Layout.Elements)
                        .Select(c => (Start: new RefineStart(c.Layout.ToString(), c.Layout, c.Design, c.Rms), Glasses: "")).ToList();
                var glasses = starts.ToDictionary(s => s.Start, s => s.Glasses);
                StatusText = $"Refining {starts.Count} lenses: freeing their radii from Shafer's rules...";
                var how = new RefineSettings { FreeThickness = !RefineRadiiOnly, FreeIndex = !RefineRadiiOnly };
                var fr = await Task.Run(() => Refine.Run(settings, how, starts.Select(s => s.Start).ToList(), refineProgress, token), token);
                foreach (var c in fr.Ranked)
                    RefinedResults.Add(new RefinedRow
                    {
                        Candidate = c, Airy = _airy,
                        Glasses = color ? glasses[c.Start] : "model " + Indices(c.Final.Design, settings.Wavelength),
                    });
                var within = fr.Ranked.Where(c => c.Final.WithinLimits).ToList();
                summary += $"\nRefined: {starts.Count} lenses, {within.Count} within the limits ({fr.Elapsed.TotalSeconds:F0} s)."
                           + (within.Count > 0
                               ? " Best refined: " + string.Join(", ", within.GroupBy(c => c.Start.Layout.Elements).OrderBy(g => g.Key)
                                   .Select(g => $"{g.Key} el {g.Min(c => c.Final.Rms) * 1000:F2} µm"))
                               : "");
            }
            ResultsTab = RefinedResults.Count > 0 ? RefinedTab : ColorResults.Count > 0 ? ColorTab : LayoutTab;
            if (RefinedResults.Count > 0) SelectedRefined = RefinedResults[0];
            else if (ColorResults.Count > 0) SelectedColor = ColorResults[0];
            else if (LayoutResults.Count > 0) SelectedLayout = LayoutResults[0];
            double airy = _airy;
            SummaryText = summary + $"  Airy radius {airy:F2} µm.";
            StatusText = LayoutResults.Count == 0 && Conjugates.ShortLengthNote(settings) is { } note ? note : $"Done in {clock.Elapsed.TotalSeconds:F0} s.";
            _lastSettings = settings;
            HasResults = LayoutResults.Count > 0;
            Progress = 100;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Stopped.";
            HasResults = LayoutResults.Count > 0;
        }
        catch (Exception ex)
        {
            StatusText = "The search failed: " + ex.Message;
        }
        finally
        {
            IsRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cancel?.Cancel();

    /// <summary>Writes each design to its own folder in every lens format, and returns a line for each.</summary>
    public async Task<string> ExportAsync(IEnumerable<object> rows)
    {
        var picked = rows.ToList();
        if (picked.Count == 0) return "Nothing selected to export.";
        string folder = OutputFolder;
        StatusText = $"Exporting {picked.Count} lens(es)...";
        var lines = await Task.Run(() =>
        {
            var done = new List<string>();
            foreach (var row in picked)
            {
                var (design, name) = row switch
                {
                    RefinedRow f => (f.Candidate.Final.Design, $"refined{f.Rank:D3}_{f.Layout.Replace(' ', '-')}"),
                    ColorRow c => (c.Candidate.Design, $"color{c.Rank:D3}_{c.Layout.Replace(' ', '-')}"),
                    LayoutRow l => (l.Candidate.Design, $"model{l.Rank:D3}_{l.Layout.Replace(' ', '-')}"),
                    _ => (null, ""),
                };
                if (design is null) continue;
                var warnings = new List<string>();
                var a = Analysis.Run(design, Catalog);
                Exporters.Write(a.System, Catalog, Path.Combine(folder, name), name, Exporters.AllFormats, warnings);
                done.Add(name);
            }
            return done;
        });
        StatusText = $"Exported {lines.Count} to {folder}";
        return StatusText;
    }

    public IEnumerable<object> TopRows() => ResultsTab switch
    {
        RefinedTab => RefinedResults.Take(ExportCount),
        ColorTab => ColorResults.Take(ExportCount),
        _ => LayoutResults.Take(ExportCount),
    };

    /// <summary>The CSV file name suggested for the shown table.</summary>
    public string TableFileName => ResultsTab switch { RefinedTab => "refine.csv", ColorTab => "color.csv", _ => "layouts.csv" };

    /// <summary>Saves the shown table as CSV.</summary>
    public string SaveTable(string path)
    {
        string full = ResultsTab switch
        {
            RefinedTab => Refine.WriteCsv(new RefineResult { Ranked = RefinedResults.Select(r => r.Candidate).ToList(), Elapsed = TimeSpan.Zero }, path),
            ColorTab => LayoutColor.WriteCsv(ColorResults.Select(r => r.Candidate), path),
            _ => Layouts.WriteCsv(new LayoutResult
            {
                Settings = _lastSettings ?? new LayoutSettings(), Ranked = LayoutResults.Select(r => r.Candidate).ToList(),
                BestByElements = new(), Layouts = 0, Feasible = 0, Elapsed = TimeSpan.Zero,
            }, path),
        };
        StatusText = "Saved " + full;
        return full;
    }
}
