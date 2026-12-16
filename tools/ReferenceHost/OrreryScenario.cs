// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;
using CosineKitty;
using Zakfo.Unphased.Core;

internal static class OrreryScenario
{
    private sealed record Fixture(string Scenario, string Source, PositionCase[] Vectors,
        InterpolationCase[] Interpolation, ObserverCase[] Observer, SegmentCase[] SampledSegments,
        ShadowCase[] ShadowProbes);
    private sealed record PositionCase(string Id, string Body, DateTimeOffset Instant, OrreryVector Expected,
        double ToleranceAu, string Reference);
    private sealed record InterpolationCase(string Id, string Body, DateTimeOffset Start, DateTimeOffset Instant,
        DateTimeOffset End, OrreryVector Expected, double ToleranceAu, string Reference);
    private sealed record ObserverCase(string Id, string Body, DateTimeOffset Instant, Site Site,
        double AltitudeDegrees, double AzimuthDegrees, string Reference, double? IlluminatedFraction = null,
        double? SubObserverLongitude = null, double? SubObserverLatitude = null);
    private sealed record SegmentCase(string Id, string Center, DateTimeOffset Start, DateTimeOffset Instant,
        DateTimeOffset End, OrreryState First, OrreryState Last, OrreryVector Expected, double ToleranceKm,
        string Reference);
    private sealed record ShadowCase(string Id, DateTimeOffset Instant, DateTimeOffset ControlInstant,
        OrreryVector Sample, OrreryVector Occluder, OrreryVector ControlSample, OrreryVector ControlOccluder,
        double OccluderRadiusKm, string Reference, string VectorReference);

    private sealed record Check(string Id, string Status, object Actual);

    internal static (int Code, object Report) Run(JsonElement input, JsonSerializerOptions json, object runtime)
    {
        var fixture = input.Deserialize<Fixture>(json) ?? throw new JsonException("Expected Orrery cases.");
        if (fixture.Vectors.Length == 0 || fixture.Interpolation.Length == 0 || fixture.Observer.Length == 0 ||
            fixture.SampledSegments.Length == 0 || fixture.ShadowProbes.Length == 0)
            throw new ArgumentException("Supply position, interpolation, observer, sampled-segment and shadow cases.");
        var cases = fixture.Vectors.Select(Position)
            .Concat(fixture.Interpolation.Select(Interpolate))
            .Concat(fixture.Observer.Select(Observer))
            .Concat(fixture.SampledSegments.Select(Segment))
            .Concat(fixture.ShadowProbes.Select(Shadow))
            .Concat(ClockCases()).Append(LunarEclipse()).ToArray();
        if (cases.Select(item => item.Id).Distinct().Count() != cases.Length)
            throw new ArgumentException("Expected uniquely named Orrery cases.");
        bool passed = cases.All(item => item.Status == "passed");
        return (passed ? 0 : 1, new {
            version = 1, scenario = fixture.Scenario, status = passed ? "passed" : "failed",
            fixture.Source, cases, runtime
        });
    }

    private static Check Position(PositionCase item)
    {
        var actual = State(item.Body, item.Instant).Position;
        var error = Distance(actual, item.Expected);
        // Preserve the inner-system distance floor. At outer-planet ranges use
        // a relative scene-position bound, roughly 21 arcseconds of displacement.
        var tolerance = Math.Max(item.ToleranceAu, Distance(item.Expected, default) * 0.0001);
        return Result(item.Id, error <= tolerance,
            new { position = actual, item.Expected, errorAu = error, toleranceAu = tolerance, item.Reference });
    }

