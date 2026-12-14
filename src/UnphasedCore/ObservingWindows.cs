// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>Intervals in elapsed minutes since frame noon, for the first sunset-to-sunrise window.</summary>
public readonly record struct ObservingWindows(
    IReadOnlyList<(double Start, double End)> Dark,
    IReadOnlyList<(double Start, double End)> Moonless,
    int DarkMinutes, int MoonlessMinutes)
{
    public static ObservingWindows For(NightPayload payload)
    {
        var dark = AstronomicalDarkIntervals(payload);
        var moonless = MoonlessIntervals(payload, dark);
        double total = 0;
        foreach (var interval in moonless) total += interval.End - interval.Start;
        // Keep the calculator's astronomical total and round moonless time once after summing.
        return new(dark, moonless, payload.DarkMinutes, WholeMinutes(total));
    }

    public static int WholeMinutes(double minutes) => (int)Math.Floor(minutes + 1e-9);

    private static List<(double Start, double End)> AstronomicalDarkIntervals(NightPayload payload) {
        var intervals = new List<(double, double)>();
        double? start = null;
        foreach (var transition in payload.Events) {
            if (transition.Time < payload.NightStart || transition.Time > payload.NightEnd || transition.Band != "astronomical")
                continue;
            double minutes = (transition.Time - payload.FrameNoon).TotalMinutes;
            if (transition.Edge == "start") start = minutes;
            else if (transition.Edge == "end" && start.HasValue && minutes > start.Value) {
                intervals.Add((start.Value, minutes));
                start = null;
            }
        }
        return intervals;
    }

    private static List<(double Start, double End)> MoonlessIntervals(NightPayload payload,
        IReadOnlyList<(double Start, double End)> dark) {
        var intervals = new List<(double, double)>();
        if (dark.Count == 0) return intervals;

        var crossings = payload.Moon.Rise.Select(time => (Time: time, MoonUp: true))
            .Concat(payload.Moon.Set.Select(time => (Time: time, MoonUp: false)))
            .OrderBy(crossing => crossing.Time).ToArray();
        foreach (var (darkStart, darkEnd) in dark) {
            var startTime = payload.FrameNoon.AddMinutes(darkStart);
            int first = Array.FindIndex(crossings, crossing => crossing.Time > startTime);
            if (first < 0) first = crossings.Length;
            // A rise or set identifies the state on both sides of the crossing.
            // With no crossings the Moon stays on the same side of the horizon.
            bool down = first < crossings.Length ? crossings[first].MoonUp
                : crossings.Length > 0 ? !crossings[^1].MoonUp
                : payload.MoonSamples.FirstOrDefault(sample => sample.Altitude != 0)?.Altitude < 0;
            double from = darkStart;
            for (int i = first; i < crossings.Length; i++) {
                double next = (crossings[i].Time - payload.FrameNoon).TotalMinutes;
                if (next >= darkEnd) break;
                if (down && next > from) intervals.Add((from, next));
                down = !crossings[i].MoonUp;
                from = next;
            }
            if (down) intervals.Add((from, darkEnd));
        }
        return intervals;
    }
}
