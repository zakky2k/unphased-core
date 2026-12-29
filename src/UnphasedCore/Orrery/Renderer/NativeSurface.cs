// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using SkiaSharp;

sealed class NativeSurface(bool software) : ISurface {
    readonly Image image = new() { Focusable = true, Stretch = Stretch.Fill };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<double> frames = [];
    WriteableBitmap? bitmap;
    SKBitmap? surface;
    Scene scene = null!;
    bool closed;
    public FrameworkElement View => image;
    public string Destinations { get; init; } = "{}";
    public Action<Exception>? Failed { get; init; }
    public Task Open(string folder, string profile, Action<string> receive) {
        scene = new Scene(folder, software);
        scene.Post = s => image.Dispatcher.BeginInvoke(new Action(() => { if (!closed) receive(s); }));
        scene.Destinations = JsonSerializer.Deserialize<JsonElement>(Destinations).EnumerateObject().Select(p => p.Name).ToHashSet();
        image.MouseLeftButtonDown += (_, e) => { image.Focus(); image.CaptureMouse(); var p = e.GetPosition(image); Input("pointerdown", p.X, p.Y, ""); };
        image.MouseMove += (_, e) => { if (image.IsMouseCaptured) { var p = e.GetPosition(image); Input("pointermove", p.X, p.Y, ""); } };
        image.MouseLeftButtonUp += (_, e) => { var p = e.GetPosition(image); Input("pointerup", p.X, p.Y, ""); image.ReleaseMouseCapture(); };
        image.LostMouseCapture += (_, _) => Input("lostpointercapture", 0, 0, "");
        image.MouseWheel += (_, e) => Input("wheel", 0, -e.Delta, "");
        image.PreviewKeyDown += (_, e) => Input("keydown", 0, 0, e.Key.ToString() switch { "Add" or "OemPlus" => "+", "Subtract" or "OemMinus" => "-", var k => "Arrow" + k });
        scene.Ready();
        CompositionTarget.Rendering += Render;
        return Task.CompletedTask;
    }
    void Input(string name, double x, double y, string key) => scene.Input(name, x, y, key);
    public void Send(string json) => scene.Receive(json);
    void Render(object? sender, EventArgs args) {
        if (closed || image.Parent is not FrameworkElement host) return;
        try { Present(host); }
        catch (Exception e) when (Failed != null) {
            CompositionTarget.Rendering -= Render;
            image.Dispatcher.InvokeAsync(() => { if (!closed) Failed(e); });
        }
    }
    void Present(FrameworkElement host) {
        int w = (int)host.ActualWidth, h = (int)host.ActualHeight;
        if (closed || w <= 0 || h <= 0) return;
        if (surface == null || w != surface.Width || h != surface.Height) {
            surface?.Dispose();
            surface = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            image.Source = bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        }
        else if (!scene.NeedsFrame) return;
        scene.Begin();
        using (var canvas = new SKCanvas(surface)) scene.Draw(canvas, w, h);
        using var filtered = Filter(surface);
        var b = filtered ?? surface;
        bitmap!.WritePixels(new Int32Rect(0, 0, w, h), b.GetPixels(), b.ByteCount, b.RowBytes);
        scene.Publish();
        if (frames.Count < 2048) frames.Add(clock.Elapsed.TotalMilliseconds);
    }
    public Task<string> Frames() {
        var values = JsonSerializer.Serialize(frames);
        frames.Clear();
        return Task.FromResult(values);
    }
    public Task Capture(string path) {
        if (surface == null) throw new InvalidOperationException("No frame has been rendered.");
        using var filtered = Filter(surface);
        using var combined = new SKBitmap(surface.Width, surface.Height);
        using var canvas = new SKCanvas(combined);
        canvas.Clear(new SKColor(11, 17, 28));
        canvas.DrawBitmap(filtered ?? surface, 0, 0);
        using var png = combined.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        png.SaveTo(file);
        return Task.CompletedTask;
    }
    public void Dispose() {
        if (closed) return;
        closed = true;
        CompositionTarget.Rendering -= Render;
        scene?.Dispose();
        surface?.Dispose();
    }
    SKBitmap? Filter(SKBitmap source) {
        if (scene.Scheme is not ("Night" or "Enhanced")) return null;
        float[] matrix = scene.Scheme == "Night" ? [.35f, .75f, .15f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0] :
        [1.512f, -.329f, -.033f, 0, -.075f, -.098f, 1.281f, -.033f, 0, -.075f, -.098f, -.329f, 1.577f, 0, -.075f, 0, 0, 0, 1, 0];
        var dest = new SKBitmap(source.Info);
        using var canvas = new SKCanvas(dest);
        using var filter = SKColorFilter.CreateColorMatrix(matrix);
        using var ink = new SKPaint { ColorFilter = filter };
        canvas.DrawBitmap(source, 0, 0, ink);
        return dest;
    }
}
