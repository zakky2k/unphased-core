// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations
#nullable disable warnings

using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

/// <summary>Tiles retain their source grid. Coordinates refer to pixel centres.</summary>
internal sealed class LunarArchiveRaster : IDisposable {
    // Capability 4 accepts NAC regional DTMs in the existing height containers.
    internal const int SupportedVersion = 4;
    private const string RoundedFormat = "unphased-archive-raster-v3";
    private const string Format = "unphased-archive-raster-v1";
    private const string EncodedFormat = "unphased-archive-raster-v2";
    internal sealed record EncodingOptions(string Format);

    internal sealed record Grid(string Projection, double X, double Y, double Dx, double Dy,
        int Pole, double Longitude, double Radius, double Factor) {
        internal bool Valid => double.IsFinite(X) && double.IsFinite(Y) &&
            double.IsFinite(Dx) && double.IsFinite(Dy) && Dx > 0 && Dy < 0 && double.IsFinite(Longitude) &&
            (Projection == "cylindrical" && Pole == 0 ||
             Projection == "polar" && Math.Abs(Pole) == 1 && Radius == 1737400 &&
             double.IsFinite(Factor) && Factor > 0);

        internal (double X, double Y) Pixel(double latitude, double longitude) =>
            LunarTerrainGrid.Pixel(latitude, longitude, X, Y, Dx, Dy, Pole, Longitude, Radius, Factor);
    }

    internal sealed record Header(string Format, string Catalogue, string Key, int Width, int Height,
        int TileSize, string Kind, Grid Geometry, float? HighestMeters, EncodingOptions Encoding = null);

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string path;
    internal Header Metadata { get; }
    private ZipArchive archive;
    private readonly Dictionary<(int, int), Tile> tiles = new();
    private readonly Queue<(int, int)> order = new();
    private (int Col, int Row) lastKey = (-1, -1);
    private Tile lastTile;
    private sealed record Tile(int Width, float[] Heights, byte[] Photo, byte[] Mask);
    internal float HighestKm => Metadata.HighestMeters.GetValueOrDefault() * .001f + 10;

    internal float SpacingKm(double latitude, double longitude) {
        var (x, y) = Metadata.Geometry.Pixel(latitude, longitude);
        if (!(x >= 0 && y >= 0 && x < Metadata.Width && y < Metadata.Height)) return float.PositiveInfinity;
        var grid = Metadata.Geometry;
        return grid.Projection == "polar"
            ? (float)(grid.Dx * (1 + Math.Sin(grid.Pole * latitude * Math.PI / 180)) / (2000 * grid.Factor))
            : (float)(grid.Dx * grid.Radius * Math.Cos(latitude * Math.PI / 180) * Math.PI / 180000);
    }

    // Largest supported grid is 400000 square. Allow one alpha mask per tile.
    private const int MaxSide = (400000 + 511) / 512;
    private static ZipArchive OpenRaster(string path) =>
        LunarPhotoArchive.Open(path, 2L << 40, 1 + 2 * MaxSide * MaxSide, projected: true);

    internal LunarArchiveRaster(string path, string catalogue, bool photo) {
        this.path = path;
        using var source = OpenRaster(path);
        Metadata = JsonSerializer.Deserialize<Header>(
            LunarPhotoArchive.ReadEntry(source, "manifest.json", 16384), Json);
        if (Metadata is not { TileSize: 512, Width: > 0 and <= 400000,
                Height: > 0 and <= 400000, Geometry.Valid: true, Key.Length: > 0 }
            || (Metadata.Format != Format && !(!photo && Metadata.Format == RoundedFormat &&
                Metadata.Encoding?.Format == "height-delta-rounded") && !(photo && Metadata.Format == EncodedFormat &&
                Metadata.Encoding?.Format is "jpeg" or "tiff" or "geotiff"))
            || Metadata.Catalogue != catalogue || Metadata.Kind != (photo ? "photo" : "height")
            || (!photo && (Metadata.HighestMeters is not { } max || !float.IsFinite(max)))
            || Path.GetFileName(path) != $"archive-{catalogue}-{Metadata.Key}.tiles")
            throw new InvalidDataException("Archive raster manifest does not match the requested product.");
    }

