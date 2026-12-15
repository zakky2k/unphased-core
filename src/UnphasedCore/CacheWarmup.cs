// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

/// <summary>Hosts supply ordered work and decide when they have capacity to run a slice.</summary>
public static class CacheWarmup
{
    public static IEnumerable<TKey> Missing<TKey>(IEnumerable<TKey> candidates, Func<TKey, bool> available,
        int budget) where TKey : notnull
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budget);
        return candidates.Distinct().Where(key => !available(key)).Take(budget);
    }

    public static IEnumerable<DateOnly> PlannerNights(DateOnly first, int visible, int neighbours = 10)
    {
        if (visible is < 1 or > PlannerSession.MaxNights)
            throw new ArgumentOutOfRangeException(nameof(visible));
        if (neighbours is < 0 or > 30) throw new ArgumentOutOfRangeException(nameof(neighbours));
        int low = new DateOnly(2, 1, 1).DayNumber;
        int high = new DateOnly(9998, 12, 31).DayNumber;
        for (int i = 0; i < visible && first.DayNumber + i <= high; i++)
            yield return first.AddDays(i);
        for (int distance = 1; distance <= neighbours; distance++) {
            if (first.DayNumber + visible - 1 + distance <= high) yield return first.AddDays(visible - 1 + distance);
            if (first.DayNumber - distance >= low) yield return first.AddDays(-distance);
        }
    }
}

/// <summary>Bounded LRU for a host's serial worker. Values are owned by that worker.</summary>
public sealed class RecentCache<TKey, TValue>(int capacity) where TKey : notnull
{
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> entries = new();
    private readonly LinkedList<(TKey Key, TValue Value)> order = new();
    private readonly int limit = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public int Count => entries.Count;
    public bool Contains(TKey key) => entries.ContainsKey(key);

    public TValue Get(TKey key, Func<TValue> create)
    {
        if (entries.TryGetValue(key, out var item)) {
            order.Remove(item);
            order.AddLast(item);
            return item.Value.Value;
        }
        var value = create();
        if (entries.Count == limit) {
            entries.Remove(order.First!.Value.Key);
            order.RemoveFirst();
        }
        entries.Add(key, order.AddLast((key, value)));
        return value;
    }
}

public readonly record struct PlannerNightKey(Site Site, string Zone, long UtcNoon)
{
    public PlannerNightKey(Site site, TimeZoneInfo zone, DateOnly morning)
        : this(site, zone.Id, ObservingNight.StartUtc(morning, zone).UtcTicks) { }
}
