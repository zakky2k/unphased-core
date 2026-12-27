// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using Microsoft.ClearScript.JavaScript;
using SkiaSharp;
using J = System.Text.Json.JsonElement;
using System.Text.Json;
using System.Runtime.InteropServices;

// Small Canvas2D adapter for operations actually used by the dock.
sealed class Drawing : IDisposable {
    readonly Dictionary<int, SKBitmap> images = new();
    // Canvas sources stay valid until their next write. In particular the 1024² ring
    // profile is unchanged across front/back projection, shadow clips and playback.
    readonly Dictionary<int, SKImage> snapshots = new();
    void Invalidate(int id) {
        if (snapshots.Remove(id, out var image)) image.Dispose();
    }
    readonly Dictionary<int, SKCanvas> canvases = new();
    readonly SKPath path = new();
    readonly SKTypeface face = SKTypeface.FromFamilyName("Segoe UI");
    readonly SKFont font;
    public Drawing() { font = new(face, 12); }
    public double Measure(string s) => font.MeasureText(s);
    public SKBitmap Get(int id) => images[id];
    public void Drop(int id) {
        Invalidate(id);
        if (canvases.Remove(id, out var c)) c.Dispose();
        if (images.Remove(id, out var b)) b.Dispose();
    }
    SKBitmap Ensure(int id, int w, int h) {
        Invalidate(id);
        if (images.TryGetValue(id, out var bmp) && bmp.Width == w && bmp.Height == h) return bmp;
        Drop(id);
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384) throw new ArgumentOutOfRangeException();
        return images[id] = new SKBitmap(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
    }
    public string Decode(int id, IArrayBufferView bytes) {
        using var img = SKBitmap.Decode(bytes.GetBytes()) ?? throw new InvalidDataException();
        var bmp = Ensure(id, img.Width, img.Height);
        using var canvas = new SKCanvas(bmp);
        canvas.DrawBitmap(img, 0, 0);
        return $"[{img.Width},{img.Height}]";
    }
    public void Pixels(int id, IArrayBufferView data) {
        var bytes = Get(id).Bytes;
        data.WriteBytes(bytes, 0, (ulong)bytes.Length, 0);
    }
    public void Upload(int id, int w, int h, IArrayBufferView data) {
        var bytes = data.GetBytes();
        for (int i = 0; i < bytes.Length; i += 4) {
            int a = bytes[i + 3];
            if (a == 255) continue;
            for (int j = 0; j < 3; j++) bytes[i + j] = (byte)((bytes[i + j] * a + 127) / 255);
        }
        Put(id, w, h, bytes);
    }
    public void Put(int id, int w, int h, byte[] bytes) {
        var b = Ensure(id, w, h);
        if (bytes.Length != b.ByteCount) throw new InvalidDataException();
        Marshal.Copy(bytes, 0, b.GetPixels(), bytes.Length);
        b.NotifyPixelsChanged();
    }
    static SKColor Color(J j) {
        string s = j.GetString()!;
        return SKColor.Parse(s.Length == 9 ? "#" + s[7..] + s[1..7] : s);
    }
    static void Shape(SKPath p, J a) {
        float F(int i) => a[i].GetSingle();
        switch (a[0].GetString()) {
            case "beginPath": p.Reset(); break;
            case "moveTo": p.MoveTo(F(1), F(2)); break;
            case "lineTo": p.LineTo(F(1), F(2)); break;
            case "closePath": p.Close(); break;
            case "rect": p.AddRect(SKRect.Create(F(1), F(2), F(3), F(4))); break;
            case "arc": p.AddCircle(F(1), F(2), F(3)); break;
            case "ellipse":
                using (var oval = new SKPath()) {
                    var rect = new SKRect(-F(3), -F(4), F(3), F(4));
                    if (F(7) - F(6) > 6.28) oval.AddOval(rect);
                    else oval.AddArc(rect, F(6) * 180 / MathF.PI, (F(7) - F(6)) * 180 / MathF.PI);
                    oval.Transform(SKMatrix.CreateRotation(F(5)));
                    p.AddPath(oval, F(1), F(2));
                }
                break;
            default: throw new InvalidDataException(a.ToString());
        }
    }
#if WEBGPU && !PLUGIN_DOCK
    public Gpu? Projector;
#endif
    public void Paint(int id, int w, int h, string json) {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var bmp = Ensure(id, w, h);
        if (!canvases.TryGetValue(id, out var c)) canvases[id] = c = new(bmp);
        using var commands = JsonDocument.Parse(json);
        using var ink = new SKPaint { IsAntialias = true };
        foreach (var a in commands.RootElement.EnumerateArray()) {
            float F(int i) => a[i].GetSingle();
            var op = a[0].GetString()!;
            switch (op) {
                case "clearRect": c.Clear(SKColors.Transparent); break;
                case "save": c.Save(); break;
                case "restore": c.Restore(); break;
                case "transform":
                case "setTransform":
                    var m = new SKMatrix(F(1), F(3), F(5), F(2), F(4), F(6), 0, 0, 1);
                    if (op == "transform") c.Concat(m); else c.SetMatrix(m);
                    break;
                case "clip":
                    if (a[1].ValueKind == JsonValueKind.Null) c.ClipPath(path, antialias: true);
                    else {
                        using var p = new SKPath();
                        foreach (var step in a[1].EnumerateArray()) Shape(p, step);
                        if (a[2].GetBoolean()) p.FillType = SKPathFillType.EvenOdd;
                        c.ClipPath(p, antialias: true);
                    }
                    break;
                case "image":
                    var img = Get(a[2].GetInt32());
                    int k = a.GetArrayLength() == 11 ? 7 : 3;
                    var src = k == 7 ? SKRect.Create(F(3), F(4), F(5), F(6)) : SKRect.Create(img.Width, img.Height);
                    var dst = a.GetArrayLength() == 5 ? SKRect.Create(F(k), F(k + 1), img.Width, img.Height) : SKRect.Create(F(k), F(k + 1), F(k + 2), F(k + 3));
                    using (var paint = new SKPaint()) {
                        var filter = a[1].GetString()!;
                        if (filter.StartsWith("brightness(")) {
                            float v = float.Parse(filter[11..^1], System.Globalization.CultureInfo.InvariantCulture);
                            using var cf = SKColorFilter.CreateColorMatrix([v, 0, 0, 0, 0, 0, v, 0, 0, 0, 0, 0, v, 0, 0, 0, 0, 0, 1, 0]);
                            paint.ColorFilter = cf;
                        }
                        int source = a[2].GetInt32();
                        if (!snapshots.TryGetValue(source, out var picture))
                            snapshots[source] = picture = SKImage.FromBitmap(img);
#if WEBGPU && !PLUGIN_DOCK
                        if (filter.StartsWith("brightness(") && img.Width == 1024 && img.Height == 1024 &&
                            Projector?.Ring(c, picture, img, dst, paint, w, h) == true) break;
#endif
                        c.DrawImage(picture, src, dst, new SKSamplingOptions(SKFilterMode.Linear), paint);
                    }
                    break;
                case "stroke":
                case "fill":
                case "strokeText":
                case "fillText":
                case "fillRect":
                    ink.Reset(); ink.IsAntialias = true;
                    ink.Style = op.StartsWith("stroke") ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
                    ink.StrokeWidth = F(2);
                    if (a[3].GetArrayLength() > 0) {
                        using var dash = SKPathEffect.CreateDash(a[3].Deserialize<float[]>()!, 0);
                        ink.PathEffect = dash;
                    }
                    if (a[1].ValueKind == JsonValueKind.String) ink.Color = Color(a[1]);
                    else {
                        var g = a[1]; var stops = g.GetProperty("stops").EnumerateArray().ToArray();
                        using var gradient = SKShader.CreateRadialGradient(new(g.GetProperty("x").GetSingle(), g.GetProperty("y").GetSingle()), g.GetProperty("r").GetSingle(), stops.Select(s => Color(s[1])).ToArray(), stops.Select(s => s[0].GetSingle()).ToArray(), SKShaderTileMode.Clamp);
                        ink.Shader = gradient;
                    }
                    if (op == "fillRect") c.DrawRect(F(4), F(5), F(6), F(7), ink);
                    else if (op.EndsWith("Text")) c.DrawText(a[4].GetString(), F(5), F(6) + 4, SKTextAlign.Left, font, ink);
                    else c.DrawPath(path, ink);
                    break;
                default: Shape(path, a); break;
            }
        }
        Timings.Paint(start);
    }
    public void Dispose() {
        foreach (var id in images.Keys.ToArray()) Drop(id);
        path.Dispose(); font.Dispose(); face.Dispose();
    }
}