    private LunarArchiveRaster leftPhoto, rightPhoto, topPhoto, bottomPhoto;
    private const double JoinTolerance = 1e-6; // pixels

    // Link only co-registered, touching polar products. Small residuals arise from
    // evaluating the projection at the axes (for example 2.8e-12 m at the pole).
    internal void LinkPhoto(LunarArchiveRaster other) {
        var a = Metadata.Geometry;
        var b = other.Metadata.Geometry;
        if (Metadata.Kind != "photo" || other.Metadata.Kind != "photo" ||
            Metadata.Catalogue != other.Metadata.Catalogue || a.Projection != "polar" ||
            a with { X = b.X, Y = b.Y } != b) return;
        double x = (b.X - a.X) / a.Dx, y = (b.Y - a.Y) / a.Dy;
        if (Math.Abs(y) < JoinTolerance && Metadata.Height == other.Metadata.Height) {
            if (Math.Abs(x - Metadata.Width) < JoinTolerance) rightPhoto = other;
            if (Math.Abs(x + other.Metadata.Width) < JoinTolerance) leftPhoto = other;
        }
        if (Math.Abs(x) < JoinTolerance && Metadata.Width == other.Metadata.Width) {
            if (Math.Abs(y - Metadata.Height) < JoinTolerance) bottomPhoto = other;
            if (Math.Abs(y + other.Metadata.Height) < JoinTolerance) topPhoto = other;
        }
    }

    internal (float Value, float Coverage) Sample(double latitude, double longitude) {
        return TryLocate(latitude, longitude, out var pixel) ? SamplePixel(pixel) : default;
    }

    // Projection and half-pixel bounds depend only on immutable metadata. Reject
    // misses before taking the shared tile lock, including on polar and wrapped grids.
    internal bool TryLocate(double latitude, double longitude, out (double X, double Y) pixel) {
        pixel = Metadata.Geometry.Pixel(latitude, longitude);
        return (pixel.X >= -.5 || leftPhoto != null && pixel.X >= -.5 - JoinTolerance)
            && (pixel.Y >= -.5 || topPhoto != null && pixel.Y >= -.5 - JoinTolerance)
            && (pixel.X <= Metadata.Width - .5 || rightPhoto != null && pixel.X <= Metadata.Width - .5 + JoinTolerance)
            && (pixel.Y <= Metadata.Height - .5 || bottomPhoto != null && pixel.Y <= Metadata.Height - .5 + JoinTolerance);
    }

    internal (float Value, float Coverage) SamplePixel((double X, double Y) pixel) {
        var (x, y) = pixel;
        double xmax = Metadata.Width - 1, ymax = Metadata.Height - 1;
        double cx = Math.Clamp(x, 0, xmax), cy = Math.Clamp(y, 0, ymax);
        var (value, weight) = Interpolate(cx, cy);
        if (weight <= 0) return default;
        if (x >= 7.5 && y >= 7.5 && xmax - x >= 7.5 && ymax - y >= 7.5) return (value, weight);
        double edge = 8;
        float horizontal = 0;
        CheckEdge(x + .5, leftPhoto, 0, cy, leftPhoto?.Metadata.Width - 1 ?? 0, cy, true);
        CheckEdge(xmax + .5 - x, rightPhoto, xmax, cy, 0, cy, true);
        CheckEdge(y + .5, topPhoto, cx, 0, cx, topPhoto?.Metadata.Height - 1 ?? 0, false);
        CheckEdge(ymax + .5 - y, bottomPhoto, cx, ymax, cx, 0, false);
        return (value, weight * LunarShadowRelief.SmoothStep((float)(edge / 8)));

        void CheckEdge(double distance, LunarArchiveRaster neighbor, double ax, double ay, double bx, double by, bool acrossX) {
            if (distance >= 8) return;
            // Feather exposed edges and masked gaps, even on an otherwise shared border.
            if (neighbor != null && Interpolate(ax, ay).Weight >= 1) {
                var adjacent = neighbor.Interpolate(bx, by);
                if (adjacent.Weight >= 1) {
                    if (distance >= .5) return;
                    float fraction = (float)(.5 - Math.Max(0, distance));
                    if (acrossX) horizontal = fraction;
                    else if (horizontal > 0) {
                        // At a four-way corner interpolate both rows before blending vertically.
                        var diagonal = x < 0 ? neighbor.leftPhoto : neighbor.rightPhoto;
                        if (diagonal != null) {
                            var corner = diagonal.Interpolate(x < 0 ? diagonal.Metadata.Width - 1 : 0, by);
                            if (corner.Weight >= 1) adjacent.Value += (corner.Value - adjacent.Value) * horizontal;
                        }
                    }
                    value += (adjacent.Value - value) * fraction;
                    return;
                }
            }
            edge = Math.Min(edge, distance);
        }
    }

