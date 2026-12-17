// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

/// <summary>System III body frame. Positions use equatorial radii, material uses kilometres.</summary>
public static class SaturnGrid {
    public const float Radius = 60268, Polar = 54364;
    private static readonly Vector3 Scale = new(1, 1, Radius / Polar);

    public static bool Intersect(Vector3 ray, Vector3 offset, out Vector3 position, out Vector3 normal) =>
        IoGrid.Intersect(Scale, ray, offset, out position, out normal);

    public static double West(Vector3 p) => (360 - Math.Atan2(p.Y, p.X) * 180 / Math.PI) % 360;
    public static double Opening(Vector3 p) => Math.Asin(Math.Clamp(p.Z, -1, 1)) * 180 / Math.PI;

    // Trace towards the observer or the Sun. A missing texture sample never opens a hole in the planet.
    public static float PlaneRadius(Vector3 start, Vector3 direction, bool forwardOnly = true) {
        if (direction.Z == 0) return float.PositiveInfinity;
        float t = -start.Z / direction.Z;
        if (forwardOnly && t < 0) return float.PositiveInfinity;
        return (start + direction * t).Length() * Radius;
    }

    // Fraction of the solar disc visible from a ring particle. In the scaled frame the
    // limb is locally straight over the small solar disc. Project its radius onto the limb normal.
    public static float Sunlight(Vector3 particle, Vector3 sun, float solarRadius) {
        Vector3 p = particle * Scale, d = sun * Scale;
        float t = -Vector3.Dot(p, d) / d.LengthSquared();
        if (t <= 0) return 1;
        Vector3 nearest = p + d * t;
        float length = nearest.Length();
        if (length < .99f) return 0;
        float halfWidth = t * solarRadius * (nearest * Scale).Length() / length;
        float x = (length - 1) / halfWidth;
        if (x >= 1) return 1;
        if (x <= -1) return 0;
        return .5f + (MathF.Asin(x) + x * MathF.Sqrt(1 - x*x)) / MathF.PI;
    }

    public static string? Region(float km) => km switch {
        >= 74658 and < 92000 => "C ring",
        >= 92000 and < 117580 => "B ring",
        >= 117580 and < 122050 => "Cassini Division",
        >= 133423 and < 133745 => "Encke gap",
        >= 136487 and < 136522 => "Keeler gap",
        >= 122050 and < 136770 => "A ring",
        >= 139826 and < 140612 => "F ring",
        _ => null
    };
}

/// <summary>Approximate single scattering and direct transmission for a thin ring layer.
/// Angles are represented by signed sines. Brightness coefficients are visual estimates.</summary>
public static class SaturnLight {
    public static double Transmission(double depth, double sine) =>
        depth <= 0 ? 1 : sine == 0 ? 0 : Math.Exp(-depth / Math.Abs(sine));

    public static double Scatter(double depth, double observer, double sun, double phaseDegrees) {
        if (depth <= 0 || sun == 0 || observer == 0) return 0;
        double m = Math.Abs(observer), s = Math.Abs(sun);
        double eye = Transmission(depth, m), light = Transmission(depth, s);
        if (observer * sun < 0) {
            // Difference quotient has a finite limit at equal absolute elevations.
            double through = Math.Abs(m - s) < .00001 * s
                ? light * (depth / s)
                : s * (light - eye) / (s - m);
            return .68 * through + .035 * (1 - eye) * s / (s + .1);
        }
        double reflection = s / (s + m) * (1 - eye * light);
        double opposition = 1 + (.1 + .18 * (1 - Math.Exp(-depth))) * Math.Exp(-phaseDegrees / 1.4);
        double phase = .55 + .45 * Math.Exp(-phaseDegrees / 26) + .6 * Math.Pow(phaseDegrees / 180, 6);
        return reflection * opposition * phase;
    }
}

/// <summary>One kilometre bins centred on integer radii. Integrate linear RGB
/// and opacity after applying the angle-dependent light model. Outside is vacuum.</summary>
public sealed class SaturnStrip {
    private readonly double start;
    private readonly (double R, double G, double B, double A)[] sums;

    public SaturnStrip(int firstKm, int count, Func<int, Vector4> sample) {
        start = firstKm - .5;
        sums = new (double, double, double, double)[count + 1];
        for (int i = 0; i < count; i++) {
            var v = sample(firstKm + i);
            var a = sums[i];
            sums[i + 1] = (a.R + v.X, a.G + v.Y, a.B + v.Z, a.A + v.W);
        }
    }

    private (double R, double G, double B, double A) Integral(double x) {
        x -= start;
        if (x <= 0) return default;
        if (x >= sums.Length - 1) return sums[^1];
        int i = (int)x;
        double t = x - i;
        var a = sums[i];
        var b = sums[i + 1];
        return (a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t,
                a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);
    }

    public Vector4 Average(double radius, double width) {
        if (!double.IsFinite(radius) || !double.IsFinite(width) || width <= 0) return default;
        var a = Integral(radius - width / 2);
        var b = Integral(radius + width / 2);
        return new((float)((b.R-a.R)/width), (float)((b.G-a.G)/width),
                   (float)((b.B-a.B)/width), (float)((b.A-a.A)/width));
    }
}
