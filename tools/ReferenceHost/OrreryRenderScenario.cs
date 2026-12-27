// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;

// Evaluate the captures independently of the graphics API. The producer decodes
// PNGs to straight RGBA so the reference remains portable and dependency-free.
internal static class OrreryRenderScenario
{
    const int Bytes = 1280 * 720 * 4;
    const long EventUtc = 1741976100000;
    static readonly (string Name, string? Target, double? Distance)[] Cases = [
        ("overview", null, 24), ("earth", "Earth", .007), ("mars", "Mars", .00011),
        ("jupiter", "Jupiter", null), ("rings", "Saturn", .002), ("lunar", "Lunar", .00006),
        ("glyph", null, 4), ("voyager", "Voyager 1", 2.4e-10), ("pioneer", "Pioneer 10", 2.4e-10),
        ("horizons", "New Horizons", 2.4e-10), ("observer", "Lunar", null),
        ("satellites", "Jupiter", .03), ("asteroid", "Vesta", .000012)
    ];

    static void ReadFrame(string path, byte[] buffer)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length != Bytes) throw new InvalidDataException("Expected 1280 x 720 RGBA.");
        stream.ReadExactly(buffer);
    }

    public static (int Code, object Report) Run(JsonElement request, string directory, object runtime)
    {
        try {
            return Compare(request, directory, runtime);
        }
        catch (Exception error) when (error is KeyNotFoundException or FormatException or InvalidDataException) {
            // Use the host's structured invalid-request response for incomplete captures.
            throw new ArgumentException(error.Message, error);
        }
    }

    static (int Code, object Report) Compare(JsonElement request, string directory, object runtime)
    {
        var frames = request.GetProperty("frames");
        if (frames.GetPropertyCount() != 2 * Cases.Length) throw new ArgumentException("Expected two complete passes.");
        var baseline = new byte[Bytes];
        var candidate = new byte[Bytes];
        var results = new List<object>();
        int failures = 0;
        for (int pass = 1; pass <= 2; pass++) {
            foreach (var (name, target, distance) in Cases) {
                string key = $"{pass}-{name}";
                var pair = frames.GetProperty(key);
                var d1 = pair.GetProperty("D1");
                var webGpu = pair.GetProperty("WebGPU");
                // The observer and Jovian preset calculate distance after connecting.
                double actual = d1.GetProperty("camera").GetProperty("distance").GetDouble();
                bool state = JsonElement.DeepEquals(d1, webGpu) &&
                    d1.GetProperty("utc").GetInt64() == EventUtc && !d1.GetProperty("playing").GetBoolean() &&
                    d1.GetProperty("focus").GetString() == target && d1.GetProperty("selected").GetString() == target &&
                    d1.GetProperty("view").GetString() == (name == "observer" ? "observer" : target == null ? "whole" : "body") &&
                    d1.GetProperty("styleName").GetString() == (name == "glyph" ? "glyph" : "sphere") &&
                    double.IsFinite(actual) && actual > 0 && (distance == null || actual == distance);
                ReadFrame(Path.Combine(directory, key + ".D1.rgba"), baseline);
                ReadFrame(Path.Combine(directory, key + ".WebGPU.rgba"), candidate);
                int max = 0, outliers = 0, alpha = 0, dark = 0, light = 0;
                for (int i = 0; i < Bytes; i += 4) {
                    int delta = 0;
                    for (int c = i; c < i + 3; c++)
                        delta = Math.Max(delta, Math.Abs(baseline[c] - candidate[c]));
                    max = Math.Max(max, delta);
                    if (delta > 2) outliers++;
                    if (baseline[i + 3] != 255 || candidate[i + 3] != 255) alpha++;
                    if (baseline[i] < 60) dark++;
                    if (baseline[i] > 90) light++;
                }
                bool passed = state && outliers == 0 && alpha == 0 && dark > 100 && light > 100;
                if (!passed) failures++;
                results.Add(new { key, state, max, outliers, alpha, dark, light, passed });
            }
        }
        return (failures == 0 ? 0 : 1, new {
            version = 1, scenario = "orrery.render", status = failures == 0 ? "passed" : "failed",
            failures, results, runtime
        });
    }
}
