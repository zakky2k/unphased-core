// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using System.Text.Json.Serialization;
using Zakfo.Unphased.Core;

internal static class ShadowStageScenario
{
    private sealed record Scenario([property: JsonPropertyName("scenario")] string ScenarioId, Case[] Cases);
    private sealed record Case(string Id, JsonElement Input, JsonElement Expected, bool Mars = false);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var options = new JsonSerializerOptions(json);
        options.Converters.Add(new JsonStringEnumConverter<ViewerShadowStage>(JsonNamingPolicy.CamelCase, false));
        var scenario = input.Deserialize<Scenario>(options) ?? throw new JsonException("Expected shadow stage cases.");
        if (scenario.Cases.Length == 0 || scenario.Cases.Select(c => c.Id).Distinct().Count() != scenario.Cases.Length)
            throw new ArgumentException("Expected uniquely named shadow stage cases.");
        var cases = scenario.Cases.Select(item => {
            JsonElement actual = item.Mars
                ? JsonSerializer.SerializeToElement(ViewerShadowStages.PlanMars(item.Input.Deserialize<MarsShadowInput>(options)), options)
                : JsonSerializer.SerializeToElement(ViewerShadowStages.Plan(item.Input.Deserialize<ViewerShadowInput>(options)), options);
            return new { item.Id, Status = JsonElement.DeepEquals(actual, item.Expected) ? "passed" : "failed", Actual = actual };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = scenario.ScenarioId,
            status = passed ? "passed" : "failed", cases, runtime,
            // Atlas Server uses slope-only motion and budgets full detail separately.
            marsTable = Enumerable.Range(0, 32).Select(bits => {
                bool Flag(int bit) => (bits & (1 << bit)) != 0;
                var plan = ViewerShadowStages.PlanMars(new(Flag(0), Flag(1), Flag(2), Flag(3), Flag(4), true, false));
                return (plan.Global ? 1 : 0) | (plan.Regional ? 2 : 0) | (plan.Trace ? 4 : 0);
            }) });
    }
}
