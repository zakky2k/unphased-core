// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

public readonly record struct AtlasFootprint(double West, double South, double East, double North) {
    public const double GlobalSpan = 359.925;
    public double Span => East - West;
    public double DegreesPerPixel(int width, int height) => Math.Max(Span / width, (North - South) / height);

    public double Offset(double longitude, bool preserveOverlap) {
        double across = longitude - West;
        if (preserveOverlap && across >= -1e-9 && across < Span) return across;
        across %= 360;
        return across < (preserveOverlap ? -1e-9 : 0) ? across + 360 : across;
    }

    public bool Contains(double latitude, double across, bool includeEast) {
        double margin = includeEast ? 0 : 1e-9;
        return double.IsFinite(latitude) && double.IsFinite(across) && Math.Abs(latitude) <= 90
            && latitude >= South - margin && latitude <= North + margin
            && (includeEast ? across <= Span : across < Span || Span >= GlobalSpan);
    }
}

public readonly record struct AtlasTileAddress(int Column, int Row) {
    public static AtlasTileAddress AtPixel(int column, int row, int side) => new(column / side, row / side);
}

public static class AtlasTileSelection {
    public static double ScaleDistance(double levelPitch, double requestedPitch) =>
        Math.Abs(Math.Log(levelPitch / requestedPitch));

    public static int SelectReduction(double sourcePixels, int mid, int overview) =>
        sourcePixels >= overview ? overview : sourcePixels >= mid ? mid : 1;

    public static double SignedLongitudeDelta(double longitude, double origin) =>
        Math.IEEERemainder(longitude - origin, 360);

    public static bool ContainsProjected(double column, double row, int width, int height, double margin) =>
        column >= -margin && column <= width + margin && row >= -margin && row <= height + margin;

    public static bool HasColour(uint alpha, uint minimum) => alpha >= minimum;
    public static bool HasHeight(float height) => float.IsFinite(height);

    public static string Key(string cacheId, string layer, string level, AtlasTileAddress address) =>
        $"{cacheId}/{layer}/{level}/{address.Column}-{address.Row}";
}
