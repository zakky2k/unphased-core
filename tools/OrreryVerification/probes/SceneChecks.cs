// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using System.Text.Json;
using static System.Math;
using static Bodies;

// Compiled only in a disposable copy by check_scene.py. DockCheck issues
// the same sequence of commands as the browser reference in scene_checks.js.
sealed partial class Scene {
    readonly List<string> jupiterCasters = [];
    string regressionStep = "";
    Marker? panOrigin;

    void CheckPositions() {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "positions.json")));
        var reference = doc.RootElement;
        var times = reference.GetProperty("times");
        int count = 0, missing = 0;
        foreach (var item in reference.GetProperty("positions").EnumerateObject()) {
            var name = item.Name == "Moon" ? "Lunar" : item.Name;
            if (item.Value.GetArrayLength() != times.GetArrayLength()) throw new InvalidDataException(name);
            for (int i = 0; i < times.GetArrayLength(); ++i) {
                var at = times[i].GetInt64();
                var expected = item.Value[i];
                var actual = Position(name, at);
                ++count;
                if (expected.ValueKind == JsonValueKind.Null && actual is null) {
                    ++missing;
                    continue;
                }
                if (expected.ValueKind != JsonValueKind.Array || expected.GetArrayLength() != 3 ||
                    actual is not V v || !v.Array.Select((a, axis) => Abs(a - expected[axis].GetDouble()) < 1e-12).All(ok => ok))
                    throw new InvalidDataException($"Position mismatch for {name} at {at}");
            }
        }
        if (count != 66 || missing != 25) throw new InvalidDataException("Incomplete position coverage");
    }

    void CheckOffAxisDiscs() {
        var saved = (utc, focus, view, yaw, pitch, distance, size);
        const int w = 367, h = 136;
        var saturn = All["Saturn"];
        var tethys = All["Tethys"];
        try {
            view = "body";
            focus = tethys.Name;
            yaw = -.25;
            pitch = .88;
            size = 0;
            distance = 12 * tethys.Km / AU;
            foreach (var at in new[] { 1798489178000L, 1741976100000L }) {
                utc = at;
                Camera(w, h);
                var moon = Project(tethys, Position(tethys.Name, utc)!.Value);
                if (moon is null || moon.X != w / 2.0 || moon.Y != h / 2.0 || !(Abs(moon.R - h / Sqrt(143)) < 1e-8))
                    throw new InvalidDataException("Focused moon changed size or position");
                var planet = Project(saturn, Position(saturn.Name, utc)!.Value);
                if (at == 1741976100000L ? planet != null : planet is null || !(planet.X - 140270 / saturn.Km * planet.R > w))
                    throw new InvalidDataException("Off-axis Saturn hides Tethys");
            }
            focus = null;
            yaw = pitch = 0;
            double radius = saturn.Km / AU;
            distance = 10 * radius;
            Camera(w, h);
            var front = Project(saturn, new(0, 5 * radius, 0));
            if (front is null || !(front.D < distance && Abs(front.R - h / Sqrt(24)) < 1e-8))
                throw new InvalidDataException("Foreground disc size");
            foreach (var side in new[] { -1, 1 }) {
                foreach (var offset in new[] { .99, 1.01 }) {
                    var p = Project(saturn, new(side * offset * radius, 5 * radius, 0));
                    if (p is null || (Abs(p.X - w / 2.0) < p.R) != (offset < 1))
                        throw new InvalidDataException("Incorrect grazing occultation");
                }
            }
        }
        finally {
            (utc, focus, view, yaw, pitch, distance, size) = saved;
        }
    }

    void Regression(string action) {
        if (focus != "Jupiter" || playing) throw new InvalidDataException("Expected paused Jupiter");
        if (!Paint.Accelerated || Paint.GpuGlobes == 0 || Paint.ReadbackBytes == 0)
            throw new InvalidDataException("Missing GPU globe readback " + Paint.FallbackReason);
        switch (action) {
            case "baseline":
                CheckPositions();
                CheckOffAxisDiscs();
                if (utc != 1741976100000L || !jupiterCasters.Order(StringComparer.Ordinal).SequenceEqual(new[] { "Callisto", "Io" }))
                    throw new InvalidDataException($"Unexpected Jupiter shadows at {utc}: {string.Join(",", jupiterCasters)}");
                break;
            case "hold":
                break;
            case "time":
                Seek(utc + 125 * 60000);
                if (utc != 1741983600000L) throw new InvalidDataException("Time advance");
                break;
            case "pan":
                panOrigin = marks.Single(m => m.B.Name == "Jupiter");
                break;
            case "zoom":
                var marker = marks.Single(m => m.B.Name == "Jupiter");
                if (panOrigin is null || !(Sqrt(Pow(marker.X - panOrigin.X - 80, 2) +
                                               Pow(marker.Y - panOrigin.Y - 40, 2)) < 1e-5))
                    throw new InvalidDataException("Camera offset");
                Zoom(-Log(1.5) / ZoomStep);
                break;
            case "rotate":
                Input("pointerdown", 50, 50, "");
                Input("pointermove", 50 - .25 / .009, 50, "");
                Input("pointerup", 50 - .25 / .009, 50, "");
                break;
            case "finish":
                panOrigin = null;
                Console.WriteLine($"Scene GPU {Paint.Adapter} globes {Paint.GpuGlobes} readback {Paint.ReadbackBytes}");
                break;
            default:
                throw new InvalidDataException(action);
        }
        regressionStep = action;
    }
}
