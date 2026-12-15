// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>A Planner window and its optional marker. The chart includes both noon endpoints.</summary>
public readonly record struct PlannerSession
{
    public const int MaxNights = 7;

    public DateOnly FirstNight { get; }
    public int Nights { get; }
    public TimeZoneInfo Zone { get; }
    public ObservingNightInterval Interval { get; }
    public DateTimeOffset? SelectedUtc { get; private init; }
    public double? SelectedMinutes => (SelectedUtc - Interval.StartUtc)?.TotalMinutes;

    public PlannerSession(DateOnly firstNight, TimeZoneInfo zone, int nights = 1)
    {
        ArgumentNullException.ThrowIfNull(zone);
        FirstNight = firstNight;
        Zone = zone;
        Nights = Math.Clamp(nights, 1, MaxNights);
        Interval = ObservingNight.Interval(firstNight, zone, Nights);
    }

    /// <summary>Keep a saved range only when the known instant is still visible in this zone.</summary>
    public static PlannerSession Restore(DateTimeOffset instant, TimeZoneInfo zone, int nights = 1,
                                         DateOnly? firstNight = null)
    {
        var window = new PlannerSession(firstNight ?? ObservingNight.EndingDate(instant, zone), zone, nights);
        if (!window.Contains(instant))
            window = new PlannerSession(ObservingNight.EndingDate(instant, zone), zone, nights);
        return window with { SelectedUtc = instant.ToUniversalTime() };
    }

    private bool Contains(DateTimeOffset instant) => instant >= Interval.StartUtc && instant <= Interval.EndUtc;

    // Scrubbing uses the cached interval. No zone conversion or chart sampling on pointer movement.
    public PlannerSession SelectMinutes(double? minutes)
    {
        if (minutes is not double value) return this with { SelectedUtc = null };
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(minutes));
        var offset = Math.Clamp(value, 0, Interval.DurationMinutes);
        return this with { SelectedUtc = Interval.StartUtc.AddMinutes(offset) };
    }

    public PlannerSession StepMinutes(double delta, double initial = 0) =>
        SelectMinutes((SelectedMinutes ?? initial) + delta);

    /// <summary>Edit the UTC clock on the marker's UTC date.</summary>
    public PlannerSession EditUtcTime(TimeOnly time)
    {
        if (SelectedUtc is not { } marker)
            throw new InvalidOperationException("Select a chart time first.");
        var instant = new DateTimeOffset(DateOnly.FromDateTime(marker.UtcDateTime).ToDateTime(time, DateTimeKind.Utc));
        if (Contains(instant))
            return this with { SelectedUtc = instant };
        throw new ArgumentOutOfRangeException(nameof(time), "Choose a UTC time inside the visible chart.");
    }

    /// <summary>Keep the elapsed position on the chart, clipping to a shorter night if necessary.</summary>
    public PlannerSession GoTo(DateOnly firstNight, TimeZoneInfo? zone = null)
    {
        var target = new PlannerSession(firstNight, zone ?? Zone, Nights);
        if (SelectedUtc is not { } instant) return target;
        var elapsed = instant - Interval.StartUtc;
        var span = target.Interval.EndUtc - target.Interval.StartUtc;
        return target with { SelectedUtc = elapsed < span ? target.Interval.StartUtc + elapsed : target.Interval.EndUtc };
    }

    public PlannerSession MoveDays(int days) => GoTo(FirstNight.AddDays(days));

    /// <summary>Step within the dates supported by the Planner entry controls.</summary>
    public PlannerSession StepLocalDay(int step, out bool adjusted)
    {
        if (step is not (-1 or 1))
            throw new ArgumentOutOfRangeException(nameof(step));
        adjusted = false;
        int day = FirstNight.DayNumber + step;
        return day >= new DateOnly(2, 1, 1).DayNumber && day <= new DateOnly(9998, 12, 31).DayNumber
            ? NavigateLocal(DateOnly.FromDayNumber(day), out adjusted) : this;
    }

    public PlannerSession WithZone(TimeZoneInfo zone) => GoTo(FirstNight, zone);

    /// <summary>Either keep the chart anchored, or shift the fewest nights to retain the instant.</summary>
    public PlannerSession Resize(int nights, bool keepSelection = false)
    {
        var window = new PlannerSession(FirstNight, Zone, nights);
        if (SelectedUtc is not { } instant) return window;
        if (window.Contains(instant)) return window with { SelectedUtc = instant };
        if (!keepSelection) return window with { SelectedUtc = window.Interval.EndUtc };
        // A marker exactly at noon can stay on the preceding chart's right edge.
        var last = ObservingNight.EndingDate(instant.AddTicks(-1), Zone);
        return new PlannerSession(last.AddDays(1 - window.Nights), Zone, window.Nights) with { SelectedUtc = instant };
    }

    /// <summary>Move the selected site-clock time by calendar days, including across offset changes.</summary>
    public PlannerSession NavigateLocal(DateOnly firstNight, out bool adjusted)
    {
        adjusted = false;
        if (SelectedUtc is not { } instant) return GoTo(firstNight);
        var previous = TimeZoneInfo.ConvertTime(instant, Zone);
        var local = previous.DateTime.AddDays(firstNight.DayNumber - FirstNight.DayNumber);
        if (Zone.IsInvalidTime(local))
        {
            // Gaps need not be an hour. Use the actual difference between adjacent offsets.
            local += Zone.GetUtcOffset(local.AddDays(1)) - Zone.GetUtcOffset(local.AddDays(-1));
            adjusted = true;
        }
        var offset = Zone.GetUtcOffset(local);
        if (Zone.IsAmbiguousTime(local))
        {
            var offsets = Zone.GetAmbiguousTimeOffsets(local);
            offset = offsets.Contains(previous.Offset) ? previous.Offset : offsets.Max();
        }
        return Restore(new DateTimeOffset(local, offset), Zone, Nights, firstNight);
    }
}
