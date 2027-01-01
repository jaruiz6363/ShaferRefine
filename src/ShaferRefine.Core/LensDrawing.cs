using AberrationCalculator.Core.Glass;

namespace ShaferRefine;

/// <summary>A point of a drawing: z along the axis from the first vertex, y up, mm.</summary>
public readonly record struct Pt(double Z, double Y);

/// <summary>
/// A lens as it is drawn in its meridional section: each glass as an outline, the stop, the image plane, and rays at
/// three fields. Every surface is as wide as the rays through it need, and an element's faces are cut to the wider of
/// the two, joined by straight edges.
/// </summary>
public sealed class LensDrawing
{
    /// <summary>Each run of glass between two surfaces: its glass and its outline, closed.</summary>
    public required List<(GlassData Glass, List<Pt> Outline)> Regions { get; init; }

    /// <summary>Rays, by field index (0, 1, 2 for 0, 0.7 and 1 of the field), each a polyline from the start plane to the image.</summary>
    public required List<(int Field, List<Pt> Points)> Rays { get; init; }
    /// <summary>Each field's label: its angle, or with the field given as an object height, that height.</summary>
    public required string[] FieldLabels { get; init; }
    public required double StopZ { get; init; }
    public required double StopSemi { get; init; }
    public required double ImageZ { get; init; }
    /// <summary>The object plane'"'"'s z, when the object is finite and near enough to draw, its rays starting on it; else null.</summary>
    public double? ObjectZ { get; init; }
    /// <summary>The object'"'"'s half height at the plane drawn, mm.</summary>
    public double ObjectHalf { get; init; }
    /// <summary>With a finite object, its conjugate in words for the drawing'"'"'s corner; else null.</summary>
    public string? ObjectNote { get; init; }

    /// <summary>The farthest object drawn in full, in lengths from the first vertex to the image: beyond it the lens would
    /// be too small to see, and the object is named instead.</summary>
    public const double MaxObjectDrawn = 4;

    /// <summary>Whether the object plane of <paramref name="d"/> is drawn.</summary>
    public static bool DrawsObject(Design d) =>
        d.Spec.Finite && d.ObjectDistance <= MaxObjectDrawn * Math.Max(d.Thickness.Sum(), 1e-9);

