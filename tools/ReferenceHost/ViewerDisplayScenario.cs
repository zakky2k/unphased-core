// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class ViewerDisplayScenario
{
    private sealed record Input(string Scenario, Case[] Cases);
    private sealed record Case(string Id, string Body, string Selection, Dictionary<string, bool> Assets,
        Dictionary<string, JsonElement> Preferences, JsonElement Expected);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime)
    {
        var scenario = input.Deserialize<Input>(json) ?? throw new JsonException("Expected Viewer display cases.");
        if (scenario.Cases.Length == 0 || scenario.Cases.Select(c => c.Id).Distinct().Count() != scenario.Cases.Length)
            throw new ArgumentException("Expected uniquely named Viewer display cases.");
        var cases = scenario.Cases.Select(item => {
            var display = ViewerDisplaySettings.Resolve(item.Body, item.Selection, item.Assets, item.Preferences);
            var request = display.Apply(new ViewerRenderRequest("display", item.Body, "cache", DateTimeOffset.UnixEpoch,
                new Site(0, 0, 0), "", new ViewerViewport(576, 384, 1, 1, 0, 0, 0, 0), false,
                false, false, false));
            var actual = new {
                display.Mode, display.GlobePhoto, request.HorizonUp, request.UseGpu, request.FullResolutionShadows,
                settings = item.Expected.GetProperty("settings").EnumerateObject()
                    .ToDictionary(p => p.Name, p => display.Settings[p.Name]),
                available = item.Expected.GetProperty("available").EnumerateObject()
                    .ToDictionary(p => p.Name, p => display.Available.Contains(p.Name))
            };
            bool passed = request.IsValid && JsonElement.DeepEquals(JsonSerializer.SerializeToElement(actual, json), item.Expected);
            return new { item.Id, Status = passed ? "passed" : "failed", Actual = actual };
        }).ToArray();
        bool passed = cases.All(c => c.Status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = scenario.Scenario,
            status = passed ? "passed" : "failed", cases, runtime });
    }
}
