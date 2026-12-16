// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using System.Text.Json.Serialization;
using Zakfo.Unphased.Core;

internal static class ShadowStageScenario
{
    private sealed record Scenario([property: JsonPropertyName("scenario")] string ScenarioId, Case[] Cases);
    private sealed record Case(string Id, ViewerShadowInput Input, ViewerShadowPlan Expected);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var options = new JsonSerializerOptions(json);
        options.Converters.Add(new JsonStringEnumConverter<ViewerShadowStage>(JsonNamingPolicy.CamelCase, false));
        var scenario = input.Deserialize<Scenario>(options) ?? throw new JsonException("Expected shadow stage cases.");
        if (scenario.Cases.Length == 0 || scenario.Cases.Select(c => c.Id).Distinct().Count() != scenario.Cases.Length)
            throw new ArgumentException("Expected uniquely named shadow stage cases.");
        var cases = scenario.Cases.Select(item => {
            var actual = ViewerShadowStages.Plan(item.Input);
            return new { item.Id, Status = actual == item.Expected ? "passed" : "failed",
                Actual = JsonSerializer.SerializeToElement(actual, options) };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = scenario.ScenarioId,
            status = passed ? "passed" : "failed", cases, runtime });
    }
}
