namespace ShaferRefine;

/// <summary>
/// The object side of a built design: where each field's rays come from. At infinity they come in parallel, at the field
/// angle. With a finite object, each ray is the line from an object point, <see cref="Design.ObjectDistance"/> ahead of
/// the first vertex, to its point on the paraxial entrance pupil. The pupil is the one the stop has at any conjugate, its
/// diameter the focal length over the f-number, as a lens is marked: the f-number is the one at infinity, and the cone
/// at the image closes as the object comes in (<see cref="WorkingFNumber"/>).
/// </summary>
public static class Conjugates
{
    /// <summary>The entrance pupil's distance from the first vertex, and its radius, at the indices <paramref name="n"/>:
    /// the radius that brings the marginal ray to the stop's edge as the design wavelength's pupil does.</summary>
    public static (double Z, double Radius) Pupil(Design d, double[] n)
    {
        var nd = d.Indices(d.Spec.DesignWavelength);
        double stopEdge = d.Efl / (2 * d.Spec.FNumber) * StopHeight(d, nd);
        return (-Builder.ChiefRay(n, d.StopSurface, d.Thickness, d.Curvature).Y[0], stopEdge / StopHeight(d, n));
    }

    private static double StopHeight(Design d, double[] n) => Builder.MarginalHeights(n, d.Curvature, d.Thickness)[d.StopSurface];

    /// <summary>The object's height at <paramref name="fraction"/> of the field, mm, below the axis (so the image, inverted,
    /// is above it): the spec's height, or, for a field angle, where the paraxial chief ray of that angle at the design
    /// wavelength comes from. Only for a finite object.</summary>
    public static double ObjectHeight(Design d, double fraction)
    {
        if (d.Spec.FieldIsHeight) return fraction * d.Spec.HalfField;
        double pupil = -Builder.ChiefRay(d.Indices(d.Spec.DesignWavelength), d.StopSurface, d.Thickness, d.Curvature).Y[0];
        return Math.Tan(fraction * d.Spec.HalfField * Math.PI / 180) * (d.ObjectDistance + pupil);
    }

    /// <summary>The full field as an angle, degrees: the chief ray's in object space.</summary>
    public static double FieldAngle(Design d)
    {
        if (!d.Spec.Finite || !d.Spec.FieldIsHeight) return d.Spec.HalfField;
        double pupil = -Builder.ChiefRay(d.Indices(d.Spec.DesignWavelength), d.StopSurface, d.Thickness, d.Curvature).Y[0];
        return Math.Atan(ObjectHeight(d, 1) / (d.ObjectDistance + pupil)) * 180 / Math.PI;
    }

    /// <summary>The paraxial image height at <paramref name="fraction"/> of the field, mm: f tan(field) at infinity, the
    /// magnification times the object's height otherwise.</summary>
    public static double ImageHeight(Design d, double fraction) =>
        d.Spec.Finite ? -d.Spec.Magnification * ObjectHeight(d, fraction) : d.Efl * Math.Tan(fraction * d.Spec.HalfField * Math.PI / 180);

    /// <summary>A ray's start on the entrance pupil, (x, y, z) from the first vertex, and its direction, unit, at
    /// <paramref name="fraction"/> of the field through the pupil point (<paramref name="px"/>, <paramref name="py"/>),
    /// fractions of the pupil's radius.</summary>
    public static (double X, double Y, double Z, double L, double M, double N) Ray(Design d, double fraction, double px, double py,
        double pupilZ, double pupilRadius)
    {
        double x = px * pupilRadius, y = py * pupilRadius;
        if (!d.Spec.Finite)
        {
            double th = fraction * d.Spec.HalfField * Math.PI / 180;
            return (x, y, pupilZ, 0, Math.Sin(th), Math.Cos(th));
        }
        double dx = x, dy = y + ObjectHeight(d, fraction), dz = pupilZ + d.ObjectDistance;
        double norm = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        return (x, y, pupilZ, dx / norm, dy / norm, dz / norm);
    }

