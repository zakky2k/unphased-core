// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class RenderPolicyScenario
{
    private sealed record Input(string Scenario, Case[] Cases);
    private sealed record Case(string Id, Decision Input, ViewerStagePath Expected);
    private sealed record Decision(bool UseGpu = true, bool Active = true, bool Supported = true,
        bool Eligible = true, string Adapter = "ready", long? RequiredBytes = null,
        long? AvailableBytes = null, bool Current = true, bool UsedGpu = true,
        bool CompletedCurrent = true, string? Failure = null);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime)
    {
        var scenario = input.Deserialize<Input>(json) ?? throw new JsonException("Expected render policy cases.");
        if (scenario.Cases.Length == 0 || scenario.Cases.Select(c => c.Id).Distinct().Count() != scenario.Cases.Length)
            throw new ArgumentException("Expected uniquely named policy cases.");
        var cases = scenario.Cases.Select(item => {
            var d = item.Input;
            var actual = ViewerRenderPolicy.Select(d.UseGpu, d.Active, d.Supported, d.Eligible, d.Adapter,
                d.RequiredBytes, d.AvailableBytes, d.Current).Complete(d.UsedGpu, d.CompletedCurrent, d.Failure);
            return new { item.Id, Status = actual == item.Expected ? "passed" : "failed", Actual = actual };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = scenario.Scenario,
            status = passed ? "passed" : "failed", cases, runtime });
    }
}
