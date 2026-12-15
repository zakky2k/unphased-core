// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class TileScenario {
    internal static (int Code, object Report) Run(JsonElement document, JsonSerializerOptions json, object runtime) {
        var fixture = document.Deserialize<Fixture>(json) ?? throw new JsonException("Expected a tile fixture.");
        if (fixture.Cases.Length == 0 || fixture.Cases.Select(c => c.Id).Distinct().Count() != fixture.Cases.Length)
            throw new ArgumentException("Supply unique tile case IDs.");
        var cases = fixture.Cases.Select(input => {
            var actual = Observe(input);
            return new { input.Id, input.Expected, Actual = actual, Passed = actual == input.Expected };
        }).ToArray();
        bool passed = cases.All(c => c.Passed);
        return (passed ? 0 : 1, new { version = 1, scenario = fixture.Scenario,
            status = passed ? "passed" : "failed", cases, runtime });
    }

    private static Observation Observe(Case input) {
        if (!double.IsFinite(input.Pitch) || input.Pitch <= 0 || input.Levels.Length == 0 ||
            input.Levels.Any(level => !double.IsFinite(level.Pitch) || level.Pitch <= 0 ||
                level.Width <= 0 || level.Height <= 0) || input.Side <= 0 ||
            input.Position.Length != 2 || input.Position.Any(p => !double.IsFinite(p)))
            throw new ArgumentException($"Invalid tile input {input.Id}.");

        var first = input.Levels[0];
        var level = input.Policy switch {
            "nearest" => input.Levels.MinBy(level => AtlasTileSelection.ScaleDistance(level.Pitch, input.Pitch))!,
            "reduction" when input.Levels.Length == 3 => input.Levels[AtlasTileSelection.SelectReduction(
                input.Pitch / first.Pitch, input.Levels[1].Reduction, input.Levels[2].Reduction) switch {
                    1 => 0,
                    var value when value == input.Levels[1].Reduction => 1,
                    _ => 2
                }],
            _ => throw new ArgumentException($"Unknown level policy for {input.Id}.")
        };
        double x, y;
        bool covered;
        if (input.Edge == "projected") {
            x = input.Position[0] / level.Reduction;
            y = input.Position[1] / level.Reduction;
            covered = AtlasTileSelection.ContainsProjected(x, y, level.Width, level.Height, .5);
        } else {
            if (input.Footprint is not [var west, var south, var east, var north] || east <= west || north <= south
                || input.Edge is not ("raster" or "inclusive"))
                throw new ArgumentException($"Invalid footprint for {input.Id}.");
            var bounds = new AtlasFootprint(west, south, east, north);
            double across = bounds.Offset(input.Position[0], input.Edge == "raster");
            covered = bounds.Contains(input.Position[1], across, includeEast: input.Edge == "inclusive");
            x = across * (level.Width / bounds.Span);
            y = (north - input.Position[1]) * (level.Height / (north - south));
        }
        if (!covered) return new(level.Id, "outside", null);
        var tile = AtlasTileAddress.AtPixel(Math.Clamp((int)x, 0, level.Width - 1),
            Math.Clamp((int)y, 0, level.Height - 1), input.Side);
        return new(level.Id, input.Available ? "covered" : "missing",
            AtlasTileSelection.Key(input.Cache, input.Source, level.Id, tile));
    }

    private sealed record Fixture(string Scenario, Case[] Cases);
    private sealed record Case(string Id, string Cache, string Source, string Policy, double Pitch,
        Level[] Levels, string Edge, double[] Position, int Side, bool Available, Observation Expected,
        double[]? Footprint = null);
    private sealed record Level(string Id, double Pitch, int Width, int Height, int Reduction = 1);
    private sealed record Observation(string Level, string Coverage, string? Tile);
}
