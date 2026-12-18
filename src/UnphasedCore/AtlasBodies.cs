// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;

namespace Zakfo.Unphased.Core;

public sealed record AtlasBody(string Id, string Name, string Title, string Prefix, double RadiusKm,
    string Adapter, bool Regional, bool Photo, bool Terrain, bool Vector, bool GlobeHorizon, string DisplayProfile = "")
{
    public bool UsesRasterWorkspace() => Adapter is "mdis" or "cassini" or "galileo" or "opal" or "magellan";

    public bool Supports(string mode, bool horizonUp) => mode switch {
        "atlas" => Vector,
        "globe" => GlobeHorizon || !horizonUp,
        "photo" => Photo,
        _ => false
    };
}

public static class AtlasBodies
{
    public static JsonElement Contract { get; } = Load();
    public static IReadOnlyDictionary<string, AtlasBody> All { get; } = Read(Contract);

    private static JsonElement Load() {
        using var stream = typeof(AtlasBodies).Assembly.GetManifestResourceStream("AtlasBodies.json")
            ?? throw new InvalidDataException("Missing Atlas body definitions");
        return JsonSerializer.Deserialize<JsonElement>(stream);
    }

    public static IReadOnlyDictionary<string, AtlasBody> Read(JsonElement contract) {
        if (contract.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("Unsupported Atlas catalogue");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var bodies = new Dictionary<string, AtlasBody>();
        foreach (var row in contract.GetProperty("bodies").EnumerateArray()) {
            var body = row.Deserialize<AtlasBody>(options)!;
            foreach (var key in new[] {"photo", "terrain", "regional", "vector", "globeHorizon"})
                row.GetProperty(key).GetBoolean();
            if (string.IsNullOrEmpty(body.DisplayProfile)) throw new InvalidDataException("Missing viewer display profile");
            if (string.IsNullOrEmpty(body.Id) || string.IsNullOrEmpty(body.Adapter) ||
                body.Prefix != (body.Id == "lunar" ? "" : "/" + body.Id) || !(body.RadiusKm > 0) ||
                !bodies.TryAdd(body.Id, body)) throw new InvalidDataException("Invalid body " + body.Id);
        }
        if (!bodies.ContainsKey("lunar")) throw new InvalidDataException("Missing Atlas root");
        return bodies.AsReadOnly();
    }
}
