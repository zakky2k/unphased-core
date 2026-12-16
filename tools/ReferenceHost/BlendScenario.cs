// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class BlendScenario {
    private sealed record Case(string Id, double Position, double Start, double End,
        bool BaseVisible, double? Expected);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var items = input.GetProperty("cases").Deserialize<Case[]>(json) ?? [];
        if (items.Length == 0 || items.Select(c => c.Id).Distinct().Count() != items.Length)
            throw new ArgumentException("Expected unique blend fixtures.");
        var cases = items.Select(c => {
            double? actual;
            try { actual = ViewerBlendPolicy.Weight(c.Position, c.Start, c.End, c.BaseVisible); }
            catch (ArgumentException) { actual = null; }
            bool ok = actual == c.Expected || (actual is double a && c.Expected is double e && Math.Abs(a - e) <= 1e-6);
            return new { c.Id, Actual = actual, Status = ok ? "passed" : "failed" };
        }).ToArray();
        var defaults = new[] { 2d, 3, 4, 5, 5.25, 6, 6.5, 7.75, 9 }.Select(zoom => {
            var weights = ViewerBlendPolicy.Mars(zoom, true, true);
            return new { zoom, weights.Photo, weights.Terrain };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = "viewer.blend-weights", runtime,
            policy = ViewerBlendPolicy.Id, defaults, status = passed ? "passed" : "failed", cases });
    }
}
