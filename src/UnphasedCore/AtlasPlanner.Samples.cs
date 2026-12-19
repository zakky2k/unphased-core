// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using CosineKitty;

namespace Zakfo.Unphased.Core;

public static partial class AtlasPlanner {
    public static (double Fraction, double BrightSideDegrees) PhaseAt(Body body, Site site, DateTimeOffset time) {
        var at = new AstroTime(time.UtcDateTime);
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        var target = Astronomy.Equator(body, at, observer, EquatorEpoch.OfDate, Aberration.Corrected);
        var sunPosition = Astronomy.Equator(Body.Sun, at, observer, EquatorEpoch.OfDate, Aberration.Corrected);
        var planetPosition = Astronomy.Horizon(at, observer, target.ra, target.dec, Refraction.None);
        var sun = Astronomy.Horizon(at, observer, sunPosition.ra, sunPosition.dec, Refraction.None);
        const double radians = Math.PI / 180;
        double azimuthDifference = (sun.azimuth - planetPosition.azimuth) * radians;
        double sunAltitude = sun.altitude * radians;
        double planetAltitude = planetPosition.altitude * radians;
        // Project the Sun onto the planet's local sky plane. Positive X follows increasing
        // azimuth, and the screen's Y is down. The phase geometry starts lit on the right.
        double right = Math.Cos(sunAltitude) * Math.Sin(azimuthDifference);
        double up = Math.Cos(planetAltitude) * Math.Sin(sunAltitude)
            - Math.Sin(planetAltitude) * Math.Cos(sunAltitude) * Math.Cos(azimuthDifference);
        // The lunar phase angle uses the observer-to-Moon and Moon-to-Sun vectors.
        // The observer-to-Moon vector points away from the observer, reversing the cosine.
        double fraction = body == Body.Moon
            ? (1 - Math.Cos(Astronomy.AngleBetween(target.vec, sunPosition.vec - target.vec) * radians)) / 2
            : Astronomy.Illumination(body, at).phase_fraction;
        return (fraction, Math.Atan2(-up, right) / radians);
    }

    // The production host holds at most 32 bundles, with up to 17 overlay tracks per bundle.
    // Each bundle includes both endpoints. Assembly drops the shared seam once.
    private sealed class CacheState(int capacity, int neighbours) {
        internal int Neighbours { get; } = neighbours;
        internal readonly RecentCache<PlannerNightKey, NightPayload?> Nights = new(capacity);
        internal readonly RecentCache<(PlannerNightKey, string), DaySamples?> Tracks = new(capacity);
    }

    private readonly record struct PhaseSample(double fraction, double angle);
    private sealed record DaySamples(DateTimeOffset[] Times, double[] Sun, double[] Moon,
        double[] Illumination, double[][] Tracks, PhaseSample[][] Phases);

    private static DaySamples SampleDay(ObservingNightInterval interval, Site site, NightCalculator calculator,
        Body[] planets, Target[] targets, Body[] phaseBodies, CancellationToken token) {
        int count = checked((int)interval.DurationMinutes + 1);
        var times = new DateTimeOffset[count];
        var moon = new double[count];
        var illumination = new double[count];
        for (int i = 0; i < count; i++) {
            token.ThrowIfCancellationRequested();
            times[i] = interval.StartUtc.AddMinutes(i);
            var sample = calculator.MoonAt(times[i]);
            moon[i] = Math.Round(sample.Altitude, 3);
            illumination[i] = Math.Round(sample.IllumFraction, 4);
        }
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        double[] Sample(Func<AstroTime, Equatorial> equatorial) => times.Select(t => {
            token.ThrowIfCancellationRequested();
            var at = new AstroTime(t.UtcDateTime);
            var eq = equatorial(at);
            return Math.Round(Astronomy.Horizon(at, observer, eq.ra, eq.dec, Refraction.None).altitude, 3);
        }).ToArray();
        var sun = Sample(at => Astronomy.Equator(Body.Sun, at, observer, EquatorEpoch.OfDate, Aberration.None));
        var tracks = planets.Select(body =>
                Sample(at => Astronomy.Equator(body, at, observer, EquatorEpoch.OfDate, Aberration.Corrected)))
            .Concat(targets.Select(target => Sample(at => Astronomy.EquatorFromVector(Astronomy.RotateVector(
                Astronomy.Rotation_EQJ_EQD(at), Astronomy.VectorFromSphere(new Spherical(target.DecDegrees, target.RaHours * 15, 1), at))))))
            .ToArray();
        var phases = phaseBodies.Select(body => times.Select(t => {
            token.ThrowIfCancellationRequested();
            var phase = PhaseAt(body, site, t);
            return new PhaseSample(Math.Round(phase.Fraction, 5), Math.Round(phase.BrightSideDegrees, 2));
        }).ToArray()).ToArray();
        return new(times, sun, moon, illumination, tracks, phases);
    }

    private static T[] Merge<T>(DaySamples[] nights, Func<DaySamples, T[]> track, int length) {
        var merged = new T[length];
        int position = 0;
        for (int i = 0; i < nights.Length; i++) {
            var chunk = track(nights[i]);
            int count = chunk.Length - (i == nights.Length - 1 ? 0 : 1);
            Array.Copy(chunk, 0, merged, position, count);
            position += count;
        }
        return merged;
    }
}
