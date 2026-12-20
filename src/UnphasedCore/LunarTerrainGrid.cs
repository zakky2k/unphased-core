// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

/// Native archive grids are anchored at the centre of pixel zero.
public static class LunarTerrainGrid {
    public static (double X, double Y) Pixel(double latitude, double longitude, double x0, double y0,
            double dx, double dy, int pole, double centralLongitude, double radius, double factor) {
        double x, y;
        if (pole == 0) {
            // Most probes need at most one turn. Keep IEEE tie handling at
            // odd half turns and support arbitrary multi-turn coordinates.
            double offset = longitude - x0;
            if (offset > 180 && offset < 540) offset -= 360;
            else if (offset < -180 && offset > -540) offset += 360;
            else if (Math.Abs(offset) > 180) offset = Math.IEEERemainder(offset, 360);
            x = x0 + offset;
            y = latitude;
        } else {
            if (pole * latitude < 0) return (double.PositiveInfinity, double.PositiveInfinity);
            double angle = (longitude - centralLongitude) * Math.PI / 180;
            double distance = 2 * radius * factor * Math.Tan((90 - pole * latitude) * Math.PI / 360);
            x = distance * Math.Sin(angle);
            y = -pole * distance * Math.Cos(angle);
        }
        return ((x - x0) / dx, (y - y0) / dy);
    }
}
