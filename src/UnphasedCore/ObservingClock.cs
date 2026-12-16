// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public static class ObservingClock {
    public static string? LocalZoneId(TimeZoneInfo zone) {
        if (zone.Id == "UTC") return "UTC";
        if (zone.HasIanaId) return zone.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var id) ? id : null;
    }

    public static PlannerSession Open(DateTimeOffset now, TimeZoneInfo zone, int nights = 1,
                                      DateOnly? firstNight = null) {
        var day = firstNight ?? ObservingNight.EndingDate(now, zone);
        if (day.Year is < 2 or > 9998)
            throw new ArgumentOutOfRangeException(nameof(now), "Choose a time within the supported observing nights.");
        var session = PlannerSession.Restore(now, zone, nights, firstNight);
        if (session.FirstNight.Year is < 2 or > 9998)
            throw new ArgumentOutOfRangeException(nameof(now), "Choose a time within the supported observing nights.");
        return session;
    }
}
