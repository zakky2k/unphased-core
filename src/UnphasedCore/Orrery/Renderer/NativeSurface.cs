// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
global using System.IO;
using Microsoft.ClearScript;
using Microsoft.ClearScript.V8;
using Microsoft.ClearScript.JavaScript;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using SkiaSharp;

sealed class NativeSurface(bool software) : ISurface {
    readonly V8ScriptEngine js = new() { AllowReflection = false };
    readonly Drawing draw = new();
    readonly Image view = new() { Focusable = true, Stretch = Stretch.Fill };
    readonly Stopwatch clock = Stopwatch.StartNew();
    WriteableBitmap? bitmap;
    Gpu? gpu;
    int main;
    bool closed;
    public FrameworkElement View => view;
    public string Destinations { get; init; } = "{}";
    public Action<Exception>? Failed { get; init; }
    public Task Open(string folder, string profile, Action<string> receive) {
        var files = new Dictionary<string, byte[]>();
        foreach (string name in new[] { "glyphs.png", "earth-blue-marble.jpg", "models.bin" })
            files[name] = File.ReadAllBytes(Path.Combine(folder, name));
        using (var raw = File.OpenRead(Path.Combine(folder, "states.bin")))
        using (var zip = new GZipStream(raw, CompressionMode.Decompress))
        using (var decompressed = new MemoryStream()) {
            zip.CopyTo(decompressed);
            files["states.bin"] = decompressed.ToArray();
        }
        var catalogue = File.ReadAllText(Path.Combine(folder, "catalogue.json"));
        js.Script.catalogueText = catalogue;
        js.Script.lengthOf = new Func<string, int>(key => files[key].Length);
        js.Script.readBytes = new Action<string, IArrayBufferView>((key, buf) => {
            var bytes = files[key];
            buf.WriteBytes(bytes, 0, (ulong)bytes.Length, 0);
            files.Remove(key);
        });
        js.Script.outbox = new Action<string>(s => view.Dispatcher.BeginInvoke(new Action(() => { if (!closed) receive(s); })));
        js.Script.fail = new Action<string>(s => {
            if (Failed == null) Console.Error.WriteLine(s);
            else view.Dispatcher.InvokeAsync(() => { if (!closed) Failed(new InvalidOperationException(s)); });
        });
        js.Script.clockMs = new Func<double>(() => clock.Elapsed.TotalMilliseconds);
        js.Script.decode64 = new Func<string, string>(s => Encoding.Latin1.GetString(Convert.FromBase64String(s)));
        js.Script.encode64 = new Func<string, string>(s => Convert.ToBase64String(Encoding.Latin1.GetBytes(s)));
        js.Script.measure = new Func<string, double>(draw.Measure);
        js.Script.paint = new Action<int, int, int, string>(draw.Paint);
        js.Script.decodeImage = new Func<int, IArrayBufferView, string>(draw.Decode);
        js.Script.drop = new Action<int>(draw.Drop);
        js.Script.pixels = new Action<int, IArrayBufferView>(draw.Pixels);
        js.Script.upload = new Action<int, int, int, IArrayBufferView>(draw.Upload);
        if (!software) {
            try { gpu = new Gpu(folder, draw, files["models.bin"], catalogue); }
            catch (Exception e) { Console.WriteLine("GPU unavailable: " + e.Message); }
        }
        js.Script.accelerated = gpu != null;
        gpu?.Register(js);
        js.Execute(File.ReadAllText(Path.Combine(Path.GetDirectoryName(typeof(NativeSurface).Assembly.Location)!, "adapter.js")));
        js.Execute("window.atlasViewers = " + Destinations + ";");
#if !PLUGIN_DOCK
        js.Execute(ISurface.Meter);
#endif
        main = Convert.ToInt32(js.Evaluate("main.id"));
        js.Execute(File.ReadAllText(Path.Combine(folder, "saturn-ring-profile.js")));
        js.Execute(File.ReadAllText(Path.Combine(folder, "scene.js")));
        view.MouseLeftButtonDown += (_, e) => { view.Focus(); view.CaptureMouse(); var p = e.GetPosition(view); js.Invoke("input", "pointerdown", p.X, p.Y, ""); };
        view.MouseMove += (_, e) => { if (view.IsMouseCaptured) { var p = e.GetPosition(view); js.Invoke("input", "pointermove", p.X, p.Y, ""); } };
        view.MouseLeftButtonUp += (_, e) => { var p = e.GetPosition(view); js.Invoke("input", "pointerup", p.X, p.Y, ""); view.ReleaseMouseCapture(); };
        view.LostMouseCapture += (_, _) => js.Invoke("input", "lostpointercapture", 0, 0, "");
        view.MouseWheel += (_, e) => js.Invoke("input", "wheel", 0, -e.Delta, "");
        view.PreviewKeyDown += (_, e) => js.Invoke("input", "keydown", 0, 0, e.Key.ToString() switch {
            "Add" or "OemPlus" => "+",
            "Subtract" or "OemMinus" => "-",
            var k => "Arrow" + k
        });
        CompositionTarget.Rendering += Render;
        return Task.CompletedTask;
    }
    void Render(object? sender, EventArgs args) {
        if (closed || view.Parent is not FrameworkElement host) return;
        try { Present(host); }
        catch (Exception error) when (Failed != null) {
            CompositionTarget.Rendering -= Render;
            view.Dispatcher.InvokeAsync(() => { if (!closed) Failed(error); });
        }
    }
    void Present(FrameworkElement host) {
        int w = (int)host.ActualWidth, h = (int)host.ActualHeight;
        if (w <= 0 || h <= 0 || closed || !(bool)js.Invoke("tick", w, h)) return;
        if (bitmap == null || bitmap.PixelWidth != w || bitmap.PixelHeight != h)
            view.Source = bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        var b = draw.Get(main);
        using var filtered = Filter(b);
        b = filtered ?? b;
        var start = Stopwatch.GetTimestamp();
        bitmap.Lock();
        try {
            using var pixmap = b.PeekPixels(); if (!pixmap.ReadPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), bitmap.BackBuffer, bitmap.BackBufferStride, 0, 0)) throw new InvalidDataException();
            bitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
        }
        finally { bitmap.Unlock(); Timings.Copy(start); }
    }
    public Task<string> Frames() => Task.FromResult((string)js.Evaluate("JSON.stringify(" + ISurface.Take + ")"));
    public void Send(string json) => js.Invoke("send", json);
    SKBitmap? Filter(SKBitmap source) {
        var style = (string)js.Evaluate("main.style.filter ?? 'none'");
        if (style == "none") return null;
        float[] matrix = style == "url(#night)" ? [.35f, .75f, .15f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0] :
            [1.512f, -.329f, -.033f, 0, -.075f, -.098f, 1.281f, -.033f, 0, -.075f, -.098f, -.329f, 1.577f, 0, -.075f, 0, 0, 0, 1, 0];
        var dest = new SKBitmap(source.Info);
        using var canvas = new SKCanvas(dest);
        using var filter = SKColorFilter.CreateColorMatrix(matrix);
        using var ink = new SKPaint { ColorFilter = filter };
        canvas.DrawBitmap(source, 0, 0, ink);
        return dest;
    }
    public Task Capture(string path) {
        using var file = File.Create(path);
        using var combined = new SKBitmap(draw.Get(main).Width, draw.Get(main).Height); using var canvas = new SKCanvas(combined); canvas.Clear(new SKColor(11, 17, 28)); using var filtered = Filter(draw.Get(main)); canvas.DrawBitmap(filtered ?? draw.Get(main), 0, 0); using var png = combined.Encode(SKEncodedImageFormat.Png, 100);
        png.SaveTo(file);
        return Task.CompletedTask;
    }
    public void Dispose() {
        if (closed) return;
        closed = true;
        CompositionTarget.Rendering -= Render;
        Timings.Report();
        gpu?.Dispose();
        js.Dispose(); draw.Dispose();
    }
}