    private static Check Interpolate(InterpolationCase item)
    {
        double days = (item.End - item.Start).TotalDays;
        var first = State(item.Body, item.Start);
        var last = State(item.Body, item.End);
        var direct = State(item.Body, item.Instant).Position;
        var actual = OrreryEphemeris.Interpolate(first, last, days, (item.Instant - item.Start).TotalDays / days);
        var error = Distance(actual, item.Expected);
        var interpolationError = Distance(actual, direct);
        return Result(item.Id, error <= item.ToleranceAu && interpolationError <= 0.000002,
            new { position = actual, direct, item.Expected, errorAu = error, interpolationErrorAu = interpolationError,
                item.ToleranceAu, item.Reference });
    }

    private static Check Observer(ObserverCase item)
    {
        var actual = OrreryEphemeris.Observe(BodyId(item.Body), item.Instant, item.Site) ??
            throw new ArgumentException("Observer case is outside available ephemerides.");
        var actualDirection = HorizonVector(actual.AltitudeDegrees, actual.AzimuthDegrees);
        var expectedDirection = HorizonVector(item.AltitudeDegrees, item.AzimuthDegrees);
        var directionError = 2 * Math.Asin(Math.Min(1, Distance(actualDirection, expectedDirection) / 2)) * (180 / Math.PI);
        const double directionToleranceDegrees = 0.02;
        bool passed = directionError <= directionToleranceDegrees &&
            actual.AboveGeometricHorizon == (item.AltitudeDegrees >= 0);
        if (item.IlluminatedFraction is not double illumination)
            return Result(item.Id, passed, new { horizontal = actual, directionError, directionToleranceDegrees, item.Reference });

        if (item.Body != nameof(Body.Moon) || item.SubObserverLongitude is not double longitude ||
            item.SubObserverLatitude is not double latitude)
            throw new ArgumentException("Supply complete body-fixed Moon expectations.");
        var moon = LunarAtlasGeometry.Calculate(item.Instant, item.Site);
        var actualLon = Math.Atan2(moon.Observer.Y, moon.Observer.X) * (180 / Math.PI);
        var actualLat = Math.Asin(Math.Clamp(moon.Observer.Z, -1, 1)) * (180 / Math.PI);
        var longitudeError = Math.Abs(Math.IEEERemainder(actualLon - longitude, 360));
        var latitudeError = Math.Abs(actualLat - latitude);
        var illuminationError = Math.Abs(moon.IlluminatedFraction - illumination);
        return Result(item.Id, passed && longitudeError <= 0.15 && latitudeError <= 0.15 && illuminationError <= 0.002,
            new { horizontal = actual, directionError, directionToleranceDegrees, item.Reference,
                lunar = new { longitude = actualLon, latitude = actualLat, moon.IlluminatedFraction,
                    longitudeError, latitudeError, illuminationError } });
    }

    private static Check Segment(SegmentCase item)
    {
        double days = (item.End - item.Start).TotalDays;
        var actual = OrreryEphemeris.Interpolate(item.First, item.Last, days, (item.Instant - item.Start).TotalDays / days);
        double error = Distance(actual, item.Expected) * OrreryLighting.AuKm;
        return Result(item.Id, error <= item.ToleranceKm,
            new { position = actual, item.Expected, errorKm = error, item.ToleranceKm, item.Center, item.Reference });
    }

    private static Check Shadow(ShadowCase item)
    {
        double during = OrreryLighting.SolarVisibility(item.Sample, item.Occluder, item.OccluderRadiusKm);
        double outside = OrreryLighting.SolarVisibility(item.ControlSample, item.ControlOccluder, item.OccluderRadiusKm);
        return Result(item.Id, during <= 0.01 && outside >= 0.99,
            new { during, outside, instant = item.Instant.ToUniversalTime(),
                controlInstant = item.ControlInstant.ToUniversalTime(), item.Reference, item.VectorReference });
    }

