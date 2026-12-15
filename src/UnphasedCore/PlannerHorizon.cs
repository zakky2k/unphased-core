// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

using CosineKitty;

public readonly record struct HorizonSample(double Minutes, double Azimuth, double Altitude, double Horizon)
{
    public double Clearance => Altitude - Horizon;
}

public static class PlannerHorizon
{
    private const int StepMinutes = 5;

    // Samples include the viewport end and, when needed, the tail of the dark window.
    public static HorizonSample[]? Project(double frameEnd, double windowEnd,
        Func<double, (double Altitude, double Azimuth)> horizontal, Func<double, double>? horizon,
        Func<bool>? cancelled = null)
    {
        if (horizon is null) return null;
        var samples = new List<HorizonSample>();
        double end = Math.Max(frameEnd, windowEnd);
        for (double minutes = 0;;) {
            if (cancelled?.Invoke() == true) return null;
            var (altitude, azimuth) = horizontal(minutes);
            double boundary = horizon(azimuth);
            if (!double.IsFinite(altitude) || !double.IsFinite(azimuth) || !double.IsFinite(boundary))
                throw new InvalidOperationException("The reference position or custom horizon is unavailable.");
            samples.Add(new(minutes, azimuth, altitude, boundary));
            if (minutes == end) return samples.ToArray();
            minutes = Math.Min(minutes + StepMinutes, minutes < frameEnd ? frameEnd : end);
        }
    }

    // The points supplied by the observing profile are sorted with duplicate bearings removed.
    public static double AltitudeAt(IReadOnlyList<(double Azimuth, double Altitude)> points, double azimuth)
    {
        azimuth = Bearing(azimuth);
        int low = 0, high = points.Count;
        while (low < high) {
            int middle = (low + high) / 2;
            if (points[middle].Azimuth <= azimuth) low = middle + 1;
            else high = middle;
        }
        var (a, h) = points[(low + points.Count - 1) % points.Count];
        var (b, k) = points[low % points.Count];
        return h + (k - h) * Bearing(azimuth - a) / Bearing(b - a);
    }

    public static HorizonSample SampleAt(IReadOnlyList<HorizonSample> samples, double minutes)
    {
        int low = 0, high = samples.Count - 1;
        while (high - low > 1) {
            int middle = (low + high) / 2;
            if (samples[middle].Minutes <= minutes) low = middle;
            else high = middle;
        }
        var before = samples[low];
        var after = samples[high];
        if (high == low) return before;
        double fraction = Math.Clamp((minutes - before.Minutes) / (after.Minutes - before.Minutes), 0, 1);
        double arc = Math.IEEERemainder(after.Azimuth - before.Azimuth, 360);
        return new(minutes, Bearing(before.Azimuth + arc * fraction),
            before.Altitude + (after.Altitude - before.Altitude) * fraction,
            before.Horizon + (after.Horizon - before.Horizon) * fraction);
    }

    public static int ClearMinutes(IReadOnlyList<HorizonSample> samples,
        IReadOnlyList<(double Start, double End)> windows, double offset = 0) =>
        ObservingWindows.WholeMinutes(windows.Sum(window =>
            TimeAboveHorizon(samples, window.Start + offset, window.End + offset)));

    public static double TimeAboveHorizon(IReadOnlyList<HorizonSample> samples, double start, double end)
    {
        double duration = 0;
        for (int i = 1; i < samples.Count; i++) {
            var before = samples[i - 1].Minutes;
            var after = samples[i].Minutes;
            if (after <= start) continue;
            if (before >= end) break;
            double low = samples[i - 1].Clearance, high = samples[i].Clearance;
            if (low <= 0 && high <= 0) continue;
            if (low <= 0 || high <= 0) {
                double crossing = before - low / (high - low) * (after - before);
                if (low <= 0) before = crossing;
                else after = crossing;
            }
            duration += Math.Max(0, Math.Min(after, end) - Math.Max(before, start));
        }
        return duration;
    }

    public static Func<double, (double Altitude, double Azimuth)> ObserverTrack(
        Site site, DateTimeOffset start, Body body) =>
        ObserverTrack(site, start, (at, observer) => Astronomy.Equator(body, at, observer, EquatorEpoch.OfDate,
            body is Body.Sun or Body.Moon ? Aberration.None : Aberration.Corrected));

    public static Func<double, (double Altitude, double Azimuth)> ObserverTrack(
        Site site, DateTimeOffset start, double raHours, double decDegrees) =>
        ObserverTrack(site, start, (at, _) => Astronomy.EquatorFromVector(Astronomy.RotateVector(
            Astronomy.Rotation_EQJ_EQD(at), Astronomy.VectorFromSphere(new Spherical(decDegrees, raHours * 15, 1), at))));

    private static Func<double, (double, double)> ObserverTrack(
        Site site, DateTimeOffset start, Func<AstroTime, Observer, Equatorial> equatorial)
    {
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        return minutes => {
            var at = new AstroTime(start.AddMinutes(minutes).UtcDateTime);
            var eq = equatorial(at, observer);
            var result = Astronomy.Horizon(at, observer, eq.ra, eq.dec, Refraction.None);
            return (result.altitude, result.azimuth);
        };
    }

    private static double Bearing(double azimuth) => (azimuth % 360 + 360) % 360;
}
