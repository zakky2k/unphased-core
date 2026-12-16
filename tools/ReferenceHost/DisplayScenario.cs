// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class DisplayScenario {
    private sealed record Case(string Id, DateTimeOffset Value, DisplayFormat Format, bool Seconds, string[] Expected);
    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var items = input.GetProperty("cases").Deserialize<Case[]>(json) ?? [];
        if (items.Length == 0 || items.Select(c => c.Id).Distinct().Count() != items.Length)
            throw new ArgumentException("Expected unique clock fixtures.");
        var cases = items.Select(c => {
            var f = c.Format;
            string[] actual = [f.Date(c.Value.DateTime), f.Clock(c.Value, false, c.Seconds),
                f.Date(c.Value.UtcDateTime), f.Clock(c.Value, true, c.Seconds)];
            return new { c.Id, actual, status = actual.SequenceEqual(c.Expected) ? "passed" : "failed" };
        }).ToArray();
        bool passed = cases.All(c => c.status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = "display.date-time", runtime,
            status = passed ? "passed" : "failed", cases });
    }
}
