// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Numerics;
using SkiaSharp;
using static System.Math;

internal sealed partial class Painter {
    static (double, double) Shape(string name) => name switch {
        "Phobos" => (.23, .08),
        "Deimos" => (.18, .07),
        "Vesta" => (.18, .05),
        "Pallas" => (.13, .06),
        "Hygiea" => (.08, .04),
        "Haumea" => (.34, .02),
        "Halley’s Comet" => (.40, .15),
        "Encke" => (.22, .09),
        "Hale–Bopp" => (.17, .11),
        _ => (0, 0)
    };
    static byte Byte(double n) => (byte)Round(Clamp(n, 0, 255), MidpointRounding.ToEven);

    // Match the shared scene's Float32 sphere buffer exactly. The five
    // power-of-two sizes are reused across every body and camera position.
    readonly Dictionary<int, Vector3[]> sphereNormals = new();
    Vector3[] Normals(int size) {
        if (sphereNormals.TryGetValue(size, out var normals)) return normals;
        normals = new Vector3[size * size];
        for (int i = 0; i < normals.Length; i++) {
            double x = 2 * (i % size + .5) / size - 1, y = 1 - 2 * (i / size + .5) / size;
            double z2 = 1 - x * x - y * y;
            normals[i] = new((float)x, (float)y, z2 > 0 ? (float)Sqrt(z2) : -1);
        }
        return sphereNormals[size] = normals;
    }

    void Shade(string name, Map m, double[] a, double[] shadows, (double, double) shape, bool material, int size, Span<byte> rendered) {
        var tint = name switch {
            "Halley’s Comet" => new SKColor(118, 101, 88),
            "Encke" => new SKColor(145, 127, 106),
            "Hale–Bopp" => new SKColor(132, 122, 112),
            _ => SKColor.Parse(Bodies.Color(name))
        };
        double phase = material ? name.Sum(c => (int)c) % 97 / 97.0 : 0;
        int w = m.Width, h = m.Height;
        byte[] pixels = m.Data;
        var normals = Normals(size);
        bool emissive = name == "Sun";
        rendered.Clear();
        for (int i = 0; i < normals.Length; i++) {
            double x = normals[i].X, y = normals[i].Y, z = normals[i].Z;
            if (z < 0) continue;
            if (shape.Item1 != 0) {
                double angle = Atan2(y, x) - Yaw * .5 + phase * Tau;
                double edge = 1 - shape.Item1 * Pow(Sin(angle), 2) - shape.Item2 * (.5 + .5 * Sin(3 * angle + Pitch));
                x /= edge;
                y /= edge;
                double zz = 1 - x * x - y * y;
                if (zz < 0) continue;
                z = Sqrt(zz);
            }
            double Dot(int k) => x * a[k] + y * a[k + 1] + z * a[k + 2];
            double sun = Max(0, Dot(9));
            for (int j = 0; j < shadows.Length; j += 5) {
                double dx = shadows[j] - x, dy = shadows[j + 1] - y, dz = shadows[j + 2] - z;
                double along = dx * a[9] + dy * a[10] + dz * a[11];
                if (along <= 0) continue;
                double lateral = Sqrt(Max(0, dx * dx + dy * dy + dz * dz - along * along));
                sun *= Clamp((lateral - shadows[j + 3] + shadows[j + 4]) / (2 * shadows[j + 4]), 0, 1);
            }
            double brightness = emissive ? 1 : .19 + .81 * sun;
            double u = (.5 + Atan2(Dot(0), Dot(6)) / Tau + phase) % 1 * w;
            double v = (.5 - Asin(Clamp(Dot(3), -1, 1)) / PI) * (h - 1);
            int col = (int)Floor(u), row = (int)Floor(v);
            int left = col % w, right = (col + 1) % w, top = row * w, bottom = Min(h - 1, row + 1) * w;
            double du = u - col, dv = v - row;
            for (int c = 0; c < 3; c++) {
                double p = pixels[(top + left) * 4 + c] * (1 - du) + pixels[(top + right) * 4 + c] * du;
                double q = pixels[(bottom + left) * 4 + c] * (1 - du) + pixels[(bottom + right) * 4 + c] * du;
                double value = p * (1 - dv) + q * dv;
                if (material) value = (c == 0 ? tint.Red : c == 1 ? tint.Green : tint.Blue) * value / 165;
                rendered[i * 4 + c] = Byte(value * brightness);
            }
            rendered[i * 4 + 3] = 255;
        }
    }

    // Use the same seeded terrain and crater layers as the browser for
    // bodies without packaged imagery. Kind 0 = rock, 1 = ice, 2 = comet.
    Map Illustrate(int kind) {
        if (materials.TryGetValue(kind, out var map)) return map;
        uint seed = (uint)(42 + kind * 317);
        double Random() => (seed = unchecked(seed * 1664525u + 1013904223u)) / 4294967296.0;
        var levels = new[] { (8, 100), (24, 66), (64, 45) }.Select(p =>
            (p.Item1, p.Item2, Enumerable.Range(0, p.Item1 * (p.Item1 / 2 + 1)).Select(_ => (float)Random()).ToArray())).ToArray();
        const int W = 512, H = 256;
        using var tile = new SKBitmap(W, H, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bytes = tile.GetPixelSpan();
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) {
            double value = 158;
            foreach (var (w, strength, data) in levels) {
                double u = (double)x / W * w, v = (double)y / H * (w / 2);
                int col = (int)u, row = (int)v, next = (col + 1) % w;
                double fx = u - col, fy = v - row;
                double top = data[row * w + col] * (1 - fx) + data[row * w + next] * fx;
                double bottom = data[(row + 1) * w + col] * (1 - fx) + data[(row + 1) * w + next] * fx;
                value += (top * (1 - fy) + bottom * fy - .5) * strength;
            }
            value += (Random() - .5) * (kind == 2 ? 28 : 17);
            int ix = (y * W + x) * 4;
            bytes[ix] = bytes[ix + 1] = bytes[ix + 2] = Byte(value);
            bytes[ix + 3] = 255;
        }
        tile.NotifyPixelsChanged();
        using var canvas = new SKCanvas(tile);
        using var paint = new SKPaint { IsAntialias = true };
        for (int i = 0; i < 68; i++) {
            double x = Random() * W, y = 15 + Random() * (H - 30), r = 2 + Pow(Random(), 2) * (kind == 2 ? 25 : 17);
            for (int shift = -W; shift <= W; shift += W) {
                using var gradient = SKShader.CreateRadialGradient(new((float)(x + shift), (float)y), (float)r,
                    [new(36, 26, 23, 102), new(33, 28, 23, 80), new(232, 216, 197, 64), new(232, 216, 197, 0)],
                    [0, .7f, .84f, 1], SKShaderTileMode.Clamp);
                paint.Shader = gradient;
                canvas.DrawRect((float)(x + shift - r), (float)(y - r), (float)(2 * r), (float)(2 * r), paint);
            }
        }
        return materials[kind] = new(-kind - 1, W, H, tile.Bytes);
    }
}
