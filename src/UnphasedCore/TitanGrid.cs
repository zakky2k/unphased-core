// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;

namespace Zakfo.Unphased.Core;

public sealed record TitanGrid(string Name, string Sha256, int Width, int Height, long Size,
                               Dictionary<string, double>? Limits, string Doi, TitanGrid.DetachedLabel? Label) {
    public sealed record DetachedLabel(string Name, string Url, long Bytes, string Sha256);

    public bool Matches(TitanGrid candidate) =>
        Width == candidate.Width && Height == candidate.Height && Doi == candidate.Doi && Label == candidate.Label &&
        (Limits is null ? candidate.Limits is null : candidate.Limits?.Count == Limits.Count &&
            Limits.All(pair => candidate.Limits.TryGetValue(pair.Key, out double value) && pair.Value == value));

    public static IReadOnlyDictionary<string, TitanGrid> All { get; } = Load();

    private static Dictionary<string, TitanGrid> Load() {
        using var resource = typeof(TitanGrid).Assembly.GetManifestResourceStream("TitanProducts.json")
            ?? throw new InvalidDataException("Missing Titan projections.");
        return JsonSerializer.Deserialize<Dictionary<string, TitanGrid>>(resource, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    public (double Latitude, double Longitude) Centre() =>
        Limits != null ? ((Limits["MAXIMUM_LATITUDE"]+Limits["MINIMUM_LATITUDE"])/2,
                          (360-(Limits["WESTERNMOST_LONGITUDE"]+Limits["EASTERNMOST_LONGITUDE"])/2)%360)
        : (Name == "North polar" ? 90 : Name == "South polar" ? -90 : 0, 0);

    // ISS uses the 2575 km map sphere, distinct from the IAU mean viewer radius.
    public (int X, int Y) Cell(double east, double latitude) {
        const double rad = Math.PI / 180;
        east = (east % 360 + 360) % 360;
        if (Limits != null) {
            double west = Limits["WESTERNMOST_LONGITUDE"], span = west - Limits["EASTERNMOST_LONGITUDE"];
            double x = (east + west) % 360;
            double y = Limits["MAXIMUM_LATITUDE"] - latitude;
            return ((int)Math.Floor(x * Width / span), (int)Math.Floor(y * 128));
        }
        const double scale = 2575000.0 / 702;
        if (Name == "Global")
            return ((int)Math.Floor(Width/2 + (east-180)*rad*scale), (int)Math.Floor(Height/2 - latitude*rad*scale));
        int sign = Name == "North polar" ? 1 : -1;
        double radius = 2 * scale * Math.Tan((90 - sign * latitude)*rad/2);
        return ((int)Math.Floor(Width/2 + radius * Math.Sin(east*rad)),
                (int)Math.Floor(Height/2 + sign * radius * Math.Cos(east*rad)));
    }
}
