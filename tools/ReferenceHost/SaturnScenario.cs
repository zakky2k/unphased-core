// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class SaturnScenario {
    private const double Degrees = 180 / Math.PI;

    internal static (int Code, object Report) Run(JsonElement request, object runtime) {
        var errors = new List<string>();
        var geometry = new List<object>();
        var crossings = new List<object>();
        void Check(bool ok, string id) { if (!ok) errors.Add(id); }
        static double Delta(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360));
        // Independent conversion from the published planetographic latitudes.
        static double Elevation(double lat) =>
            Math.Atan(Math.Pow(54364.0 / 60268, 2) * Math.Tan(lat / Degrees)) * Degrees;

        foreach (var row in request.GetProperty("observer").EnumerateArray()) {
            var utc = row[0].GetDateTimeOffset();
            var g = LunarAtlasGeometry.CalculateSaturn(utc, null, out var solarRadius);
            var view = g.Observer;
            double west = SaturnGrid.West(view), sunWest = SaturnGrid.West(g.Sun);
            double b = SaturnGrid.Opening(view), b0 = SaturnGrid.Opening(g.Sun);
            double pole = Math.Atan2(-Vector3.Cross(g.EquatorialNorth, view).Z, g.EquatorialNorth.Z) * Degrees;
            double phase = Math.Atan2(Vector3.Cross(view, g.Sun).Length(), Vector3.Dot(view, g.Sun)) * Degrees;
            double expected = Elevation(row[2].GetDouble()), expectedSun = Elevation(row[4].GetDouble());
            Check(Delta(west, row[1].GetDouble()) < .5 && Delta(sunWest, row[3].GetDouble()) < .5, $"longitude {utc:u}");
            Check(Math.Abs(b - expected) < .05 && Math.Sign(b) == Math.Sign(expected), $"Earth {utc:u}");
            Check(Math.Abs(b0 - expectedSun) < .05 && Math.Sign(b0) == Math.Sign(expectedSun), $"Sun {utc:u}");
            Check(Delta(pole, row[5].GetDouble()) < .1 && Math.Abs(phase - row[6].GetDouble()) < .05,
                $"pole or phase {utc:u}");
            Check(solarRadius is > .0004 and < .0006, "solar radius");
            geometry.Add(new { utc, west, sunWest, b, b0, pole, phase });
        }
        Check(geometry.Count > 0, "missing reference geometries");
        foreach (var row in request.GetProperty("crossings").EnumerateArray()) {
            bool earth = row[0].GetString() == "Earth";
            var start = row[1].GetDateTimeOffset();
            var end = row[2].GetDateTimeOffset();
            var middle = start + (end - start)/2;
            double Angle(DateTimeOffset utc) {
                var g = LunarAtlasGeometry.CalculateSaturn(utc, null, out _);
                return SaturnGrid.Opening(earth ? g.Observer : g.Sun);
            }
            var lo = middle.AddDays(-1);
            var hi = middle.AddDays(1);
            Check(Angle(lo) > 0 && Angle(hi) < 0, "crossing direction");
            for (int i = 0; i < 21; i++) {
                var mid = lo + (hi - lo)/2;
                if (Angle(mid) > 0) lo = mid; else hi = mid;
            }
            crossings.Add(new { target = row[0], predicted = hi, offsetMinutes = (hi-middle).TotalMinutes,
                residualDegrees = Angle(middle) });
            Check(Math.Abs(Angle(middle)) < .05, "crossing residual");
        }
        Check(crossings.Count == 2, "missing crossings");
        foreach (var row in request.GetProperty("regions").EnumerateArray())
            Check(SaturnGrid.Region(row[0].GetSingle()) == row[1].GetString(), $"region {row[0]}");

        var x = Vector3.UnitX;
        var z = Vector3.UnitZ;
        Check(SaturnGrid.Intersect(x, z * .901f, out _, out _) &&
             !SaturnGrid.Intersect(x, z * .903f, out _, out _) &&
              SaturnGrid.Intersect(x, Vector3.UnitY * .999f, out _, out _), "oblate limb");
        var ray = Vector3.Normalize(new Vector3(1, 0, .5f));
        Check(Math.Abs(SaturnGrid.PlaneRadius(-z, ray) - 120536) < .05 &&
              float.IsInfinity(SaturnGrid.PlaneRadius(z, ray)) &&
              float.IsInfinity(SaturnGrid.PlaneRadius(z, x)), "ring plane and front ordering");
        Check(SaturnGrid.Sunlight(2*x, x, .0005f) == 1 && SaturnGrid.Sunlight(-2*x, x, .0005f) == 0 &&
              Math.Abs(SaturnGrid.Sunlight(-2*x + Vector3.UnitY, x, .0005f) - .5) < .001, "umbra and penumbra");
        var site = LunarAtlasGeometry.CalculateSaturn(DateTimeOffset.UnixEpoch, new Site(50,14,240), out _);
        Check(Math.Abs(Vector3.Dot(site.Observer, site.Horizon)) < .00001 &&
              Math.Abs(site.Horizon.Length() - 1) < .00001, "site horizon");
        double Light(double depth, double view, double phase = 4) => SaturnLight.Scatter(depth, view, .15, phase);
        Check(Light(1.7, .2) > Light(.1, .2) && Light(1.7, -.2) < Light(.1, -.2), "B/C reversal");
        Check(Light(.7, .2, 0) > Light(.7, .2, 4), "opposition");
        Check(Math.Abs(Light(.1, -.15) - Light(.1, -.15001)) < .0001 && Light(.1, 0) == 0, "grazing");
        var strip = new SaturnStrip(100, 8, i => i is 102 or 103 ? Vector4.Zero : Vector4.One);
        Check(strip.Average(103.5, 8).W == .75 && strip.Average(102.5, 1).W == 0 &&
              strip.Average(99.5, .2).W == .5, "integrated partial coverage");

        // Optional data from the prototype preparation step. The expected values stay in the fixture.
        var vims = request.GetProperty("vims");
        int windows = 0;
        if (vims.TryGetProperty("samples", out var samples)) {
            foreach (var row in vims.GetProperty("windows").EnumerateArray()) {
                var tau = samples[windows++].Deserialize<double[]>()!;
                int width = row[2].GetInt32(), centre = row[1].GetInt32(), first = centre - width/2;
                Check(tau.Length == width, "VIMS window width");
                var scan = new SaturnStrip(first, width, i =>
                    new Vector4(0, 0, 0, (float)(1 - SaturnLight.Transmission(tau[i-first], Math.Sin(8 / Degrees)))));
                var mean = 1 - scan.Average(centre - .5, width).W;
                Check(Math.Abs(mean - row[3].GetDouble()) < .00006, $"VIMS day {row[0]} at {centre}");
            }
            Check(windows == 6, "missing VIMS windows");
        }
        return (errors.Count == 0 ? 0 : 1, new { scenario = "viewer.saturn",
            status = errors.Count == 0 ? "passed" : "failed", errors, geometry, crossings, vimsWindows = windows, runtime });
    }
}
