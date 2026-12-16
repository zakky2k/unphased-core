// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class CatalogueScenario {
    private sealed record Case(string Id, string Body, string Provider, bool Overlay, bool Busy, string[] Actions,
                               string[] Expected);
    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime) {
        var items = input.GetProperty("cases").Deserialize<Case[]>(json) ?? [];
        if (items.Length == 0 || items.Select(c => c.Id).Distinct().Count() != items.Length)
            throw new ArgumentException("Expected unique catalogue fixtures.");
        var cases = items.Select(c => {
            var state = new CataloguePolicy(true, true);
            string outcome = "ok";
            try {
                foreach (var action in c.Actions) state = state.Apply(action, c.Busy);
            } catch (InvalidOperationException) { outcome = "busy"; }
            catch (ArgumentException) { outcome = "invalid"; }
            string[] actual = [CataloguePolicy.Identity(c.Body, c.Provider), state.Registered ? "active" : "inactive",
                state.ShowInCoverage ? "show" : "hide", c.Overlay ? "on" : "off", outcome];
            return new { c.Id, actual, status = actual.SequenceEqual(c.Expected) ? "passed" : "failed" };
        }).ToArray();
        bool passed = cases.All(c => c.status == "passed");
        return (passed ? 0 : 1, new { version = 1, scenario = "archive.catalogue-policy", runtime,
            status = passed ? "passed" : "failed", cases });
    }
}
