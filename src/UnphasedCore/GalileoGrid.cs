// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;

namespace Zakfo.Unphased.Core;

public sealed record GalileoGrid(string Name, string Sha256, int Width, int Height,
                                double Left, double Top, double Pitch, double Radius, long Size = 0) {
    public static IReadOnlyDictionary<string, GalileoGrid> Europa { get; } = Load("Europa");
    public static IReadOnlyDictionary<string, GalileoGrid> Ganymede { get; } = Load("Ganymede");
    public static IReadOnlyDictionary<string, GalileoGrid> Callisto { get; } = Load("Callisto");
    public static IReadOnlyDictionary<string, GalileoGrid>? ForBody(string id) => id switch {
        "europa" => Europa,
        "ganymede" => Ganymede,
        "callisto" => Callisto,
        _ => null
    };

    private static Dictionary<string, GalileoGrid> Load(string name) {
        using var resource = typeof(GalileoGrid).Assembly.GetManifestResourceStream(name + "Products.json")
            ?? throw new InvalidDataException($"Missing {name} grids.");
        return JsonSerializer.Deserialize<Dictionary<string, GalileoGrid>>(resource, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    // GeoTIFFs have a 180 E central meridian. Coordinates at the outer edge are outside.
    public (int X, int Y) Cell(double east, double latitude) {
        double scale = Radius * (Math.PI / 180);
        return ((int)Math.Floor((((east % 360 + 360) % 360 - 180) * scale - Left) / Pitch),
                (int)Math.Floor((Top - latitude * scale) / Pitch));
    }

    public (double East, double Latitude) Centre() =>
        (180 + (Left + Width * Pitch / 2) / Radius * (180 / Math.PI),
         (Top - Height * Pitch / 2) / Radius * (180 / Math.PI));
}
