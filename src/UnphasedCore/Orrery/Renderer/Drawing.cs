// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Text.Json;
using System.IO;
using SkiaSharp;
using static System.Math;

internal sealed partial class Painter : IDisposable {
    readonly byte[] assets;
    readonly JsonElement offsets, widths;
    readonly string folder;
    readonly Gpu? gpu;
    bool failed;
    public bool Accelerated => gpu != null && !failed;
    public bool Shadows { get; set; } = true;
    public bool Moving { get; set; }
    public double Yaw { get; set; }
    public double Pitch { get; set; }
    public double PixelRatio { get; set; } = 1;
    public long UploadBytes => gpu?.UploadBytes ?? 0;
    public long ReadbackBytes => gpu?.ReadbackBytes ?? 0;
    public int GpuGlobes => gpu?.GpuGlobes ?? 0;
    public int GpuShips => gpu?.GpuShips ?? 0;
    public int CpuGlobes { get; private set; }
    public string Adapter => gpu?.Adapter ?? "";
    public string FallbackReason { get; private set; } = "";

    public Painter(string folder, bool software) {
        this.folder = folder;
        assets = File.ReadAllBytes(Path.Combine(folder, "models.bin"));
        var doc = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder, "catalogue.json")));
        offsets = doc.GetProperty("assets");
        widths = doc.GetProperty("jpegWidths");
        if (software) {
            FallbackReason = "CPU requested";
            return;
        }
        try {
            gpu = new Gpu(assets, offsets);
        }
        catch (Exception e) when (Unavailable(e)) {
            Fail(e);
        }
    }

    static bool Unavailable(Exception e) => e is DllNotFoundException or EntryPointNotFoundException
        or BadImageFormatException or InvalidOperationException or IOException or UnauthorizedAccessException
        or OutOfMemoryException;

    // A failed device cannot be used again. The current paint continues on CPU,
    // preserving the scene and camera. Reopening the dock can try a new device.
    void Fail(Exception e) {
        failed = true;
        FallbackReason = e.GetType().Name + " " + e.Message;
        Console.WriteLine("GPU unavailable: " + FallbackReason);
        gpu?.Dispose();
    }

    public void Dispose() {
        failed = true;
        gpu?.Dispose();
        rings?.Dispose();
        glyphs?.Dispose();
        earth?.Dispose();
        surfaces.Clear();
        materials.Clear();
        sphereNormals.Clear();
    }

    sealed record Map(int Key, int Width, int Height, byte[] Data) {
        public long Last;
    }
    readonly Dictionary<string, Map> surfaces = new();
    readonly Dictionary<int, Map> materials = new();
    const int SurfaceBudget = 64 * 1024 * 1024;

    long stamp, lastFrame;
    int key;

    Map Surface(string name, JsonElement entry) {
        if (!surfaces.TryGetValue(name, out var map)) {
            using var b = SKBitmap.Decode(assets.AsSpan(entry[0].GetInt32(), entry[1].GetInt32())) ?? throw new InvalidDataException(name);
            if (b.Width != widths.GetProperty(name).GetInt32() || b.Height * 2 != b.Width) throw new InvalidDataException(name);
            using var rgba = b.Copy(SKColorType.Rgba8888);
            surfaces[name] = map = new(++key, b.Width, b.Height, rgba.Bytes);
        }
        map.Last = ++stamp;
        return map;
    }

    // Retain every visible texture until the next complete frame to avoid
    // re-decoding two simultaneous close-up bodies on alternate draws.
    public void EndFrame() {
        long bytes = surfaces.Values.Sum(x => (long)x.Data.Length);
        if (bytes > SurfaceBudget) {
            foreach (var pair in surfaces.OrderBy(p => p.Value.Last).ToArray()) {
                if (bytes <= SurfaceBudget || pair.Value.Last > lastFrame) break;
                if (Accelerated) gpu!.Forget(pair.Value.Key);
                surfaces.Remove(pair.Key);
                bytes -= pair.Value.Data.Length;
            }
        }
        lastFrame = stamp;
    }

    static readonly SKSamplingOptions linear = new(SKFilterMode.Linear);
    static void Blit(SKCanvas canvas, SKRect dest, int size, ReadOnlySpan<byte> pixels) {
        using var tile = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
        pixels.CopyTo(tile.GetPixelSpan());
        PaintTile(canvas, dest, tile);
    }

    static void PaintTile(SKCanvas canvas, SKRect dest, SKBitmap tile) {
        tile.NotifyPixelsChanged();
        using var image = SKImage.FromBitmap(tile);
        canvas.DrawImage(image, SKRect.Create(tile.Width, tile.Height), dest, linear);
    }

    static void Locator(SKCanvas c, double x, double y, string name) {
        using var p = new SKPaint { IsAntialias = true, Color = SKColor.Parse(Bodies.Color(name)) };
        c.DrawRect((float)(x - 1), (float)(y - 1), 2, 2, p);
    }

    // Each globe receives four view-space vectors (east/north/prime/light)
    // and a five-element record (delta XYZ, radius, penumbra) per caster.
    // The scene resolves all vectors at the requested time before painting.
    public void Draw(SKCanvas canvas, string name, double x, double y, double radius,
                     double[] angles, double[] shadows, double timeMs) {
        if (radius < 1.3) {
            Locator(canvas, x, y, name);
            return;
        }
        if (angles.Length != 12 || shadows.Length % 5 != 0) throw new InvalidDataException(name);
        if (!Shadows) shadows = [];
        var dest = SKRect.Create((float)(x - radius), (float)(y - radius), (float)(radius * 2), (float)(radius * 2));
        double diameter = radius * 2 * Min(PixelRatio, 2);
        if (Bodies.Layer(name) == "voyager") {
            if (radius >= 11 && Accelerated) {
                string family = name switch {
                    "Voyager 1" or "Voyager 2" => "Voyager",
                    "Pioneer 10" or "Pioneer 11" => "Pioneer",
                    _ => name
                };
                int size = (int)Clamp(Ceiling(diameter), 32, Moving ? 192 : 512);
                try {
                    Blit(canvas, dest, size, gpu!.Ship(family, size, angles));
                    return;
                }
                catch (Exception e) when (Unavailable(e)) {
                    Fail(e);
                }
            }
            // The software path uses the same locator as a distant spacecraft.
            Locator(canvas, x, y, name);
            return;
        }
        if (name == "Saturn") Ring(canvas, x, y, radius, angles, false);
        PaintGlobe(canvas, dest, name, radius, diameter, angles, shadows);
        if (name == "Saturn") Ring(canvas, x, y, radius, angles, true);
    }

    void PaintGlobe(SKCanvas canvas, SKRect dest, string name, double radius, double diameter,
                    double[] angles, double[] shadows) {
        var shape = Shape(name);
        bool original = offsets.TryGetProperty(name, out var offset);
        var map = original ? Surface(name, offset) : Illustrate(Bodies.Layer(name) switch {
            "comet" => 2,
            "belt" => 0,
            _ => 1
        });
        // globe.wgsl supports textured spheres with up to four eclipse casters.
        if (Accelerated && original && shape.Item1 == 0 && radius >= 8 && shadows.Length <= 20) {
            int size = (int)Min(768, Ceiling(diameter));
            try {
                var pixels = gpu!.Sphere(map.Key, size, map.Width, map.Height, map.Data, angles, shadows, name == "Sun");
                Blit(canvas, dest, size, pixels);
                return;
            }
            catch (Exception e) when (Unavailable(e)) {
                Fail(e);
            }
        }
        int resolution = 32;
        while (resolution < Min(diameter, Moving ? 128 : 512)) resolution *= 2;
        using var tile = new SKBitmap(resolution, resolution, SKColorType.Rgba8888, SKAlphaType.Premul);
        Shade(name, map, angles, shadows, shape, !original, resolution, tile.GetPixelSpan());
        PaintTile(canvas, dest, tile);
        CpuGlobes++;
    }

    SKImage? glyphs, earth, rings;
    static SKImage DecodeGlyph(string path) {
        using var img = SKBitmap.Decode(File.ReadAllBytes(path)) ?? throw new InvalidDataException(path);
        using var rgba = new SKBitmap(img.Width, img.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(rgba);
        canvas.DrawBitmap(img, 0, 0);
        return SKImage.FromBitmap(rgba);
    }

    public void Glyph(SKCanvas canvas, string name, double x, double y, double radius) {
        if (radius < 1.3) { Locator(canvas, x, y, name); return; }
        var src = name switch {
            "Earth" => SKRect.Create(28, 138, 355, 362),
            "Sun" => SKRect.Create(9, 76, 247, 247),
            "Moon" => SKRect.Create(269, 84, 229, 228),
            "Mercury" => SKRect.Create(516, 84, 220, 227),
            "Venus" => SKRect.Create(755, 84, 225, 228),
            "Mars" => SKRect.Create(1005, 83, 235, 232),
            "Jupiter" => SKRect.Create(11, 380, 242, 244),
            "Saturn" => SKRect.Create(256, 409, 254, 174),
            "Uranus" => SKRect.Create(511, 382, 231, 235),
            "Neptune" => SKRect.Create(753, 383, 224, 235),
            _ => default
        };
        if (src.Width == 0) {
            using var ink = new SKPaint { Color = SKColor.Parse(Bodies.Color(name)), IsAntialias = true };
            using var filled = new SKPath();
            filled.AddCircle((float)x, (float)y, (float)radius);
            canvas.DrawPath(filled, ink);
            return;
        }
        if (name == "Earth") {
            earth ??= DecodeGlyph(Path.Combine(folder, "earth-blue-marble.jpg"));
            using var clip = new SKPath();
            clip.AddCircle((float)x, (float)y, (float)radius);
            using var holder = new SKAutoCanvasRestore(canvas, true);
            canvas.ClipPath(clip, antialias: true);
            canvas.DrawImage(earth, src, SKRect.Create((float)(x - radius), (float)(y - radius), (float)(radius * 2), (float)(radius * 2)), linear);
            return;
        }
        glyphs ??= DecodeGlyph(Path.Combine(folder, "glyphs.png"));
        double scale = radius / (name == "Saturn" ? src.Height : Max(src.Width, src.Height)), w = src.Width * scale, h = src.Height * scale;
        canvas.DrawImage(glyphs, src, SKRect.Create((float)(x - w), (float)(y - h), (float)(w * 2), (float)(h * 2)), linear);
    }
}