    /// <summary>The working f-number: 1 over twice the paraxial marginal ray's slope at the image, the ray from the axial
    /// object point through the pupil's edge. The f-number itself at infinity.</summary>
    public static double WorkingFNumber(Design d)
    {
        if (!d.Spec.Finite) return d.Spec.FNumber;
        var n = d.Indices(d.Spec.DesignWavelength);
        var (pz, r) = Pupil(d, n);
        double u0 = 1 / d.ObjectDistance, y1 = r * d.ObjectDistance / (d.ObjectDistance + pz);
        var (_, u) = Builder.Marginal(d.Spec, n, d.Curvature, d.Thickness, u0);
        return 1 / (2 * Math.Abs(y1 * u));
    }

    /// <summary>The paraxial marginal ray's heights, mm, at each surface: from infinity, or from the axial object point,
    /// through the pupil's edge.</summary>
    public static double[] MarginalHeights(Design d, double[] n)
    {
        var (pz, r) = Pupil(d, n);
        double u0 = d.ObjectSlope, y1 = d.Spec.Finite ? r * d.ObjectDistance / (d.ObjectDistance + pz) : r;
        return Builder.MarginalHeights(n, d.Curvature, d.Thickness, u0).Select(v => v * y1).ToArray();
    }

    /// <summary>The paraxial chief ray's heights, mm, at each surface, at full field.</summary>
    public static double[] ChiefHeights(Design d, double[] n)
    {
        double tan = ChiefSlope(d, n);
        return Builder.ChiefRay(n, d.StopSurface, d.Thickness, d.Curvature).Y.Select(v => v * tan).ToArray();
    }

    /// <summary>The paraxial chief ray's slope in object space at full field: tan(field) at infinity; from the object
    /// point to the center of the entrance pupil at these indices otherwise.</summary>
    public static double ChiefSlope(Design d, double[] n)
    {
        if (!d.Spec.Finite) return Math.Tan(d.Spec.HalfField * Math.PI / 180);
        double yb0 = Builder.ChiefRay(n, d.StopSurface, d.Thickness, d.Curvature).Y[0];
        return ObjectHeight(d, 1) / (d.ObjectDistance - yb0);
    }

    /// <summary>A thin lens's focal length for the magnification <paramref name="m"/> (negative) over the object-to-image
    /// distance <paramref name="track"/>: the unit of the limits when the lens is scaled to that distance.</summary>
    public static double NominalFocalLength(double m, double track) => track * -m / ((1 - m) * (1 - m));

    /// <summary>The conjugate of a finite-object design in words: magnification, the object's distance, the object-to-image
    /// distance, the focal length and the working f-number; empty for an object at infinity.</summary>
    public static string Describe(Design d) => !d.Spec.Finite ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture,
        "magnification {0:G4}, object {1:F1} mm before the first vertex, object to image {2:F1} mm, focal length {3:F1} mm, working f/{4:F1}",
        d.Spec.Magnification, d.ObjectDistance, d.ObjectDistance + d.Thickness.Sum(), d.Efl, WorkingFNumber(d));

    /// <summary>
    /// A note when the length limit is shorter than a thin lens's image distance for the magnification, f(1 − m): the image
    /// of a finite object lies about that far behind the lens, so hardly a lens, if any, can meet the limit. Null when the
    /// limit leaves room, or the object is at infinity.
    /// </summary>
    public static string? ShortLengthNote(LayoutSettings s)
    {
        double m = s.Magnification, behind = 1 - m;
        if (m == 0 || !(s.MaxLength < behind)) return null;
        return string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "The max length ({0:F0} mm) is short for magnification {1:G4}: the image lies about f(1 − m) = {2:F0} mm behind the lens, "
            + "so few lenses or none can meet it. Allow about {3:F0} mm or more.", s.MaxLength * s.Efl, m, behind * s.Efl, 1.5 * behind * s.Efl);
    }
}
