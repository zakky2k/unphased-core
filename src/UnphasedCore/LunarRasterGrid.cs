// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>Archive coordinates refer to pixel centres. Cylindrical grids use degrees, polar grids use metres.</summary>
public readonly record struct LunarRasterGrid(string Projection, double X, double Y, double Dx, double Dy,
    int Pole, double Longitude, double Radius, double Factor) {
    public const int TileSize = 512;

    public bool Valid => double.IsFinite(X) && double.IsFinite(Y) &&
        double.IsFinite(Dx) && double.IsFinite(Dy) && Dx > 0 && Dy < 0 && double.IsFinite(Longitude) &&
        (Projection == "cylindrical" && Pole == 0 ||
         Projection == "polar" && Pole is 1 or -1 && Radius == 1737400 &&
         double.IsFinite(Factor) && Factor > 0);

    public bool Accepts(int width, int height, int tileSize) =>
        tileSize == TileSize && width is > 0 and <= 400000 && height is > 0 and <= 400000 && Valid;

    public (double X, double Y) Pixel(double latitude, double longitude) {
        double x, y;
        if (Projection == "cylindrical") {
            x = X + AtlasTileSelection.SignedLongitudeDelta(longitude, X);
            y = latitude;
        } else {
            if (Pole * latitude < 0) return (double.PositiveInfinity, double.PositiveInfinity);
            double angle = (longitude - Longitude) * Math.PI / 180;
            double distance = 2 * Radius * Factor * Math.Tan((90 - Pole * latitude) * Math.PI / 360);
            x = distance * Math.Sin(angle);
            y = -Pole * distance * Math.Cos(angle);
        }
        return ((x - X) / Dx, (y - Y) / Dy);
    }
}

/// <summary>Bounded FIFO for one open, immutable archive. Use under the reader's existing lock.</summary>
public sealed class LunarRasterTiles<T> where T : class {
    private readonly Dictionary<(int, int), T?> tiles = new();
    private readonly Queue<(int, int)> order = new();
    private readonly int capacity;
    private readonly bool retainMissing;
    private readonly Func<int, int, T?> load;
    private (int, int) lastKey = (-1, -1);
    private T? last;

    public LunarRasterTiles(int capacity, bool retainMissing, Func<int, int, T?> load) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        this.capacity = capacity;
        this.retainMissing = retainMissing;
        this.load = load;
    }

    public T? Get(int x, int y) {
        // Four neighbours and consecutive samples usually share a tile. A hit never changes FIFO order.
        if (lastKey == (x, y)) return last;
        if (!tiles.TryGetValue((x, y), out var tile)) {
            tile = load(x, y);
            if (tile != null || retainMissing) {
                if (order.Count == capacity) tiles.Remove(order.Dequeue());
                order.Enqueue((x, y));
                tiles.Add((x, y), tile);
            }
        }
        lastKey = (x, y);
        last = tile;
        return tile;
    }

    public void Clear() {
        lastKey = (-1, -1);
        last = null;
        tiles.Clear();
        order.Clear();
    }
}

/// <summary>Sample a validated grid. Readers supply native values and alpha. Missing cells have zero alpha.</summary>
public sealed class LunarRasterSampler(LunarRasterGrid grid, int width, int height,
    Func<int, int, (float Value, byte Alpha)> read) {
    public (float Value, float Coverage) Sample(double latitude, double longitude) {
        var (x, y) = grid.Pixel(latitude, longitude);
        if (!(x >= -.5 && y >= -.5 && x <= width - .5 && y <= height - .5)) return default;
        double edge = Math.Min(Math.Min(x + .5, width - .5 - x), Math.Min(y + .5, height - .5 - y));
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        int left = (int)x, top = (int)y;
        int right = Math.Min(left + 1, width - 1), bottom = Math.Min(top + 1, height - 1);
        float u = (float)(x - left), v = (float)(y - top), sum = 0, weight = 0;
        Add(left, top, (1 - u) * (1 - v));
        Add(right, top, u * (1 - v));
        Add(left, bottom, (1 - u) * v);
        Add(right, bottom, u * v);

        // Renormalise the value over valid neighbours. Feather only the coverage over eight pixels.
        return weight > 0 ? (sum / weight, weight * LunarShadowMask.SmoothStep((float)(edge / 8))) : default;

        void Add(int column, int row, float opacity) {
            if (opacity <= 0) return;
            var (value, alpha) = read(column, row);
            if (alpha == 0 || !float.IsFinite(value)) return;
            opacity *= alpha / 255f;
            sum += value * opacity;
            weight += opacity;
        }
    }
}
