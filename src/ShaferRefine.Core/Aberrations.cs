namespace ShaferRefine;

/// <summary>Seidel sums of one surface, and the Petzval sum's term, from the paraxial marginal and chief rays.</summary>
public readonly record struct SurfaceSums(double S1, double S2, double S3, double S4, double S5, double Petzval);

/// <summary>
/// The third-order sums the targets are solved against, by Seidel's formulas (as Welford gives them) from the paraxial
/// marginal ray (y, u) and chief ray (ȳ, ū) at each surface:
/// A = n(yc + u), Ā = n(ȳc + ū), Δ(u/n) = u′/n′ − u/n, H = n(ūy − uȳ);
/// S1 = −A²yΔ(u/n), S2 = −AĀyΔ(u/n), S3 = −Ā²yΔ(u/n), S4 = −H²cΔ(1/n), S5 = (Ā/A)(S3 + S4)
/// = Ā[−Ā²yΔ(1/n²) + cȳΔ(1/n)(2Āy − Aȳ)].
/// A concentric surface has Ā = 0, so no S2, S3 or S5; an aplanatic surface has Δ(u/n) = 0, so no S1, S2 or S3.
/// </summary>
public static class Aberrations
{
    /// <summary>Each surface's sums, the marginal ray entering at height 1 with slope <paramref name="u0"/> (0: from infinity).</summary>
    public static SurfaceSums[] Surfaces(double[] n, int stop, double[] t, double[] c, double u0 = 0)
    {
        var (yb, ub) = Builder.ChiefRay(n, stop, t, c);
        var sums = new SurfaceSums[c.Length];
        double y = 1, u = u0;
        double h = n[0] * (ub[0] * y - u * yb[0]);
        for (int k = 0; k < c.Length; k++)
        {
            double n1 = n[k], n2 = n[k + 1];
            double u2 = (n1 * u - y * (n2 - n1) * c[k]) / n2;
            double a = n1 * (y * c[k] + u), ab = n1 * (yb[k] * c[k] + ub[k]);
            double d = u2 / n2 - u / n1;
            double s1 = -a * a * y * d, s2 = -a * ab * y * d, s3 = -ab * ab * y * d;
            double s4 = -h * h * c[k] * (1 / n2 - 1 / n1);
            // (Ā/A)(S3 + S4) with A divided out, so a surface centered on the marginal ray's axial point (A = 0) has one too.
            double s5 = ab * (-ab * ab * y * (1 / (n2 * n2) - 1 / (n1 * n1)) + c[k] * yb[k] * (1 / n2 - 1 / n1) * (2 * ab * y - a * yb[k]));
            sums[k] = new SurfaceSums(s1, s2, s3, s4, s5, c[k] * (n2 - n1) / (n1 * n2));
            u = u2;
            if (k < c.Length - 1) y += t[k] * u;
        }
        return sums;
    }

    /// <summary>The value of each target's aberration for the lens (c, t), the object slope <paramref name="u0"/> as
    /// <see cref="Builder.Curvatures(LensSpec, double[], int, double[], double[], out double)"/> gives it: what the knobs are
    /// solved to make zero.</summary>
    public static double[] Of(LensSpec spec, AberrationCalculator.Core.Glass.GlassData?[] glass, double[] n, int stop, double[] t, double[] c,
        IReadOnlyList<Target> targets, double u0 = 0)
    {
        var s = Surfaces(n, stop, t, c, u0);
        return targets.Select(g => g.What switch
        {
            Aberration.Petzval => s.Sum(v => v.Petzval),
            Aberration.Spherical => s.Sum(v => v.S1),
            Aberration.Coma => s.Sum(v => v.S2),
            Aberration.Astigmatism => s.Sum(v => v.S3),
            Aberration.Distortion => s.Sum(v => v.S5),
            Aberration.RealSpherical => RealSpherical(spec, n, stop, t, c, g.Zone, u0),
            Aberration.AxialColor => Color(spec, glass, stop, t, c, u0).Axial,
            Aberration.LateralColor => Color(spec, glass, stop, t, c, u0).Lateral,
            _ => throw new ArgumentOutOfRangeException(nameof(targets)),
        }).ToArray();
    }

    /// <summary>
    /// Paraxial color between the shortest and longest wavelengths, divided by the focal length (so independent of the
    /// lens's scale): axial, the difference of their images of the axial object point; lateral, of their image heights on
    /// the design wavelength's image plane, for a unit field angle at infinity, or for one object point (its chief ray of
    /// unit slope at the design wavelength) with a finite object.
    /// </summary>
    public static (double Axial, double Lateral) Color(LensSpec spec, AberrationCalculator.Core.Glass.GlassData?[] glass, int stop, double[] t, double[] c,
        double u0 = 0)
    {
        var nD = Builder.Indices(glass, spec.DesignWavelength);
        double efl = -1 / Builder.Marginal(spec, nD, c, t).U;
        var (yd, ud) = Builder.Marginal(spec, nD, c, t, u0);
        double image = -yd / ud;
        double pupilD = -Builder.ChiefRay(nD, stop, t, c).Y[0];
        (double Focus, double Height) At(double lambda)
        {
            var n = Builder.Indices(glass, lambda);
            var (y, u) = Builder.Marginal(spec, n, c, t, u0);
            var (yb, ub) = Builder.ChiefRay(n, stop, t, c);
            int k = c.Length - 1;
            double uOut = (n[k] * ub[k] - yb[k] * (n[k + 1] - n[k]) * c[k]) / n[k + 1];
            // From one object point, each wavelength's chief ray aims at its own entrance pupil, so its slope differs.
            double scale = u0 == 0 ? 1 : (1 / u0 + pupilD) / (1 / u0 - yb[0]);
            return (-y / u, scale * (yb[k] + image * uOut));
        }
        var lo = At(spec.Wavelengths.Min());
        var hi = At(spec.Wavelengths.Max());
        return ((lo.Focus - hi.Focus) / efl, (lo.Height - hi.Height) / efl);
    }

    /// <summary>
    /// Longitudinal spherical aberration of the real ray through <see cref="LensSpec.SphericalZone"/> of the entrance
    /// pupil, relative to the paraxial image, divided by the focal length (so independent of the lens's scale). The ray
    /// comes from the axial object point: parallel to the axis from infinity, or at the slope <paramref name="u0"/> gives
    /// the object's distance.
    /// </summary>
    public static double RealSpherical(LensSpec spec, double[] n, int stop, double[] t, double[] c, double zone = 0, double u0 = 0)
    {
        double efl = -1 / Builder.Marginal(spec, n, c, t).U;
        var (yp, up) = Builder.Marginal(spec, n, c, t, u0);
        double focus = -yp / up;
        double h = (zone > 0 ? zone : spec.SphericalZone) * efl / (2 * spec.FNumber), slope = 0;
        if (u0 != 0)
        {
            // From the object point, 1/u0 ahead of the first vertex, through the pupil at height h: at the vertex plane, lower.
            double pupil = -Builder.ChiefRay(n, stop, t, c).Y[0], distance = 1 / u0;
            slope = h / (distance + pupil);
            h = slope * distance;
        }
        var ray = Meridional.Trace(n, t, c, h, slope);
        if (!ray.Ok) throw new InvalidOperationException("the real marginal ray does not pass");
        // The ray's axial crossing measured from the last vertex.
        double crossing = ray.Z - ray.Y * ray.N / ray.M;
        return (crossing - focus) / efl;
    }
}
