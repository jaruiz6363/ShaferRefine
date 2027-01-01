using System.Runtime.InteropServices;

namespace ShaferRefine;

/// <summary>Which code judges and optimizes the layouts: the native kernel when it is there, or the C# code.</summary>
public enum Engine
{
    /// <summary>The native kernel if it loads, else the C# code.</summary>
    Auto,
    Managed,
    Native,
}

/// <summary>
/// The native kernel (native/, sfkernel.dll): Shafer's layout search, evaluation and Levenberg-Marquardt, in C++ with no
/// allocation per evaluation. It mirrors <see cref="Layouts.Evaluate"/> and <see cref="Layouts.Minimize"/> at one
/// wavelength with model glasses; the tests check the two agree.
/// </summary>
internal static class NativeKernel
{
    private const string Dll = "sfkernel";
    private const int Version = 3;

    [DllImport(Dll)] private static extern int sf_version();
    [DllImport(Dll)] private static extern int sf_max_residuals();

    [DllImport(Dll)]
    private static extern int sf_layout_evaluate(int elements, int stop, int[] kinds, double[] parameters, double[] x, double weight,
        double[] summary, double[]? residuals, out int count);

    [DllImport(Dll)]
    private static extern int sf_layout_minimize(int elements, int stop, int[] kinds, double[] parameters, int iterations,
        double[] x0, double[] x, double[] summary);

    public const int MaxElements = 8;

    /// <summary>Whether the kernel loaded and speaks this version of the interface.</summary>
    public static bool Available { get; } = Probe();

    private static bool Probe()
    {
        try { return sf_version() == Version; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return false; }
    }

    /// <summary>Whether <paramref name="settings"/> send <paramref name="layout"/>'s search to the kernel.</summary>
    public static bool Use(LayoutSettings settings, Layout layout)
    {
        if (settings.Engine == Engine.Managed || layout.Elements > MaxElements) return false;
        if (settings.Engine == Engine.Native && !Available) throw new InvalidOperationException("the native kernel (sfkernel) did not load");
        return Available;
    }

    /// <summary>A lens's summary from the kernel.</summary>
    public readonly record struct Summary(double Rms, double[] FieldRms, double Distortion, double Length, double Violation,
        double BackFocus, double ChiefAngle, double Norm);

    private static Summary Read(double[] s) => new(s[0], new[] { s[1], s[2], s[3] }, s[4], s[5], s[6], s[7], s[8], s[9]);

    /// <summary>The parameters in the kernel's order (sfkernel.h, enum Param).</summary>
    private static double[] Parameters(LayoutSettings s) => new[]
    {
        s.Efl, s.FNumber, s.HalfField, s.IndexMin, s.IndexMax, s.MaxDistortion, s.MaxLength, s.MinCenter, s.MinEdge, s.MinAirEdge,
        s.MinAirCenter, s.MinBackFocus, s.MaxChiefAngle,
        s.SlabGlass is { } g && s.SlabThickness > 0 ? g.IndexAt(s.Wavelength) : 1, s.SlabGlass is not null ? s.SlabThickness : 0, s.SlabGap,
        s.ExactDerivatives ? 1 : 0, s.Magnification, s.ObjectToImage, s.FieldIsHeight ? 1 : 0, s.MaxWorkingFNumberRatio,
    };

    private static int[] Kinds(Layout layout) =>
        layout.Kinds.SelectMany(k => k.Select(ch => ch == 'C' ? 0 : 1)).ToArray();

    /// <summary>The kernel's judgement of the lens of <paramref name="x"/>: its summary and residuals, or null if it
    /// cannot be judged (the rules cannot build it, or a ray or an edge fails).</summary>
    public static (Summary Summary, double[] Residuals)? Evaluate(LayoutSettings settings, Layout layout, double[] x, double weight = 1)
    {
        var summary = new double[10];
        var residuals = new double[sf_max_residuals()];
        int rc = sf_layout_evaluate(layout.Elements, layout.Stop, Kinds(layout), Parameters(settings), x, weight, summary, residuals, out int count);
        return rc == 0 ? (Read(summary), residuals[..count]) : null;
    }

    /// <summary>The sum of squares of the residuals of the lens of <paramref name="x"/> (limits at weight 1), or null if
    /// the kernel cannot judge it.</summary>
    public static double? Norm(LayoutSettings settings, Layout layout, double[] x)
    {
        var summary = new double[10];
        return sf_layout_evaluate(layout.Elements, layout.Stop, Kinds(layout), Parameters(settings), x, 1, summary, null, out _) == 0 ? summary[9] : null;
    }

    /// <summary>Whether the kernel can judge the lens of <paramref name="x"/>.</summary>
    public static bool Judged(LayoutSettings settings, Layout layout, double[] x) =>
        sf_layout_evaluate(layout.Elements, layout.Stop, Kinds(layout), Parameters(settings), x, 1, new double[10], null, out _) == 0;

    [DllImport(Dll)]
    private static extern int sf_layout_jacobian(int elements, int stop, int[] kinds, double[] parameters, double[] x, double weight,
        double[] jac, out int count);

    /// <summary>The exact Jacobian of the residuals at <paramref name="x"/>, residual by variable, or null if the lens
    /// cannot be judged.</summary>
    public static double[,]? Jacobian(LayoutSettings settings, Layout layout, double[] x, double weight = 1)
    {
        int nv = 3 * layout.Elements;
        var flat = new double[nv * sf_max_residuals()];
        if (sf_layout_jacobian(layout.Elements, layout.Stop, Kinds(layout), Parameters(settings), x, weight, flat, out int m) != 0) return null;
        var jac = new double[m, nv];
        for (int j = 0; j < nv; j++) for (int i = 0; i < m; i++) jac[i, j] = flat[j * m + i];
        return jac;
    }

    /// <summary><see cref="Layouts.Minimize"/> in the kernel: the variables it ends at and their summary, or null.</summary>
    public static (double[] X, Summary Summary)? Minimize(LayoutSettings settings, Layout layout, double[] x0)
    {
        var x = new double[x0.Length];
        var summary = new double[10];
        int rc = sf_layout_minimize(layout.Elements, layout.Stop, Kinds(layout), Parameters(settings), settings.Iterations, x0, x, summary);
        return rc == 0 ? (x, Read(summary)) : null;
    }
}
