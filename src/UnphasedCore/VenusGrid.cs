// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public static class VenusGrid {
    public const int Width = 506928, Height = 230948;
    private const double Metres = 6051000 * Math.PI / 180;
    // The global cache retains the source columns starting at 180 W.
    public static (int X, int Y) Global(double longitude, double latitude, int width) =>
        MercuryGrid.Cell(longitude + 180, latitude, width, width / 2);

    public static (int X, int Y) Radar(double longitude, double latitude) {
        double east = longitude - 360 * Math.Floor((longitude + 180) / 360);
        return (Math.Max(0, (int)Math.Floor((east * Metres + 19009775.9367) / 75)),
                (int)Math.Floor((8871191.6025 - latitude * Metres) / 75));
    }

    public static (double Lat, double Lon) Centre(int x, int y, int width, int height) =>
        ((8871191.6025 - (y + height / 2.0) * 75) / Metres,
         ((x + width / 2.0) * 75 - 19009775.9367) / Metres);

    public static float Elevation(short dn) => dn == short.MinValue ? float.NaN : dn;
}
