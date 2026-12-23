// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using System.Runtime.InteropServices;
using Zakfo.Unphased.Core;

internal static class TerrainShadowScenario
{
    private sealed record Adaptive(string Id, string Operation, int Value, int Scale, bool Expected);

    private sealed record Input(string Scenario, Case[] Cases);
    private sealed record Case(string Id, TerrainShadowRequest Request, float[]? Expected);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime)
    {
        if (input.TryGetProperty("adaptive", out var adaptive) && adaptive.GetBoolean()) {
            var tests = input.GetProperty("cases").Deserialize<Adaptive[]>(json) ?? [];
            if (tests.Length == 0 || tests.Select(c => c.Id).Distinct().Count() != tests.Length)
                throw new ArgumentException("Expected unique adaptive cases.");
            var rows = tests.Select(c => {
                bool actual = c.Operation switch {
                    "pitch" => LunarTerrainPolicy.Refine(c.Value, c.Scale),
                    "edge" => c.Value >= LunarTerrainPolicy.EdgeContrast,
                    "repair" => LunarTerrainPolicy.AcceptCorrections(c.Value, c.Scale),
                    _ => throw new ArgumentException("Unknown adaptive operation.")
                };
                return new { c.Id, Status = actual == c.Expected ? "passed" : "failed", Actual = actual };
            }).ToArray();
            bool ok = rows.All(c => c.Status == "passed");
            return (ok ? 0 : 1, new { version = 1, scenario = "viewer.terrain-shadow",
                status = ok ? "passed" : "failed", cases = rows, runtime });
        }
        var options = new JsonSerializerOptions(json) { IncludeFields = true };
        var scenario = input.Deserialize<Input>(options) ?? throw new JsonException("Expected terrain shadow cases.");
        if (scenario.Cases.Length == 0 || scenario.Cases.Select(c => c.Id).Distinct().Count() != scenario.Cases.Length)
            throw new ArgumentException("Expected uniquely named terrain shadow cases.");
        var cases = scenario.Cases.Select(item => {
            float[]? actual = new float[TerrainShadowRequest.ConstantCount];
            try { item.Request.Pack(actual); }
            catch (ArgumentException) { actual = null; }
            bool matched = actual == null ? item.Expected == null :
                item.Expected != null && MemoryMarshal.AsBytes(actual.AsSpan())
                    .SequenceEqual(MemoryMarshal.AsBytes(item.Expected.AsSpan()));
            return new { item.Id, Status = matched ? "passed" : "failed", Actual = actual };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = scenario.Scenario,
            status = passed ? "passed" : "failed", cases, runtime });
    }
}
