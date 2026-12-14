// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>Visible samples in UTC. Clip each series independently for sparse plugin payloads.</summary>
public sealed class PlannerSamples
{
    public IReadOnlyList<(DateTimeOffset Time, double Altitude)> Sun { get; }
    public IReadOnlyList<(DateTimeOffset Time, double Altitude)> Moon { get; }
    public IReadOnlyList<(DateTimeOffset Time, double Fraction)> Illumination { get; }

    public PlannerSamples(NightPayload frame, double durationMinutes)
    {
        if (!double.IsFinite(durationMinutes) || durationMinutes <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMinutes));
        var start = frame.FrameNoon;
        var end = start.AddMinutes(durationMinutes);
        Sun = Clip(frame.SunSeries, start, end, s => (s.Time, s.Altitude));
        Moon = Clip(frame.MoonSamples, start, end, s => (s.Time, s.Altitude));
        Illumination = Clip(frame.MoonSamples, start, end, s => (s.Time, s.IllumFraction));
    }

    // Only interpolate between real samples. Do not duplicate an existing endpoint or
    // extrapolate beyond the last available night.
    private static List<(DateTimeOffset Time, double Value)> Clip<T>(IReadOnlyList<T> source,
        DateTimeOffset start, DateTimeOffset end, Func<T, (DateTimeOffset Time, double Value)> project)
    {
        var kept = new List<(DateTimeOffset, double)>(source.Count);
        for (int i = 0; i < source.Count; i++) {
            var point = project(source[i]);
            if (point.Time < start) continue;
            if (kept.Count == 0 && i > 0 && point.Time > start)
                kept.Add((start, Interpolate(project(source[i-1]), point, start)));
            if (point.Time > end) {
                if (kept.Count > 0) kept.Add((end, Interpolate(project(source[i-1]), point, end)));
                break;
            }
            kept.Add(point);
            if (point.Time == end) break;
        }
        return kept;
    }

    private static double Interpolate((DateTimeOffset Time, double Value) a,
        (DateTimeOffset Time, double Value) b, DateTimeOffset at)
    {
        double span = (b.Time - a.Time).TotalMinutes;
        double f = span <= 0 ? 0 : (at - a.Time).TotalMinutes / span;
        return a.Value + f * (b.Value - a.Value);
    }

    /// <summary>Linear interpolation for a chart marker. Missing coverage remains missing.</summary>
    public static double ValueAt(IReadOnlyList<(DateTimeOffset Time, double Value)> series, DateTimeOffset at)
    {
        if (series.Count == 0 || at < series[0].Time || at > series[^1].Time) return double.NaN;
        int low = 0, high = series.Count - 1;
        while (low < high) {
            int mid = low + (high - low + 1) / 2;
            if (series[mid].Time <= at) low = mid;
            else high = mid - 1;
        }
        return low == series.Count - 1 ? series[low].Value : Interpolate(series[low], series[low+1], at);
    }
}
