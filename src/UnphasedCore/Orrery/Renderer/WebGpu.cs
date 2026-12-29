// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Numerics;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

sealed partial class Gpu : IDisposable {
    const string Lib = "atlas_gpu";
    [DllImport(Lib)] static extern nint openGpu(int lowPower, string globe, string ship, StringBuilder name);
    [DllImport(Lib)] static extern void closeGpu(nint ctx);
    [DllImport(Lib)] static extern nint uploadGpu(nint ctx, int w, int h, byte[] rgba);
    [DllImport(Lib)] static extern void releaseGpu(nint view);
    [DllImport(Lib)] static extern nint meshGpu(nint ctx, int kind, nint tex, nint normal, int count, float[]? data);
    [DllImport(Lib)] static extern void freeGpu(nint mesh);
    [DllImport(Lib)] static extern int beginGpu(nint ctx, int size, int ship);
    [DllImport(Lib)] static extern void drawGpu(nint ctx, nint mesh, float[] parameters);
    [DllImport(Lib)] static extern int readGpu(nint ctx, int size, [Out] byte[] pixels);

    // Successful RGBA transfers only, before spacecraft downsampling.
    public long UploadBytes { get; private set; }
    public long ReadbackBytes { get; private set; }
    public string Adapter { get; }
    public int GpuGlobes { get; private set; }
    public int GpuShips { get; private set; }
    byte[] readback = [], averaged = [];
    nint ctx;
    readonly byte[] assets;
    readonly JsonElement offsets;
    readonly Dictionary<int, nint> globes = new();
    readonly List<nint> maps = new();
    readonly List<nint> meshes = new();

    public Gpu(byte[] models, JsonElement assetsTable) {
        assets = models;
        offsets = assetsTable;
        var name = new StringBuilder(256);
        string Shader(string key) => File.ReadAllText(Path.Combine(Path.GetDirectoryName(typeof(Gpu).Assembly.Location)!, key + ".wgsl"));
        int lowPower = Environment.GetEnvironmentVariable("ORRERY_LOW_POWER") == "1" ? 1 : 0;
        long start = Stopwatch.GetTimestamp();
#if PLUGIN_DOCK
        Zakfo.Unphased.Core.WindowsGpuRuntime.Require(Path.GetDirectoryName(typeof(Gpu).Assembly.Location), Lib + ".dll");
#endif
        ctx = openGpu(lowPower, Shader("globe"), Shader("ship"), name);
        if (ctx == 0) throw new InvalidOperationException("WebGPU adapter or pipeline unavailable");
        try {
            Adapter = name.ToString();
            Texture(1, 1, [255, 255, 255, 255]);
            Console.WriteLine($"WebGPU {name} pipelines {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms");
        }
        catch {
            Dispose();
            throw;
        }
    }

    nint Mesh(int kind, nint tex, nint normal, int count, float[]? data) {
        var mesh = meshGpu(ctx, kind, tex, normal, count, data);
        return mesh != 0 ? mesh : throw new OutOfMemoryException();
    }

    public void Forget(int key) {
        if (globes.Remove(key, out var m)) freeGpu(m);
    }

    void Ensure(int key, int w, int h, byte[] buf) {
        if (globes.ContainsKey(key)) return;
        globes.EnsureCapacity(globes.Count + 1);
        var tex = Upload(w, h, buf);
        try { globes.Add(key, Mesh(0, tex, 0, 3, null)); }
        finally { releaseGpu(tex); }
    }

    nint Upload(int w, int h, byte[] pixels) {
        if (w <= 0 || h <= 0 || pixels.Length != checked(w * h * 4)) throw new InvalidDataException();
        var ptr = uploadGpu(ctx, w, h, pixels);
        if (ptr == 0) throw new InvalidOperationException("GPU upload failed");
        UploadBytes += pixels.Length;
        return ptr;
    }

    int Texture(int w, int h, byte[] pixels) {
        maps.EnsureCapacity(maps.Count + 1);
        maps.Add(Upload(w, h, pixels));
        return maps.Count - 1;
    }

