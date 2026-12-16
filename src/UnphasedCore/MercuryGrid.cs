// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public static class MercuryGrid
{
    // Global pixel-is-area grid, north first, longitude positive east.
    public static (int X, int Y) Cell(double longitude, double latitude, int width, int height)
    {
        if (!double.IsFinite(longitude) || !double.IsFinite(latitude) || Math.Abs(latitude) > 90)
            throw new ArgumentOutOfRangeException(nameof(latitude));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        double east = longitude % 360;
        if (east < 0) east += 360;
        return (Math.Min(width - 1, (int)(east / 360 * width)),
                Math.Min(height - 1, (int)((90 - latitude) / 180 * height)));
    }
}
