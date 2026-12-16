// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class FrameScenario
{
    private sealed record Input(string Scenario, Case[] Cases);
    private sealed record Case(string Id, ViewerRenderRequest Request, string? ActiveId, bool Cancelled,
        bool Completed, string? PhotoBackend, string? ShadowBackend, string? Fallback, double? ElapsedMs,
        Observation Expected);
    private sealed record Observation(bool Valid, bool Accepted, long UnixMs, string CacheId, string Phase,
        int Width, int Height, string? PhotoBackend, string? ShadowBackend, string? Fallback, double? ElapsedMs);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime)
    {
        var scenario = input.Deserialize<Input>(json) ?? throw new JsonException("Expected frame cases.");
        if (scenario.Cases.Length == 0 || scenario.Cases.Select(c => c.Id).Distinct().Count() != scenario.Cases.Length)
            throw new ArgumentException("Expected uniquely named frame cases.");
        var cases = scenario.Cases.Select(item => {
            var request = item.Request;
            var outcome = new ViewerRenderOutcome(request, item.PhotoBackend, item.ShadowBackend,
                item.Fallback, item.ElapsedMs, item.Completed);
            var actual = new Observation(request.IsValid, request.IsValid && outcome.CanPresent(item.ActiveId, item.Cancelled),
                request.Instant.ToUnixTimeMilliseconds(), request.CacheId, request.Preview ? "preview" : "settled",
                request.Viewport.Width, request.Viewport.Height, outcome.PhotoBackend, outcome.ShadowBackend,
                outcome.Fallback, outcome.ElapsedMs);
            return new { item.Id, Status = actual == item.Expected ? "passed" : "failed", Actual = actual };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = scenario.Scenario,
            status = passed ? "passed" : "failed", cases, runtime });
    }
}