    static void Set(float[] p, int i, Vector3 v) {
        p[i] = v.X; p[i + 1] = v.Y; p[i + 2] = v.Z;
    }

    void Begin(int width, int ship) {
        if (beginGpu(ctx, width, ship) == 0) throw new InvalidOperationException($"WebGPU target unavailable ({width})");
    }

    // Match the ten vec4 slots in globe.wgsl. The readback is valid
    // through the current draw only and is copied into Skia immediately.
    public ReadOnlySpan<byte> Sphere(int key, int size, int w, int h, byte[] pixels, double[] angles, double[] shadows, bool emissive) {
        Ensure(key, w, h, pixels);
        var p = new float[40];
        for (int i = 0; i < 12; i++) p[i + i / 3] = (float)angles[i];
        if (shadows.Length % 5 != 0 || shadows.Length > 20) throw new InvalidDataException();
        for (int i = 0; i < shadows.Length / 5; i++) {
            for (int j = 0; j < 4; j++) p[16 + 4 * i + j] = (float)shadows[i * 5 + j];
            p[32 + i] = (float)shadows[5 * i + 4];
        }
        p[36] = emissive ? 1 : 0;
        p[37] = shadows.Length / 5;
        Begin(size, 0);
        drawGpu(ctx, globes[key], p);
        var data = Read(size, 1);
        GpuGlobes++;
        return data;
    }

    public ReadOnlySpan<byte> Ship(string name, int size, double[] angles) {
        if (!models.TryGetValue(name, out var model)) models[name] = model = Load(name);
        Vector3 Dir(int k) => new((float)angles[k], (float)angles[k + 2], -(float)angles[k + 1]);
        var eye = Dir(0);
        var right = Vector3.Normalize(Vector3.Cross(Math.Abs(eye.Y) > .9999 ? Vector3.UnitZ : Vector3.UnitY, eye));
        int factor = size <= 256 ? 4 : 2;
        Begin(size * factor, 1);
        var p = new float[40];
        Set(p, 0, model.Center);
        p[3] = model.Radius;
        Set(p, 4, right);
        Set(p, 8, Vector3.Cross(eye, right));
        Set(p, 12, eye);
        Set(p, 16, Dir(9));
        foreach (var part in model.Parts) {
            Set(p, 20, part.Tint);
            p[24] = part.Metal;
            p[25] = part.Roughness;
            p[26] = part.NormalScale;
            p[27] = part.Normal != 0 ? 1 : 0;
            drawGpu(ctx, meshes[part.MeshIndex], p);
        }
        var data = Read(size, factor);
        GpuShips++;
        return data;
    }

    ReadOnlySpan<byte> Read(int size, int factor) {
        int width = size * factor;
        int length = width * width * 4;
        if (readback.Length < length) readback = new byte[length];
        var pixels = readback;
        if (readGpu(ctx, width, pixels) == 0) throw new InvalidOperationException("WebGPU readback failed");
        ReadbackBytes += length;
        if (factor == 1) return pixels.AsSpan(0, length);
        int outputLength = size * size * 4;
        if (averaged.Length < outputLength) averaged = new byte[outputLength];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                for (int c = 0; c < 4; c++) {
                    int sum = 0;
                    for (int dy = 0; dy < factor; dy++)
                        for (int dx = 0; dx < factor; dx++)
                            sum += pixels[((y * factor + dy) * width + x * factor + dx) * 4 + c];
                    averaged[(y * size + x) * 4 + c] = (byte)(sum / (factor * factor));
                }
        return averaged.AsSpan(0, outputLength);
    }

    public void Dispose() {
        if (ctx == 0) return;
        foreach (var mesh in globes.Values) freeGpu(mesh);
        foreach (var mesh in meshes) freeGpu(mesh);
        foreach (var map in maps) releaseGpu(map);
        closeGpu(ctx);
        ctx = 0;
        globes.Clear();
        models.Clear();
        meshes.Clear();
        maps.Clear();
        readback = [];
        averaged = [];
    }
}
