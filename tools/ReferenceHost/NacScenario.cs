// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class NacScenario {
    private sealed record Control(string Id, double Latitude, double Longitude, double[] Grid, int[] Expected);
    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var controls = input.GetProperty("cases").Deserialize<Control[]>(json) ?? [];
        if (controls.Length == 0 || controls.Select(c => c.Id).Distinct().Count() != controls.Length)
            throw new ArgumentException("Expected unique NAC control points.");
        var cases = controls.Select(c => {
            var g = c.Grid;
            var (x, y) = LunarTerrainGrid.Pixel(c.Latitude, c.Longitude, g[0], g[1], g[2], g[3],
                                                (int)g[4], g[5], 1737400, g[6]);
            int[] actual = double.IsFinite(x) && double.IsFinite(y)
                ? [(int)Math.Round(x * 1000), (int)Math.Round(y * 1000)] : [];
            return new { c.Id, actual, status = actual.SequenceEqual(c.Expected) ? "passed" : "failed" };
        }).ToArray();
        bool passed = cases.All(c => c.status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = "archive.nac-grid", runtime,
            status = passed ? "passed" : "failed", cases });
    }
}
