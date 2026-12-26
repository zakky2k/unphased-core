// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;

namespace Zakfo.Unphased.Core;

/// <summary>Double precision components in the frame and units of the containing result.</summary>
public readonly record struct OrreryVector(double X, double Y, double Z) {
    public static OrreryVector operator +(OrreryVector a, OrreryVector b) =>
        new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static OrreryVector operator *(OrreryVector a, double s) => new(a.X * s, a.Y * s, a.Z * s);
}

/// <summary>Geometric heliocentric mean J2000 ecliptic state, in AU and AU per day.</summary>
public readonly record struct OrreryState(OrreryVector Position, OrreryVector Velocity);

/// <summary>Apparent, airless angles at the observing site, azimuth clockwise from north.</summary>
public readonly record struct OrreryHorizontal(double AltitudeDegrees, double AzimuthDegrees) {
    public bool AboveGeometricHorizon => AltitudeDegrees >= 0;
}

public static class OrreryEphemeris {
    public static readonly DateTimeOffset Start = new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset End = new(2100, 12, 31, 23, 59, 59, TimeSpan.Zero);
    private static readonly RotationMatrix Ecliptic = Astronomy.Rotation_EQJ_ECL();

    public static bool HasState(Body body, DateTimeOffset instant) => instant >= Start && instant <= End &&
        body is Body.Sun or Body.Mercury or Body.Venus or Body.Earth or Body.Moon or Body.Mars or
                Body.Jupiter or Body.Saturn or Body.Uranus or Body.Neptune;

    public static OrreryState? GetState(Body body, DateTimeOffset instant) {
        if (!HasState(body, instant)) return null;
        var state = Astronomy.RotateState(Ecliptic, Astronomy.HelioState(body, new AstroTime(instant.UtcDateTime)));
        return new(new(state.x, state.y, state.z), new(state.vx, state.vy, state.vz));
    }

    public static OrreryHorizontal? Observe(Body body, DateTimeOffset instant, Site site) {
        if (body == Body.Earth || !HasState(body, instant)) return null;
        if (!double.IsFinite(site.Lat) || Math.Abs(site.Lat) > 90 ||
            !double.IsFinite(site.Lon) || Math.Abs(site.Lon) > 180 ||
            !double.IsFinite(site.Elev) || site.Elev is < -500 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(site));
        var time = new AstroTime(instant.UtcDateTime);
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        var equator = Astronomy.Equator(body, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
        var horizon = Astronomy.Horizon(time, observer, equator.ra, equator.dec, Refraction.None);
        return new(horizon.altitude, horizon.azimuth);
    }

    /// <summary>Cubic Hermite interpolation of a bounded ephemeris interval.</summary>
    public static OrreryVector Interpolate(OrreryState first, OrreryState last, double durationDays, double fraction) {
        if (!double.IsFinite(durationDays) || durationDays <= 0 ||
            !double.IsFinite(fraction) || fraction is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(fraction), "Interpolation requires a positive interval and an in-range sample.");
        var t2 = fraction * fraction;
        var t3 = t2 * fraction;
        return first.Position * (2 * t3 - 3 * t2 + 1) +
            first.Velocity * ((t3 - 2 * t2 + fraction) * durationDays) +
            last.Position * (3 * t2 - 2 * t3) +
            last.Velocity * ((t3 - t2) * durationDays);
    }
}
