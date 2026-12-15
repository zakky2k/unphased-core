// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using Zakfo.Unphased.Core;

internal sealed record WarmupObservation(int[] PlannerOrder, int[] Missing, int[] ViewerRemaining,
    bool Bounded, bool Recentered, int[] SingleNightCounts, int[] SevenNightCounts)
{
    internal static WarmupObservation Observe()
    {
        var first = new DateOnly(2026, 3, 29);
        int Offset(DateOnly date) => date.DayNumber - first.DayNumber;
        var order = CacheWarmup.PlannerNights(first, 7).ToArray();
        var cached = order.Take(8).ToHashSet();
        var missing = CacheWarmup.Missing(order, cached.Contains, 3).Select(Offset).ToArray();
        // The Viewer adapter identifies its six existing overview views by index.
        // The browser replay verifies these IDs against the actual source geometry.
        var viewer = CacheWarmup.Missing(Enumerable.Range(0, 6), index => index is 0 or 1 or 2 or 3, 2).ToArray();
        var recent = new RecentCache<int, int>(2);
        recent.Get(0, () => 0);
        recent.Get(1, () => 1);
        recent.Get(0, () => throw new InvalidOperationException("Expected a hit."));
        recent.Get(2, () => 2);
        int[] Counts(int visible) => new[] { 0, 10, 20, 30 }
            .Select(radius => CacheWarmup.PlannerNights(first, visible, radius).Distinct().Count()).ToArray();
        return new(order.Take(11).Select(Offset).ToArray(), missing, viewer,
            recent.Count == 2 && recent.Contains(0) && !recent.Contains(1) && recent.Contains(2),
            CacheWarmup.Missing(CacheWarmup.PlannerNights(first.AddDays(1), 7), cached.Contains, 1)
                .Select(Offset).SequenceEqual([8]), Counts(1), Counts(7));
    }
}