    /// <summary>Draws <paramref name="d"/>: rays at 0, 0.7 and 1 of its field, from the object (at infinity, or at its
    /// distance), through the edges and center of the paraxial entrance pupil at the design wavelength.</summary>
    public static LensDrawing Of(Design d)
    {
        var (semi, rays, fields) = Rim(d);
        int m = d.Count;
        var n = d.Indices(d.Spec.DesignWavelength);
        var vertex = Vertices(d);
        var rim = Rims(d, semi);

        // Each run of glass, its faces cut to its element's rim.
        var regions = new List<(GlassData, List<Pt>)>();
        for (int q = 0; q < m - 1; q++)
        {
            if (d.Glass[q] is not { } g) continue;
            double h = rim[q];
            var front = Face(d.Curvature[q], vertex[q], h).ToList();
            var back = Face(d.Curvature[q + 1], vertex[q + 1], h).Reverse();
            regions.Add((g, front.Concat(back).ToList()));
        }

        int stop = d.StopSurface;
        double angle = Conjugates.FieldAngle(d);
        return new LensDrawing
        {
            Regions = regions, Rays = rays, FieldLabels = fields.Select(v => d.Spec.FieldIsHeight && d.Spec.Finite
                ? (v * d.Spec.HalfField).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " mm"
                : (v * angle).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "°").ToArray(), StopZ = vertex[stop],
            StopSemi = Math.Abs(Conjugates.MarginalHeights(d, n)[stop]), ImageZ = vertex[m],
            ObjectZ = DrawsObject(d) ? -d.ObjectDistance : null,
            ObjectHalf = d.Spec.Finite ? Math.Abs(Conjugates.ObjectHeight(d, 1)) : 0,
            ObjectNote = !d.Spec.Finite ? null : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "finite object: magnification {0:G4}, object {1:F1} mm before the first vertex{2}", d.Spec.Magnification, d.ObjectDistance,
                DrawsObject(d) ? "" : " (off the drawing, to the left)"),
        };
    }

    /// <summary>
    /// Each surface's semi-diameter, as the lens is drawn and its edges judged: the highest of the real meridional rays
    /// at 0, 0.7 and 1 of the field, through the edges and center of the paraxial entrance pupil at the design wavelength,
    /// with 4% to spare. Null if any of those rays fails.
    /// </summary>
    public static double[]? SemiDiameters(Design d)
    {
        var (semi, rays, _) = Rim(d);
        return rays.Count == 9 ? semi : null;
    }

    /// <summary>
    /// How far each surface is drawn from the axis: every face of an element, cemented pieces and all, is cut to the widest
    /// of its faces' <paramref name="semi"/>-diameters. A surface with air either side (a stop) keeps its own.
    /// </summary>
    public static double[] Rims(Design d, double[] semi)
    {
        var rim = (double[])semi.Clone();
        for (int q = 0; q < d.Count - 1; q++)
        {
            if (d.Glass[q] is null) continue;
            int end = q;
            while (end + 1 < d.Count - 1 && d.Glass[end + 1] is not null) end++;
            double h = Enumerable.Range(q, end - q + 2).Max(s => semi[s]);
            for (int s = q; s <= end + 1; s++) rim[s] = h;
            q = end;
        }
        return rim;
    }

    private static double[] Vertices(Design d)
    {
        var vertex = new double[d.Count + 1];
        for (int q = 0; q < d.Count; q++) vertex[q + 1] = vertex[q] + d.Thickness[q];
        return vertex;
    }

    private static (double[] Semi, List<(int, List<Pt>)> Rays, double[] Fields) Rim(Design d)
    {
        var spec = d.Spec;
        var n = d.Indices(spec.DesignWavelength);
        int m = d.Count;
        var vertex = Vertices(d);

        // The paraxial entrance pupil, and a start plane a little ahead of the lens and of the pupil, not behind the object.
        var (pupilZ, pupilR) = Conjugates.Pupil(d, n);
        double start = Math.Min(0, pupilZ) - 0.12 * vertex[m];
        if (spec.Finite) start = DrawsObject(d) ? -d.ObjectDistance : Math.Max(start, -d.ObjectDistance);

        var fields = new[] { 0.0, 0.7, 1.0 };
        var rays = new List<(int, List<Pt>)>();
        var semi = new double[m];
        for (int f = 0; f < fields.Length; f++)
            foreach (double rho in new[] { -1.0, 0.0, 1.0 })
            {
                var (_, yp, zp, _, dm, dn) = Conjugates.Ray(d, fields[f], 0, rho, pupilZ, pupilR);
                double tan = dm / dn;
                double y0 = yp + (start - zp) * tan;
                if (Trace(n, d.Curvature, vertex, start, y0, tan) is not { } pts) continue;
                for (int q = 0; q < m; q++) semi[q] = Math.Max(semi[q], Math.Abs(pts[q + 1].Y));
                rays.Add((f, pts));
            }
        for (int q = 0; q < m; q++) semi[q] *= 1.04;
        return (semi, rays, fields);
    }

    /// <summary>A face from −h to h: its sag at each height, from the vertex at <paramref name="z"/>.</summary>
    private static IEnumerable<Pt> Face(double c, double z, double h)
    {
        const int steps = 40;
        for (int i = 0; i <= steps; i++)
        {
            double y = -h + 2 * h * i / steps;
            double s = 1 - c * c * y * y;
            double sag = c == 0 ? 0 : s <= 0 ? 1 / c : c * y * y / (1 + Math.Sqrt(s));
            yield return new Pt(z + sag, y);
        }
    }

    /// <summary>A meridional ray from (start, y0) with slope tan, through every surface to the image plane: its point at
    /// the start, at each surface and at the image; null if it misses a surface or is totally reflected.</summary>
    private static List<Pt>? Trace(double[] n, double[] c, double[] vertex, double start, double y0, double tan)
    {
        double norm = Math.Sqrt(1 + tan * tan);
        double m = tan / norm, nn = 1 / norm;          // direction cosines (y, z)
        double y = y0, z = start;
        var pts = new List<Pt> { new(z, y) };
        for (int k = 0; k < c.Length; k++)
        {
            double zl = z - vertex[k];                  // in the surface's frame
            double s, ny, nz;
            if (c[k] == 0)
            {
                s = -zl / nn;
                ny = 0; nz = 1;
            }
            else
            {
                if (!SkewTrace.Hit(c[k], 0, y, zl, 0, m, nn, out s)) return null;
                ny = -(y + s * m) * c[k]; nz = 1 - (zl + s * nn) * c[k];
            }
            y += s * m; z += s * nn;
            pts.Add(new Pt(z, y));
            double mu = n[k] / n[k + 1], cos1 = m * ny + nn * nz;
            if (cos1 < 0) { ny = -ny; nz = -nz; cos1 = -cos1; }
            double cos2 = 1 - mu * mu * (1 - cos1 * cos1);
            if (cos2 < 0) return null;
            double g = Math.Sqrt(cos2) - mu * cos1;
            m = mu * m + g * ny; nn = mu * nn + g * nz;
        }
        double toImage = (vertex[^1] - z) / nn;
        pts.Add(new Pt(vertex[^1], y + toImage * m));
        return pts;
    }
}
