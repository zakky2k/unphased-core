// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zakfo.Unphased.Core;

var json = new JsonSerializerOptions {
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    AllowDuplicateProperties = false,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
};

int Write(int code, object result)
{
    Console.WriteLine(JsonSerializer.Serialize(result, json));
    return code;
}

int RunSession(Scenario request, TimeZoneInfo zone, object runtime)
{
    var actions = request.Actions.Deserialize<SessionActions>(json)
        ?? throw new JsonException("Expected session actions.");
    var expected = request.Expected.Deserialize<SessionObservation>(json)
        ?? throw new JsonException("Expected a session observation.");
    if (expected.NavigatedUtc is { Kind: not DateTimeKind.Utc } || expected.SelectedUtc is { Kind: not DateTimeKind.Utc } ||
        expected.StartUtc.Kind != DateTimeKind.Utc || expected.EndUtc.Kind != DateTimeKind.Utc)
        throw new ArgumentException("Use UTC timestamps ending in Z.");
    if (actions.Resize is < 1 or > 7)
        throw new ArgumentException("Resize to 1 to 7 nights.");

    var start = Stopwatch.GetTimestamp();
    var initial = PlannerSession.Restore(request.ClockUtc, zone, request.Nights);
    if (actions.ClearMarker == true) initial = initial.SelectMinutes(null);
    var navigated = initial.NavigateLocal(actions.NavigateLocal, out var adjusted);
    foreach (var day in actions.DaySteps ?? []) {
        navigated = navigated.StepLocalDay(day, out var stepAdjusted);
        adjusted |= stepAdjusted;
    }
    var final = navigated.Resize(actions.Resize, keepSelection: true);
    if (actions.ClearMarker != true || actions.StepMinutes != 0) final = final.StepMinutes(actions.StepMinutes);
    if (actions.EditUtcTime is { } text) {
        if (!TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new ArgumentException("Enter a UTC time as HH:mm.");
        final = final.EditUtcTime(time);
    }
    var interval = final.Interval;
    var labels = actions.EditUtcTime is not null && final.SelectedUtc is { } selected
        ? new ClockLabels(PlannerClockText.Local(TimeZoneInfo.ConvertTime(selected, zone)),
            $"{PlannerClockText.UtcPrefix} {PlannerClockText.UtcTime(selected)}")
        : null;
    var actual = new SessionObservation(final.FirstNight, final.Nights, navigated.SelectedUtc?.UtcDateTime,
        adjusted, final.SelectedUtc?.UtcDateTime, final.SelectedMinutes, interval.StartUtc.UtcDateTime,
        interval.EndUtc.UtcDateTime, interval.DurationMinutes, labels);
    var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    var observed = JsonSerializer.SerializeToElement(actual, json);
    var differences = JsonSerializer.SerializeToElement(expected, json).EnumerateObject()
        .Where(p => !JsonElement.DeepEquals(p.Value, observed.GetProperty(p.Name)))
        .Select(p => p.Name).ToArray();
    bool passed = differences.Length == 0;
    return Write(passed ? 0 : 1, new {
        version = 1, scenario = request.ScenarioId, status = passed ? "passed" : "failed",
        request.ClockUtc, request.Site, request.Nights, actions, initialNight = initial.FirstNight,
        expected, actual, differences, elapsedMs, runtime
    });
}

try {
    if (args is not ["run", var path])
        throw new ArgumentException("Usage: Unphased.ReferenceHost run <scenario.json>");

    using var document = JsonDocument.Parse(File.ReadAllText(path));
    var core = typeof(ObservingNight).Assembly;
    using var file = File.OpenRead(core.Location);
    var runtime = new {
        framework = RuntimeInformation.FrameworkDescription,
        platform = RuntimeInformation.RuntimeIdentifier,
        core = core.GetName().Name,
        coreSha256 = Convert.ToHexStringLower(SHA256.HashData(file))
    };
    if (document.RootElement.TryGetProperty("scenario", out var scenario) && scenario.ValueEquals("atlas.tiles")) {
        var result = TileScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("atlas.bodies")) {
        var contract = document.RootElement.TryGetProperty("fixture", out var fixture) ? fixture : AtlasBodies.Contract;
        var bodies = AtlasBodies.Read(contract).Values.Select(body => new {
            body.Id, body.Title, body.Prefix, body.Terrain, body.DisplayProfile,
            display = ViewerDisplaySettings.Resolve(body.DisplayProfile, "globe",
                new Dictionary<string, bool> { ["elevation"] = body.Terrain }, new Dictionary<string, JsonElement>()),
            modes = new[] { "atlas", "globe", "photo" }.Where(mode => body.Supports(mode, false)).ToArray()
        }).ToArray();
        return Write(0, new { scenario, bodies, contract, viewerGroups = AtlasToolGroups.Viewer, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.mercury-grid")) {
        var gridErrors = new List<string>();
        foreach (var row in document.RootElement.GetProperty("cells").EnumerateArray()) {
            var gridCell = MercuryGrid.Cell(row[0].GetDouble(), row[1].GetDouble(), 8, 4);
            if (gridCell != (row[2].GetInt32(), row[3].GetInt32())) gridErrors.Add(row.ToString());
        }
        var frame = new ViewerRenderRequest("trial", "mercury", "fixture", DateTimeOffset.UnixEpoch,
            new Site(0, 0, 0), "globe", new ViewerViewport(512, 512, 1, 1, 0, 0, null, null),
            false, false, false, false);
        var photoFrame = frame with { Mode = "photo" };
        if (!frame.IsValid || (frame with { HorizonUp = true }).IsValid || !photoFrame.IsValid
            || !(photoFrame with { HorizonUp = true }).IsValid || (frame with { Mode = "atlas" }).IsValid)
            gridErrors.Add("Mercury frame modes");
        return Write(gridErrors.Count == 0 ? 0 : 1, new { scenario, gridErrors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.frame")) {
        var result = FrameScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.display-settings")) {
        var result = ViewerDisplayScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.render-policy")) {
        var result = RenderPolicyScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.terrain-shadow")) {
        var result = TerrainShadowScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("orrery.ephemeris")) {
        var result = OrreryScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("archive.catalogue-policy")) {
        var result = CatalogueScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("observing.clock-source")) {
        var result = ClockScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("display.date-time")) {
        var result = DisplayScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.blend-weights")) {
        var result = BlendScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.shadow-stages")) {
        var result = ShadowStageScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    var request = document.RootElement.Deserialize<Scenario>(json)
        ?? throw new JsonException("Expected a scenario object.");
    if (request.ScenarioId is not ("planner.observing-night" or "planner.session" or "planner.chart"))
        throw new ArgumentException("Unsupported scenario.");
    if (request.ClockUtc.Kind != DateTimeKind.Utc)
        throw new ArgumentException("Use UTC timestamps ending in Z.");
    if (request.Nights is < 1 or > 7)
        throw new ArgumentException("Use 1 to 7 nights.");

    var zone = TimeZoneInfo.FindSystemTimeZoneById(request.Site.TimeZone);
    if (request.ScenarioId == "planner.session")
        return RunSession(request, zone, runtime);
    if (request.ScenarioId == "planner.chart") {
        var result = ChartScenario.Run(request, zone, json, runtime);
        return Write(result.Code, result.Report);
    }

    var actions = request.Actions.Deserialize<Selection[]>(json);
    if (actions is not ([] or [{ }]))
        throw new ArgumentException("Use either no action or one selectNight action.");
    var expected = request.Expected.Deserialize<Observation>(json)
        ?? throw new JsonException("Expected an observing-night observation.");
    if (expected.StartUtc.Kind != DateTimeKind.Utc || expected.EndUtc.Kind != DateTimeKind.Utc)
        throw new ArgumentException("Use UTC timestamps ending in Z.");

    // Time only the production calls. A single observation is diagnostic.
    var start = Stopwatch.GetTimestamp();
    var initialNight = ObservingNight.EndingDate(request.ClockUtc, zone);
    var selectedNight = actions.Length == 0 ? initialNight : actions[0].SelectNight;
    var interval = ObservingNight.Interval(selectedNight, zone, request.Nights);
    var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    var actual = new Observation(interval.StartUtc.UtcDateTime, interval.EndUtc.UtcDateTime,
                                 interval.DurationMinutes);
    var differences = new List<string>();
    if (actual.StartUtc != expected.StartUtc) differences.Add("startUtc");
    if (actual.EndUtc != expected.EndUtc) differences.Add("endUtc");
    if (actual.DurationMinutes != expected.DurationMinutes) differences.Add("durationMinutes");
    bool passed = differences.Count == 0;
    return Write(passed ? 0 : 1, new {
        version = 1, scenario = request.ScenarioId, status = passed ? "passed" : "failed",
        request.ClockUtc, request.Site, initialNight, selectedNight, request.Nights,
        expected, actual, differences, elapsedMs, runtime
    });
}
catch (Exception e) when (e is JsonException or ArgumentException or IOException or
                          UnauthorizedAccessException or TimeZoneNotFoundException or InvalidTimeZoneException or InvalidOperationException) {
    return Write(2, new { version = 1, status = "invalid", error = e.Message });
}

sealed record Scenario([property: JsonPropertyName("scenario")] string ScenarioId, DateTime ClockUtc,
                       SiteSettings Site, JsonElement Actions, JsonElement Expected, int Nights = 1);
sealed record SiteSettings(string TimeZone);
sealed record Selection(DateOnly SelectNight);
sealed record Observation(DateTime StartUtc, DateTime EndUtc, double DurationMinutes);
sealed record SessionActions(DateOnly NavigateLocal, int Resize, int StepMinutes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EditUtcTime = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? DaySteps = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ClearMarker = null);
sealed record SessionObservation(DateOnly FirstNight, int Nights, DateTime? NavigatedUtc, bool Adjusted,
                                 DateTime? SelectedUtc, double? SelectedMinutes, DateTime StartUtc,
                                 DateTime EndUtc, double DurationMinutes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClockLabels? ClockLabels = null);
sealed record ClockLabels(string Local, string Utc);
