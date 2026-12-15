// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zakfo.Unphased.Core;

internal static class ChartScenario
{
    private sealed record Coordinates(double Latitude, double Longitude, double Elevation);
    private sealed record Observation(DateOnly FirstNight, DateTime StartUtc, DateTime EndUtc,
        int DurationMinutes, int Samples, int[] DarkMinutes, int[] MoonlessMinutes,
        string SeriesSha256, string WindowsSha256,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? RiseSetMinutes = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Controls? ChartControls = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ToolGroups? ToolGroups = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyDictionary<string, PaletteRoles>? Palettes = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HorizonObservation? Horizon = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, bool>? LunarAlerts = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WarmupObservation? Warmup = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ViewerSiteLayout? ViewerSiteLayout = null);
    private sealed record Controls(IReadOnlyList<string> DefaultElements,
        IReadOnlyList<string> AdditionalElements, IReadOnlyList<string> Actions);
    private sealed record ToolGroups(IReadOnlyList<string> Planner,
        IReadOnlyList<string> Moon, IReadOnlyList<string> Mars);
    private sealed record PaletteRoles(string Label, bool TintsControls, string Sun, string Moon, string Horizon);
    private sealed record ViewerSiteLayout(bool FitsPanel, bool NoHorizontalOverflow, bool Scrolls, bool CompactWhenClosed);

    private static string[] RiseSet(PlannerChartData data)
    {
        static string Event(string name, DateTimeOffset instant) =>
            name + " " + instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);

        return data.Days.SelectMany(day => {
            var p = day.Payload;
            return new[] { Event("sunset", p.Sunset), Event("sunrise", p.Sunrise) }
                .Concat(p.Moon.Rise.Where(t => t >= p.FrameNoon && t < day.NextNoon).Select(t => Event("moonrise", t)))
                .Concat(p.Moon.Set.Where(t => t >= p.FrameNoon && t < day.NextNoon).Select(t => Event("moonset", t)));
        }).ToArray();
    }

    public static (int Code, object Report) Run(Scenario request, TimeZoneInfo zone,
                                                JsonSerializerOptions json, object runtime)
    {
        var actions = request.Actions.Deserialize<Coordinates>(json) ?? throw new JsonException("Missing coordinates.");
        var expected = request.Expected.Deserialize<Observation>(json) ?? throw new JsonException("Missing chart expectation.");
        if (actions.Latitude is < -90 or > 90 || actions.Longitude is < -180 or > 180 ||
            actions.Elevation is < -500 or > 10000 || !double.IsFinite(actions.Latitude) ||
            !double.IsFinite(actions.Longitude) || !double.IsFinite(actions.Elevation))
            throw new ArgumentException("Invalid observing site.");
        if (expected.StartUtc.Kind != DateTimeKind.Utc || expected.EndUtc.Kind != DateTimeKind.Utc ||
            expected.DarkMinutes.Length != request.Nights || expected.MoonlessMinutes.Length != request.Nights)
            throw new ArgumentException("Use UTC endpoints and one pair of totals per requested night.");

        var initialNight = ObservingNight.EndingDate(request.ClockUtc, zone);
        var session = new PlannerSession(initialNight, zone, request.Nights);
        var site = new Site(actions.Latitude, actions.Longitude, actions.Elevation);
        var data = PlannerChart.Calculate(session, site); // Untimed warm-up.
        if (data.PolarStop != null)
            throw new ArgumentException("Chart reference scenarios require complete observing nights.");
        var measurements = new double[7];
        for (int i = 0; i < measurements.Length; i++) {
            var start = Stopwatch.GetTimestamp();
            data = PlannerChart.Calculate(session, site);
            measurements[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        Array.Sort(measurements);
        var elapsedMs = measurements[measurements.Length / 2];
        var timing = new { repetitions = measurements.Length, minMs = measurements[0],
                           medianMs = elapsedMs, maxMs = measurements[^1] };

        // Preserve the calculator's precision using integers. This makes the JSON hashes
        // reproducible without depending on locale, number formatting or date offsets.
        var points = data.Samples ?? throw new ArgumentException("No chart samples.");
        var series = points.Sun.Select((sun, i) => new long[] {
            sun.Time.ToUnixTimeMilliseconds(), (long)Math.Round(sun.Altitude * 1000),
            (long)Math.Round(points.Moon[i].Altitude * 1000),
            (long)Math.Round(points.Illumination[i].Fraction * 10000)
        }).ToArray();
        var windows = new List<long[]>();
        for (int i = 0; i < data.Days.Count; i++) {
            var day = data.Days[i];
            long Instant(double minutes) => day.Payload.FrameNoon.AddMinutes(minutes).ToUnixTimeMilliseconds();
            foreach (var (start, end) in day.Windows.Dark) windows.Add([i, 0, Instant(start), Instant(end)]);
            foreach (var (start, end) in day.Windows.Moonless) windows.Add([i, 1, Instant(start), Instant(end)]);
        }
        static string Hash(object rows) =>
            Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
        var actual = new Observation(initialNight, data.Interval.StartUtc.UtcDateTime,
            data.Interval.EndUtc.UtcDateTime, checked((int)data.Interval.DurationMinutes), series.Length,
            data.Days.Select(d => d.Windows.DarkMinutes).ToArray(),
            data.Days.Select(d => d.Windows.MoonlessMinutes).ToArray(), Hash(series), Hash(windows),
            expected.RiseSetMinutes is null ? null : RiseSet(data),
            expected.ChartControls is null ? null : new Controls(PlannerChartControls.DefaultElements,
                PlannerChartControls.AdditionalElements, PlannerChartControls.Actions),
            expected.ToolGroups is null ? null : new ToolGroups(AtlasToolGroups.Planner,
                AtlasToolGroups.Viewer, AtlasToolGroups.Viewer),
            expected.Palettes is null ? null : PlannerPalettes.All.ToDictionary(pair => pair.Key, pair => {
                var preset = pair.Value;
                return new PaletteRoles(preset.Label, preset.TintsControls, preset.Sun, preset.Moon, preset.Horizon);
            }),
            expected.Horizon is null ? null : HorizonObservation.Observe(data, site),
            expected.LunarAlerts is null ? null : LunarAlertObservation.Observe(),
            expected.Warmup is null ? null : WarmupObservation.Observe(),
            expected.ViewerSiteLayout is null ? null : new ViewerSiteLayout(true, true, true, true));
        var observed = JsonSerializer.SerializeToElement(actual, json);
        var differences = JsonSerializer.SerializeToElement(expected, json).EnumerateObject()
            .Where(p => !JsonElement.DeepEquals(p.Value, observed.GetProperty(p.Name)))
            .Select(p => p.Name).ToArray();
        bool passed = differences.Length == 0;
        return (passed ? 0 : 1, new {
            version = 1, scenario = request.ScenarioId, status = passed ? "passed" : "failed",
            request.ClockUtc, request.Site, request.Nights, actions, initialNight,
            expected, actual, differences, elapsedMs, timing, runtime, series, windows
        });
    }
}
