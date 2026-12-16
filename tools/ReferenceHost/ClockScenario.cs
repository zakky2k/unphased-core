// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class ClockScenario {
    private sealed record Case(string Id, DateTimeOffset Now, string Server, string? Override,
        DateTimeOffset? Selected, string[] Expected);
    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var items = input.GetProperty("cases").Deserialize<Case[]>(json) ?? [];
        if (items.Length == 0 || items.Select(c => c.Id).Distinct().Count() != items.Length)
            throw new ArgumentException("Expected unique clock fixtures.");
        var cases = items.Select(c => {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(c.Override ?? c.Server);
            var format = new DisplayFormat();
            string[] actual;
            try {
                var session = ObservingClock.Open(c.Selected ?? c.Now, zone);
                var utc = session.SelectedUtc!.Value;
                var local = TimeZoneInfo.ConvertTime(utc, zone);
                actual = [ObservingClock.LocalZoneId(zone) ?? "unresolved", format.Date(local.DateTime),
                    format.Clock(local, false), format.Clock(utc, true), session.FirstNight.ToString("yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture)];
                if (utc != (c.Selected ?? c.Now)) throw new InvalidOperationException("Instant drift");
            } catch (ArgumentOutOfRangeException) { actual = ["out-of-range"]; }
            return new { c.Id, actual, status = actual.SequenceEqual(c.Expected) ? "passed" : "failed" };
        }).ToArray();
        bool passed = cases.All(c => c.status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = "observing.clock-source", runtime,
            status = passed ? "passed" : "failed", cases });
    }
}