    private (float Value, float Weight) Interpolate(double x, double y) {
        int left = (int)x, top = (int)y;
        int right = Math.Min(left + 1, Metadata.Width - 1), bottom = Math.Min(top + 1, Metadata.Height - 1);
        float u = (float)(x - left), v = (float)(y - top), sum = 0, weight = 0;
        Add(left, top, (1 - u) * (1 - v));
        Add(right, top, u * (1 - v));
        Add(left, bottom, (1 - u) * v);
        Add(right, bottom, u * v);
        return weight > 0 ? (sum / weight, weight) : default;

        void Add(int column, int row, float opacity) {
            if (opacity <= 0) return;
            var tile = TileAt(column / Metadata.TileSize, row / Metadata.TileSize);
            if (tile == null) return;
            int index = (row % Metadata.TileSize) * tile.Width + column % Metadata.TileSize;
            float value = tile.Photo != null ? tile.Photo[index] : tile.Heights[index];
            if (!float.IsFinite(value)) return;
            if (tile.Mask != null) opacity *= tile.Mask[index] / 255f;
            sum += value * opacity;
            weight += opacity;
        }
    }

    private Tile TileAt(int col, int row) {
        // All four bilinear taps usually share a tile. Cache missing tiles too.
        // Each different lookup replaces this reference, including after FIFO eviction.
        if (lastKey == (col, row)) return lastTile;
        lastTile = FindTile(col, row);
        lastKey = (col, row);
        return lastTile;
    }

    private Tile FindTile(int col, int row) {
        if (tiles.TryGetValue((col, row), out var tile)) return tile;
        int side = Metadata.TileSize;
        int width = Math.Min(side, Metadata.Width - col * side), height = Math.Min(side, Metadata.Height - row * side);
        archive ??= OpenRaster(path);
        bool photo = Metadata.Kind == "photo";
        string encoding = Metadata.Format == EncodedFormat ? Metadata.Encoding.Format : null;
        string extension = Metadata.Format == RoundedFormat ? "dem" : encoding switch { "jpeg" => "jpg", "tiff" or "geotiff" => "tif", _ => photo ? "png" : "f32" };
        string name = $"{col}-{row}.{extension}";
        var entry = archive.GetEntry(name);
        if (entry != null) {
            if (entry.Length > side * side * 5 + 65536) throw new InvalidDataException("Archive raster tile is too large.");
            float[] heights = null;
            byte[] values = null, mask = null;
            if (photo) {
                var pixels = LunarPhotoArchive.ReadEncodedTile(archive, name, width, height, encoding ?? "png");
                values = new byte[width * height];
                mask = new byte[values.Length];
                for (int i = 0; i < values.Length; i++) {
                    values[i] = pixels[4 * i];
                    mask[i] = pixels[4 * i + 3];
                }
            } else {
                var payload = LunarPhotoArchive.ReadEntry(archive, name, width * height * 4 + 1);
                heights = AtlasHeightTile.Decode(payload, width, height, extension == "dem");
            }
            tile = new Tile(width, heights, values, mask);
        }
        // A wide polar crop may cross dozens of tiles in one scanline.
        if (order.Count == (photo ? 96 : 12)) tiles.Remove(order.Dequeue());
        order.Enqueue((col, row));
        tiles.Add((col, row), tile);
        return tile;
    }

    public void Dispose() => archive?.Dispose();
}

