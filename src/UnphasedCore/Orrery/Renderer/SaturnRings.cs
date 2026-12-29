// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using SkiaSharp;
using static System.Math;

internal sealed partial class Painter {
    const double Outer = 140270d / 58232, Inner = 66900d / 58232;

    // RGBA profile resampled from the Solar System Scope 2K Saturn Ring map (CC BY 4.0).
    // https://play.solarsystemscope.com/textures/ · https://creativecommons.org/licenses/by/4.0/
    static byte[] ReadProfile() {
        using var stream = typeof(Painter).Assembly.GetManifestResourceStream("Unphased.Orrery.SaturnRingProfile")
            ?? throw new InvalidDataException("Missing Saturn ring profile.");
        if (stream.Length == 0 || stream.Length % 4 != 0) throw new InvalidDataException("Invalid Saturn ring RGBA data.");
        var data = new byte[checked((int)stream.Length)];
        stream.ReadExactly(data);
        return data;
    }

    static SKImage RingImage() {
        var profile = ReadProfile();
        const int W = 1024;
        using var tile = new SKBitmap(W, W, SKColorType.Rgba8888, SKAlphaType.Premul);
        var pixels = tile.GetPixelSpan();
        pixels.Clear();
        for (int i = 0; i < W * W; i++) {
            double x = (i % W + .5) / W * 2 - 1, y = (i / W + .5) / W * 2 - 1;
            double r = Sqrt(x * x + y * y) * Outer;
            if (r < Inner || r >= Outer) continue;
            int k = 4 * (int)((r - Inner) / (Outer - Inner) * (profile.Length / 4));
            double km = r * 58232;
            bool division = km is >= 117500 and <= 122050 or >= 133400 and <= 133750;
            int alpha = pixels[4 * i + 3] = Byte(profile[k + 3] * (division ? .11 : 1));
            for (int j = 0; j < 3; j++) pixels[4 * i + j] = (byte)((Byte(profile[k + j] * 1.28) * alpha + 127) / 255);
        }
        tile.NotifyPixelsChanged();
        return SKImage.FromBitmap(tile);
    }

    void Ring(SKCanvas c, double x, double y, double radius, double[] t, bool front) {
        // Reconstruct the scene's orbital axes from transformed Saturn east, pole and prime.
        double a = Sin(.47) * Sin(.2), b = -Sin(.47) * Cos(.2), d = Cos(.47), norm = Sqrt(b * b + d * d);
        double Axis(double u, double v, double w, int i) {
            double e = (v * d - w * b) / norm;
            double p = u * norm - (v * b + w * d) * a / norm;
            return t[i] * e + t[6 + i] * p;
        }
        double A(int i) => Axis(Cos(.2), Sin(.2), 0, i);
        double B(int i) => Axis(-Cos(.47) * Sin(.2), Cos(.47) * Cos(.2), Sin(.47), i);
        double ax = A(0), ay = A(1), az = A(2), bx = B(0), by = B(1), bz = B(2);
        double depth = Sqrt(az * az + bz * bz);
        if (depth < 1e-8 && front) return;
        double sun = t[3] * t[9] + t[4] * t[10] + t[5] * t[11];
        float brightness = (float)((sun * (ax * by - ay * bx) >= 0 ? .96 : .67) + .23 * Sqrt(Abs(sun)));
        float r = (float)Outer;
        var dest = new SKRect(-r, -r, r, r);
        rings ??= RingImage();
        void Paint(float v) {
            using var paint = new SKPaint();
            using var filter = SKColorFilter.CreateColorMatrix([v, 0, 0, 0, 0, 0, v, 0, 0, 0, 0, 0, v, 0, 0, 0, 0, 0, 1, 0]);
            paint.ColorFilter = filter;
            c.DrawImage(rings, SKRect.Create(1024, 1024), dest, linear, paint);
        }
        using var holder = new SKAutoCanvasRestore(c, true);
        var matrix = new SKMatrix((float)(radius * ax), (float)(radius * bx), (float)x, (float)(-radius * ay), (float)(-radius * by), (float)y, 0, 0, 1);
        c.Concat(in matrix);
        if (depth >= 1e-8) {
            double nx = (front ? 1 : -1) * az / depth * Outer, ny = (front ? 1 : -1) * bz / depth * Outer;
            using var clip = new SKPath();
            clip.MoveTo((float)-ny, (float)nx);
            clip.LineTo((float)ny, (float)-nx);
            clip.LineTo((float)(ny + nx), (float)(-nx + ny));
            clip.LineTo((float)(-ny + nx), (float)(nx + ny));
            clip.Close();
            c.ClipPath(clip, antialias: true);
        }
        using var illumination = new SKPath { FillType = SKPathFillType.EvenOdd };
        illumination.AddRect(dest);
        if (Shadows && Abs(sun) < .99) {
            double dir = Atan2(bx * t[9] + by * t[10] + bz * t[11], ax * t[9] + ay * t[10] + az * t[11]);
            using var shadow = new SKPath();
            float major = (float)(1 / Max(.02, Abs(sun)));
            shadow.AddArc(new SKRect(-major, -1, major, 1), 90, 180);
            var rotation = SKMatrix.CreateRotation((float)dir);
            shadow.Transform(in rotation);
            shadow.Close();
            c.Save();
            c.ClipPath(shadow, antialias: true);
            Paint(.23f);
            c.Restore();
            illumination.AddPath(shadow);
        }
        c.ClipPath(illumination, antialias: true);
        Paint(brightness);
    }
}
