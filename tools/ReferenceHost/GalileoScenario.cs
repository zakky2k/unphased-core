// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;
using System.Text.Json;
using Zakfo.Unphased.Core;

internal static class GalileoScenario {
    internal static (int Code, object Report) Run(JsonElement request, object runtime) {
        const double degrees = 180 / Math.PI;
        var errors = new List<string>();
        var geometry = new List<object>();
        bool ganymede = request.GetProperty("scenario").ValueEquals("viewer.ganymede");
        Func<DateTimeOffset, Site?, LunarAtlasGeometry> calculate = ganymede
            ? LunarAtlasGeometry.CalculateGanymede : LunarAtlasGeometry.CalculateEuropa;
        foreach (var row in request.GetProperty("observer").EnumerateArray()) {
            var utc = row[0].GetDateTimeOffset();
            var g = calculate(utc, null);
            var view = g.Observer;
            double west = (-Math.Atan2(view.Y, view.X) * degrees + 360) % 360;
            double latitude = Math.Asin(view.Z) * degrees;
            double pole = Math.Atan2(-Vector3.Cross(g.EquatorialNorth, view).Z, g.EquatorialNorth.Z) * degrees;
            geometry.Add(new { utc, west, latitude, pole });
            if (Math.Abs(Math.IEEERemainder(west - row[1].GetDouble(), 360)) > .5 ||
                Math.Abs(latitude - row[2].GetDouble()) > .1 ||
                Math.Abs(pole - row[3].GetDouble()) > .1) errors.Add($"geometry {utc:u}");
            var site = calculate(utc, new Site(50,14,240));
            if (Math.Abs(Vector3.Dot(site.Observer, site.Horizon)) > 1e-5 ||
                Math.Abs(site.Horizon.Length() - 1) > 1e-5) errors.Add("horizon");
        }
        if (ganymede) {
            var products503 = GalileoGrid.Ganymede;
            var body = AtlasBodies.All["ganymede"];
            foreach (var layer in request.GetProperty("layers").EnumerateObject()) {
                foreach (string mode in new[] { "globe", "photo" }) {
                    var display = ViewerDisplaySettings.Resolve(body.DisplayProfile, mode,
                        new Dictionary<string, bool> { ["colour"] = layer.Name == "colour", ["elevation"] = body.Terrain },
                        new Dictionary<string, JsonElement>());
                    if (display.Available.Contains("Saturation") != layer.Value.GetProperty("saturation").GetBoolean() ||
                        display.Available.Contains("Relief") || !display.Settings.ContainsKey("Saturation"))
                        errors.Add($"{mode} {layer.Name} display");
                }
            }
            foreach (var row in request.GetProperty("gazetteerWest").EnumerateArray()) {
                double east = -row[0].GetDouble(), lat = row[1].GetDouble();
                if (products503["photo"].Cell(east, lat) != (row[2].GetInt32(), row[3].GetInt32()) ||
                    products503["colour"].Cell(east, lat) != (row[5].GetInt32(), row[6].GetInt32()))
                    errors.Add("Ganymede landmark " + row);
            }
            foreach (var grid in products503.Values)
                if (grid.Cell(0,0) != grid.Cell(360,0) || grid.Cell(.001,89.999) != (0,0))
                    errors.Add("Ganymede seam or north pole");
            return (errors.Count == 0 ? 0 : 1, new { scenario = "viewer.ganymede", errors, geometry, runtime });
        }
        var products = GalileoGrid.Europa;
        var global = products["photo"];
        foreach (var row in request.GetProperty("gazetteerWest").EnumerateArray())
            if (global.Cell(-row[0].GetDouble(), row[1].GetDouble()) != (row[2].GetInt32(),row[3].GetInt32()))
                errors.Add("Gazetteer " + row);
        if (global.Cell(0,0) != global.Cell(360,0) || global.Cell(180,-85).Y <= 9503) errors.Add("seam or polar gap");
        foreach (var row in request.GetProperty("sitesEast").EnumerateArray()) {
            string key = row[0].GetString()!;
            double lon = row[1].GetDouble(), lat = row[2].GetDouble();
            if (products[key].Cell(lon,lat) != (row[3].GetInt32(),row[4].GetInt32()) ||
                products[key+"dem"].Cell(lon-360,lat) != (row[5].GetInt32(),row[6].GetInt32()))
                errors.Add(key);
        }
        return (errors.Count == 0 ? 0 : 1, new { scenario = "viewer.europa", errors, geometry, runtime });
    }
}
