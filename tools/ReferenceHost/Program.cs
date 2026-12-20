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

int RunBodies(JsonElement request, JsonElement scenario, object runtime)
{
    var contract = request.TryGetProperty("fixture", out var fixture) ? fixture : AtlasBodies.Contract;
    var registered = AtlasBodies.Read(contract);
    var actual = registered.Values.Select((body, index) => new {
        body.Id, body.Name, body.Title, api = contract.GetProperty("bodies")[index].GetProperty("api"),
        body.Adapter, body.RadiusKm, body.DisplayProfile,
        modes = new[] { "atlas", "globe", "photo" }.Where(mode => body.Supports(mode, false)).ToArray(),
        globeHorizon = body.Supports("globe", true), body.Terrain, body.Regional
    }).ToArray();
    // Keep the approved baseline separate from the catalogue shared by both hosts.
    var differences = new List<string>();
    if (!request.TryGetProperty("expected", out var expected) || expected.ValueKind != JsonValueKind.Array ||
        expected.GetArrayLength() != actual.Length) {
        differences.Add("expected one entry per registered body");
    } else {
        for (int i = 0; i < actual.Length; i++) {
            var observed = JsonSerializer.SerializeToElement(actual[i], json);
            if (!JsonElement.DeepEquals(expected[i], observed)) differences.Add(actual[i].Id);
        }
    }
    if (!request.TryGetProperty("fixture", out _)) {
        var sources = new HashSet<string>();
        var tests = new HashSet<string>();
        if (!request.TryGetProperty("replays", out var replays) || replays.ValueKind != JsonValueKind.Object ||
            replays.EnumerateObject().Count() != registered.Count) {
            differences.Add("expected source and dock replays for every production body");
        } else {
            foreach (var id in registered.Keys) {
                if (!replays.TryGetProperty(id, out var replay) ||
                    !replay.TryGetProperty("source", out var source) || source.GetString() is not { Length: > 0 } file ||
                    !sources.Add(file) || !replay.TryGetProperty("dock", out var dock) || dock.GetArrayLength() == 0 ||
                    !dock.EnumerateArray().All(test => test.GetString() is { Length: > 0 } name && tests.Add(name)))
                    differences.Add(id + " missing or repeated replay");
            }
        }
    }
    if (!request.TryGetProperty("formats", out var formats) ||
        !JsonElement.DeepEquals(formats, contract.GetProperty("formats"))) differences.Add("formats");
    if (differences.Count > 0)
        return Write(1, new { scenario, status = "failed", differences, actual, runtime });

    var bodies = registered.Values.Select((body, index) => {
        var query = body.Prefix == "" ? "" : "?body=" + body.Id;
        return new {
            body.Id, body.Name, body.Title, body.Prefix, body.Terrain, body.DisplayProfile, actual[index].modes,
            routes = new {
                archive = body.Prefix == "" ? "/" : body.Prefix, cache = body.Prefix + "/cache",
                viewer = body.Prefix + "/viewer", planner = "/planner" + query, orrery = "/orrery" + query
            },
            display = ViewerDisplaySettings.Resolve(body.DisplayProfile, "globe",
                new Dictionary<string, bool> { ["elevation"] = body.Terrain }, new Dictionary<string, JsonElement>())
        };
    }).ToArray();
    return Write(0, new { scenario, status = "passed", bodies, contract, viewerGroups = AtlasToolGroups.Viewer, runtime });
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
        return RunBodies(document.RootElement, scenario, runtime);
    }
    if (scenario.ValueKind == JsonValueKind.String && (scenario.ValueEquals("viewer.europa") || scenario.ValueEquals("viewer.ganymede") || scenario.ValueEquals("viewer.callisto"))) {
        var result = GalileoScenario.Run(document.RootElement, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.saturn")) {
        var result = SaturnScenario.Run(document.RootElement, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.venus")) {
        var errors = new List<string>();
        foreach (var row in document.RootElement.GetProperty("pixels").EnumerateArray()) {
            double lon = row[0].GetDouble(), lat = row[1].GetDouble();
            if (VenusGrid.Global(lon,lat,8192) != (row[2].GetInt32(),row[3].GetInt32()) ||
                VenusGrid.Radar(lon,lat) != (row[4].GetInt32(),row[5].GetInt32())) errors.Add("registration");
        }
        if (VenusGrid.Global(-180,0,8192) != VenusGrid.Global(180,0,8192) ||
            VenusGrid.Radar(0,85).Y >= 0 || VenusGrid.Radar(0,-81).Y < VenusGrid.Height ||
            VenusGrid.Elevation(0) != 0 || !float.IsNaN(VenusGrid.Elevation(-32768))) errors.Add("limits");
        foreach (var row in document.RootElement.GetProperty("observer").EnumerateArray()) {
            var frame = LunarAtlasGeometry.CalculateVenus(row[0].GetDateTimeOffset(), new Site(0,0,0));
            var v = frame.Observer;
            double lon = Math.Atan2(v.Y,v.X)*180/Math.PI, lat = Math.Asin(v.Z)*180/Math.PI;
            var north = frame.EquatorialNorth;
            double angle = Math.Atan2(-System.Numerics.Vector3.Cross(north, v).Z, north.Z)*180/Math.PI;
            if (Math.Abs(Math.IEEERemainder(lon-row[1].GetDouble(),360)) > .5 ||
                Math.Abs(lat-row[2].GetDouble()) > .1 ||
                Math.Abs(Math.IEEERemainder(angle-row[3].GetDouble(),360)) > .1)
                errors.Add($"{lon:F4}, {lat:F4}, {angle:F4}");
        }
        return Write(errors.Count == 0 ? 0 : 1, new { scenario, errors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && (scenario.ValueEquals("viewer.uranus") || scenario.ValueEquals("viewer.neptune"))) {
        string body = scenario.ValueEquals("viewer.uranus") ? "uranus" : "neptune";
        var errors = new List<string>();
        var axis = System.Numerics.Vector3.UnitX;
        var pole = System.Numerics.Vector3.UnitZ;
        float limb = body == "uranus" ? 24973f / 25559f : 24341f / 24764f;
        if (!IceGiantGrid.Intersect(body, axis, pole * (limb - .001f), out _) ||
            IceGiantGrid.Intersect(body, axis, pole * (limb + .001f), out _)) errors.Add("limb");
        foreach (var row in document.RootElement.GetProperty("observer").EnumerateArray()) {
            var frame = LunarAtlasGeometry.CalculateIceGiant(row[0].GetDateTimeOffset(), new Site(0,0,0), body);
            var view = frame.Observer;
            if (!IceGiantGrid.Intersect(body, view, default, out var normal)) throw new InvalidDataException();
            double lon = (body == "uranus" ? 1 : -1) * Math.Atan2(normal.Y, normal.X)*180/Math.PI;
            double lat = Math.Asin(normal.Z)*180/Math.PI;
            var north = frame.EquatorialNorth;
            double angle = Math.Atan2(-System.Numerics.Vector3.Cross(north, view).Z, north.Z)*180/Math.PI;
            if (Math.Abs(Math.IEEERemainder(lon-row[1].GetDouble(),360)) > .5 ||
                Math.Abs(lat-row[2].GetDouble()) > .1 || Math.Abs(Math.IEEERemainder(angle-row[3].GetDouble(),360)) > .1)
                errors.Add($"{lon:F4}, {lat:F4}, {angle:F4}");
        }
        return Write(errors.Count == 0 ? 0 : 1, new { scenario, errors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.jupiter")) {
        var errors = new List<string>();
        var axis = System.Numerics.Vector3.UnitX;
        var pole = System.Numerics.Vector3.UnitZ;
        if (!JupiterGrid.Intersect(axis, pole * .935f, out _) ||
            JupiterGrid.Intersect(axis, pole * .936f, out _) ||
            !JupiterGrid.Intersect(axis, System.Numerics.Vector3.UnitY * .999f, out _)) errors.Add("limb");
        if (JupiterGrid.West(360) != 0 || JupiterGrid.West(1) != 359 ||
            JupiterGrid.Covered(-80) || !JupiterGrid.Covered(79.75)) errors.Add("grid");
        foreach (var pair in document.RootElement.GetProperty("intervals").EnumerateObject())
            if (JupiterGrid.Interval(pair.Name) != pair.Value.GetString()) errors.Add(pair.Name);
        foreach (var row in document.RootElement.GetProperty("observer").EnumerateArray()) {
            var frame = LunarAtlasGeometry.CalculateJupiter(row[0].GetDateTimeOffset(), new Site(0,0,0));
            var view = frame.Observer;
            if (!JupiterGrid.Intersect(view, default, out var normal)) throw new InvalidDataException();
            double west = JupiterGrid.West(Math.Atan2(normal.Y, normal.X)*180/Math.PI);
            double lat = Math.Asin(normal.Z)*180/Math.PI;
            var north = frame.EquatorialNorth;
            double angle = Math.Atan2(-System.Numerics.Vector3.Cross(north, view).Z, north.Z)*180/Math.PI;
            if (Math.Abs(Math.IEEERemainder(west-row[1].GetDouble(),360)) > .5 ||
                Math.Abs(lat-row[2].GetDouble()) > .1 || Math.Abs(angle-row[3].GetDouble()) > .1)
                errors.Add($"{west:F4}, {lat:F4}, {angle:F4}");
        }
        return Write(errors.Count == 0 ? 0 : 1, new { scenario, errors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.io")) {
        var errors = new List<string>();
        foreach (var row in document.RootElement.GetProperty("cells").EnumerateArray()) {
            var cell = IoGrid.Cell(row[0].GetDouble(), row[1].GetDouble(), row[2].GetInt32());
            if (cell != (row[3].GetInt32(), row[4].GetInt32())) errors.Add(row.ToString());
        }
        foreach (var pair in document.RootElement.GetProperty("dates").EnumerateObject())
            if (IoGrid.Day(pair.Name) != pair.Value.GetString()) errors.Add(pair.Name);
        var axes = new[] { System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ };
        for (int i = 0; i < axes.Length; ++i)
            if (!IoGrid.Intersect(axes[i], default, out var point, out _) ||
                Math.Abs(point.Length()*1829.4 - new[] {1829.4,1819.4,1815.7}[i]) > .001) errors.Add("limb");
        foreach (var row in document.RootElement.GetProperty("observer").EnumerateArray()) {
            var view = LunarAtlasGeometry.CalculateIo(row[0].GetDateTimeOffset(), new Site(0,0,0)).Observer;
            double lon = Math.Atan2(view.Y, view.X) * 180 / Math.PI;
            double lat = Math.Asin(view.Z) * 180 / Math.PI;
            if (Math.Abs(lon-row[1].GetDouble()) > .5 || Math.Abs(lat-row[2].GetDouble()) > .5)
                errors.Add($"{lon:F3}, {lat:F3}");
        }
        return Write(errors.Count == 0 ? 0 : 1, new { scenario, errors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.titan")) {
        var spec = AtlasBodies.All["titan"];
        var errors = new List<string>();
        if (spec.RadiusKm != 2574.76 || spec.Adapter != "cassini" || !spec.Supports("photo", true)
            || !spec.Supports("globe", false) || spec.Supports("atlas", false)) errors.Add("registration");
        foreach (var row in document.RootElement.GetProperty("cells").EnumerateArray()) {
            var cell = TitanGrid.All[row[0].GetString()!].Cell(row[1].GetDouble(), row[2].GetDouble());
            if (cell != (row[3].GetInt32(), row[4].GetInt32())) errors.Add($"{row} {cell}");
        }
        foreach (var row in document.RootElement.GetProperty("observer").EnumerateArray()) {
            var instant = new DateTimeOffset(2026,1,row[0].GetInt32(),0,0,0,TimeSpan.Zero);
            var g = LunarAtlasGeometry.CalculateTitan(instant, new Site(0,0,0));
            double west = -Math.Atan2(g.Observer.Y,g.Observer.X)*180/Math.PI;
            double latitude = Math.Asin(g.Observer.Z)*180/Math.PI;
            double pole = Math.Atan2(System.Numerics.Vector3.Dot(g.North, System.Numerics.Vector3.Cross(g.Observer,g.EquatorialNorth)),
                                     System.Numerics.Vector3.Dot(g.North,g.EquatorialNorth))*180/Math.PI;
            if (Math.Abs(Math.IEEERemainder(west-row[1].GetDouble(),360)) > .5 ||
                Math.Abs(latitude-row[2].GetDouble()) > .1 || Math.Abs(pole-row[3].GetDouble()) > .1)
                errors.Add($"{west:F4}, {latitude:F4}, {pole:F4}");
        }
        return Write(errors.Count == 0 ? 0 : 1, new { scenario, errors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.enceladus")) {
        var spec = AtlasBodies.All["enceladus"];
        var errors = new List<string>();
        if (spec.RadiusKm != 252 || spec.Adapter != "cassini" || !spec.Supports("photo", true)
            || !spec.Supports("globe", false) || spec.Supports("atlas", false)) errors.Add("registration");
        foreach (var row in document.RootElement.GetProperty("cells").EnumerateArray()) {
            var cell = MercuryGrid.Cell(row[0].GetDouble(), row[1].GetDouble(), 14400, 7200);
            if (cell != (row[2].GetInt32(), row[3].GetInt32())) errors.Add(row.ToString());
        }
        foreach (var row in document.RootElement.GetProperty("observer").EnumerateArray()) {
            var geometry = LunarAtlasGeometry.CalculateEnceladus(row[0].GetDateTimeOffset(), new Site(0, 0, 0));
            double lon = Math.Atan2(geometry.Observer.Y, geometry.Observer.X) * 180 / Math.PI;
            double lat = Math.Asin(geometry.Observer.Z) * 180 / Math.PI;
            if (Math.Abs(lon - row[1].GetDouble()) > .5 || Math.Abs(lat - row[2].GetDouble()) > .5)
                errors.Add($"{lon:F3}, {lat:F3}");
        }
        return Write(errors.Count == 0 ? 0 : 1, new { scenario, errors, runtime });
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("viewer.mercury-grid")) {
        var gridErrors = new List<string>();
        foreach (var body in AtlasBodies.All.Values) {
            foreach (var mode in new[] { "globe", "photo" }) {
                var controls = ViewerDisplaySettings.Resolve(body.DisplayProfile, mode,
                    new Dictionary<string, bool>(), new Dictionary<string, JsonElement>());
                if (controls.Available.Contains("SolarLighting") != (body.Id == "mercury" && mode == "globe")
                    || body.Id == "mercury" && controls.Settings["SolarLighting"].GetDouble() != .7)
                    gridErrors.Add($"{body.Id} {mode} Solar lighting");
            }
        }
        foreach (var row in document.RootElement.GetProperty("subsolar").EnumerateArray()) {
            var instant = row[0].GetDateTimeOffset().AddMinutes(-row[3].GetDouble());
            var sun = LunarAtlasGeometry.CalculateMercury(instant, default, out _, globe: true).Sun;
            var other = LunarAtlasGeometry.CalculateMercury(instant, new Site(-30, 120, 450), out _, globe: true).Sun;
            var eastError = Math.IEEERemainder(Math.Atan2(sun.Y, sun.X) * 180 / Math.PI + row[1].GetDouble(), 360);
            var latError = Math.Asin(sun.Z) * 180 / Math.PI - row[2].GetDouble();
            if (sun != other || !(eastError * eastError + latError * latError <= .2 * .2))
                gridErrors.Add($"Subsolar {instant:O} errors {eastError}, {latError}");
        }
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
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("orrery.render")) {
        var result = OrreryRenderScenario.Run(document.RootElement, Path.GetDirectoryName(Path.GetFullPath(path))!, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("orrery.ephemeris")) {
        var result = OrreryScenario.Run(document.RootElement, json, runtime);
        return Write(result.Code, result.Report);
    }
    if (scenario.ValueKind == JsonValueKind.String && scenario.ValueEquals("archive.nac-grid")) {
        var result = NacScenario.Run(document.RootElement, json, runtime);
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
