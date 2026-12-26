// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

public static class OrreryLighting {
    public const double AuKm = 149597870.7;
    public const double SolarRadiusKm = 695700;

    /// <summary>Visible fraction of the finite solar disc for one spherical occluder.</summary>
    public static double SolarVisibility(OrreryVector sample, OrreryVector occluder, double occluderRadiusKm) {
        if (!double.IsFinite(occluderRadiusKm) || occluderRadiusKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(occluderRadiusKm));
        var toSun = sample * -1;
        var toOccluder = occluder + toSun;
        var solarDistance = Math.Sqrt(Dot(toSun, toSun));
        var occluderDistance = Math.Sqrt(Dot(toOccluder, toOccluder));
        var solarRadius = SolarRadiusKm / AuKm;
        var occluderRadius = occluderRadiusKm / AuKm;
        if (solarDistance <= solarRadius || occluderDistance >= solarDistance || Dot(toSun, toOccluder) <= 0)
            return 1;
        if (occluderDistance <= occluderRadius)
            return 0;
        var a = Math.Asin(solarRadius / solarDistance);
        var b = Math.Asin(occluderRadius / occluderDistance);
        var separation = Math.Acos(Math.Clamp(Dot(toSun, toOccluder) / (solarDistance * occluderDistance), -1, 1));
        if (separation >= a + b) return 1;
        if (separation <= Math.Abs(a - b)) return b >= a ? 0 : 1 - b * b / (a * a);

        // The small angular discs overlap in two circular segments.
        var aSegment = (separation * separation + a * a - b * b) / (2 * separation);
        var bSegment = separation - aSegment;
        var occultedArea = Area(a, aSegment) + Area(b, bSegment);
        return Math.Clamp(1 - occultedArea / (Math.PI * a * a), 0, 1);
    }

    private static double Dot(OrreryVector a, OrreryVector b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    private static double Area(double radius, double chordDistance) =>
        radius * radius * Math.Acos(Math.Clamp(chordDistance / radius, -1, 1)) -
        chordDistance * Math.Sqrt(Math.Max(0, radius * radius - chordDistance * chordDistance));
}
