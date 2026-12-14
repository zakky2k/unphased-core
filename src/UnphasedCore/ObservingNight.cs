// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>Observing nights are named for the morning on which they end.</summary>
public static class ObservingNight
{
    public static DateOnly EndingDate(DateTimeOffset instant, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(instant, zone);
        var day = DateOnly.FromDateTime(local.DateTime);
        return local.Hour < 12 ? day : day.AddDays(1);
    }

    public static DateTimeOffset StartUtc(DateOnly endingDate, TimeZoneInfo zone) =>
        LocalNoonUtc(endingDate.AddDays(-1), zone);

    /// <summary>Convert both local noons independently so offset changes affect elapsed time.</summary>
    public static ObservingNightInterval Interval(DateOnly endingDate, TimeZoneInfo zone, int nights = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(nights, 1);
        return new(StartUtc(endingDate, zone), LocalNoonUtc(endingDate.AddDays(nights - 1), zone));
    }

    private static DateTimeOffset LocalNoonUtc(DateOnly day, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(12, 0)), zone);
}

public readonly record struct ObservingNightInterval(DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    public double DurationMinutes => (EndUtc - StartUtc).TotalMinutes;
}