    private static IEnumerable<Check> ClockCases()
    {
        var utc = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);
        var start = new OrreryPlayback(utc, TimeSpan.Zero).SetRate(10, TimeSpan.Zero);
        var first = start.At(TimeSpan.FromSeconds(0.5));
        var changed = start.SetRate(100, TimeSpan.FromSeconds(0.5));
        var second = changed.At(TimeSpan.FromSeconds(0.75));
        yield return Result("playback-rate-continuous",
            first.Instant == utc.AddDays(5) && changed.Instant == first.Instant && second.Instant == utc.AddDays(30),
            new { first, changed, second });

        var fine = start;
        for (int step = 1; step <= 16; step++) fine = fine.At(TimeSpan.FromTicks(step * 625000));
        var coarse = start.At(TimeSpan.FromSeconds(1));
        yield return Result("playback-cadence-independent", fine.Instant == coarse.Instant && fine.Instant == utc.AddDays(10),
            new { fine.Instant, coarseInstant = coarse.Instant });

        var sought = second.Seek(utc.AddDays(-2), TimeSpan.FromSeconds(1));
        var paused = sought.At(TimeSpan.FromSeconds(2));
        var limit = new OrreryPlayback(OrreryEphemeris.End.AddDays(-1), TimeSpan.Zero).SetRate(100, TimeSpan.Zero)
            .At(TimeSpan.FromSeconds(1));
        yield return Result("seek-pauses-and-end-stops", paused.Instant == utc.AddDays(-2) && paused.DaysPerSecond == 0 &&
            limit.Instant == OrreryEphemeris.End && limit.DaysPerSecond == 0, new { sought, paused, limit });

        var before = OrreryEphemeris.GetState(Body.Moon, OrreryEphemeris.Start.AddSeconds(-1));
        var after = OrreryEphemeris.GetState(Body.Moon, OrreryEphemeris.End.AddSeconds(1));
        yield return Result("outside-covered-interval", before is null && after is null, new { before, after });
    }

    private static Check LunarEclipse()
    {
        // NASA catalog: greatest eclipse 06:58:41.7 UT; the allowance covers
        // the catalog's Delta T and the distinction between UT1 and UTC.
        var reference = "https://eclipse.gsfc.nasa.gov/LEplot/LEplot2001/LE2025Mar14T.pdf";
        var peak = new DateTimeOffset(2025, 3, 14, 6, 58, 42, TimeSpan.Zero);
        var prediction = Astronomy.SearchLunarEclipse(new AstroTime(peak.AddDays(-1).UtcDateTime));
        var actualPeak = prediction.peak.ToUtcDateTime();
        double errorSeconds = Math.Abs((actualPeak - peak.UtcDateTime).TotalSeconds);
        double Visibility(DateTimeOffset utc) => OrreryLighting.SolarVisibility(State("Moon", utc).Position,
            State("Earth", utc).Position, 6378.137);
        double atPeak = Visibility(peak);
        double before = Visibility(peak.AddHours(-8));
        return Result("lunar-eclipse-2025-march", prediction.kind == EclipseKind.Total && errorSeconds <= 60 &&
            atPeak <= 0.01 && before >= 0.99, new { peak = peak.ToUniversalTime(),
                actualPeak, errorSeconds, atPeak, before, reference });
    }

    private static Body BodyId(string name) =>
        Enum.TryParse<Body>(name, out var body) && name == body.ToString() ? body :
            throw new ArgumentException("Unknown Orrery body: " + name);

    private static OrreryState State(string name, DateTimeOffset instant) =>
        OrreryEphemeris.GetState(BodyId(name), instant) ?? throw new ArgumentException("Position is outside available ephemerides.");

    private static Check Result(string id, bool passed, object actual) =>
        new(id, passed ? "passed" : "failed", actual);

    private static double Distance(OrreryVector a, OrreryVector b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));

    private static OrreryVector HorizonVector(double altitude, double azimuth)
    {
        var alt = altitude * Math.PI / 180;
        var az = azimuth * Math.PI / 180;
        return new(Math.Cos(alt) * Math.Cos(az), Math.Cos(alt) * Math.Sin(az), Math.Sin(alt));
    }
}