internal sealed class LunarArchiveRasterSet : IDisposable {
    private readonly List<LunarArchiveRaster> rasters = new();
    private readonly List<LunarKaguyaPhoto> kaguya = new();
    private readonly List<(string Catalogue, LunarArchiveRaster Raster, LunarKaguyaPhoto Kaguya, LunarPhotoTone.Grade? Grade)> layers = new();
    private readonly object gate = new();
    internal float HighestKm => rasters.Count == 0 ? 0 : rasters.Max(item => item.HighestKm);

    internal static bool IsTerrain(string id) =>
        id is "lroc-gld100" or "lroc-nac-dtms" || id.StartsWith("pgda-lola-", StringComparison.Ordinal);
    internal static bool IsPhoto(string id) => LunarKaguyaProduct.IsVariant(id) || id.StartsWith("nac-max-", StringComparison.Ordinal);

    internal LunarArchiveRasterSet(string[] catalogueIds, bool photo, LunarLayerRecipe recipe = null) {
        try {
            foreach (string catalogue in (catalogueIds ?? []).Reverse()) {
                var grade = recipe?.GradeFor(catalogue);
                if (photo && LunarKaguyaProduct.IsVariant(catalogue)) {
                    var variant = new LunarKaguyaPhoto(null, catalogue);
                    kaguya.Add(variant);
                    layers.Add((catalogue, null, variant, grade));
                    continue;
                }
                if (!(photo ? IsPhoto(catalogue) : IsTerrain(catalogue))) continue;
                foreach (string path in Directory.EnumerateFiles(LunarAtlasAssets.FolderPath, $"archive-{catalogue}-*.tiles")
                    .OrderBy(Path.GetFileName, StringComparer.Ordinal)) {
                    var raster = new LunarArchiveRaster(path, catalogue, photo);
                    if (photo) {
                        foreach (var other in rasters) {
                            raster.LinkPhoto(other);
                            other.LinkPhoto(raster);
                        }
                    }
                    rasters.Add(raster);
                    layers.Add((catalogue, raster, null, grade));
                }
            }
        } catch {
            Dispose();
            throw;
        }
    }

    internal LunarPhotoLayer Photo(double latitude, double longitude, float filterDegrees, double pixelRadians,
        ISet<string> contributors = null) {
        lock (gate) {
            LunarPhotoLayer result = default;
            foreach (var (catalogue, raster, variant, grade) in layers) {
                LunarPhotoLayer sample;
                if (variant != null) {
                    sample = variant.SampleLayer(latitude, longitude, filterDegrees, variant.RegionalReduction(pixelRadians));
                } else {
                    var (value, coverage) = raster.Sample(latitude, longitude);
                    sample = new LunarPhotoLayer(new Vector3(value), coverage, value);
                }
                if (sample.Weight > 0) contributors?.Add(catalogue);
                result = result.Over(sample.WithGrade(grade));
                if (result.Weight >= 1) break;
            }
            return result;
        }
    }

    internal float Terrain(float latitude, float longitude, float fallback, float opacity) {
        int first = 0;
        (double X, double Y) pixel = default;
        while (first < rasters.Count && !rasters[first].TryLocate(latitude, longitude, out pixel)) first++;
        if (first == rasters.Count) return fallback;
        lock (gate) {
            float remaining = 1, result = 0;
            for (int i = first; i < rasters.Count; i++) {
                var raster = rasters[i];
                if (i != first && !raster.TryLocate(latitude, longitude, out pixel)) continue;
                var (meters, coverage) = raster.SamplePixel(pixel);
                result += (meters * .001f + 10) * coverage * remaining;
                remaining *= 1 - coverage;
                if (remaining <= 0) break;
            }
            return fallback + opacity * (result - (1 - remaining) * fallback);
        }
    }

    internal float SpacingKm(double latitude, double longitude, float fallback) {
        foreach (var raster in rasters)
            fallback = Math.Min(fallback, raster.SpacingKm(latitude, longitude));
        return fallback;
    }

    public void Dispose() {
        foreach (var raster in rasters) raster.Dispose();
        foreach (var variant in kaguya) variant.Dispose();
    }
}
