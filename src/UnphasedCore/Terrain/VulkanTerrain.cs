// MPL-2.0
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace Zakfo.Unphased.Core;

/// <summary>One serialised Windows Vulkan session per immutable grid revision.</summary>
public sealed class VulkanTerrain : IDisposable
{
    private const string Library = "UnphasedTerrain.dll";
    private const DllImportSearchPath Search = DllImportSearchPath.AssemblyDirectory |
        DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32;
    private sealed class Device : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Device() : base(true) { }
        protected override bool ReleaseHandle() { closeTerrain(handle); return true; }
    }

    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern uint terrainVersion();
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern Device openTerrain(int integrated, int lunar, nuint bytes,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string code, [Out] byte[] name);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern void closeTerrain(nint device);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static unsafe extern int uploadTerrain(Device device, int slot, void* data, nuint bytes);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern int renderTerrain(Device device, int count, float[] scene,
        [Out] byte[] pixels, nuint countPerFrame, int slopes);

    private readonly Device device;
    private readonly bool lunar, overview;
    private readonly (int Width, int Height)[] grids = new (int, int)[3];
    private readonly object gate = new();
    private ulong remaining;
    public string Adapter { get; }

    private static string Shader(string name)
    {
        using var stream = typeof(VulkanTerrain).Assembly.GetManifestResourceStream($"Terrain.{name}.wgsl")
            ?? throw new InvalidDataException($"Missing {name} shader.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private VulkanTerrain(ulong bytes, bool lunar, bool overview, ulong? available)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new NotSupportedException("The terrain bridge requires Windows x64.");
        if (bytes == 0 || bytes > (512UL << 20) || bytes + (128UL << 20) > (available ?? ulong.MaxValue))
            throw new OutOfMemoryException("Terrain exceeds the selected upload budget.");
        this.lunar = lunar;
        this.overview = overview;
        remaining = bytes;
        var name = new byte[256];
        string shader = Shader("Shadow") + "\n" + Shader(lunar ? "Lunar" : "Planet");
        // Only qualification builds expose adapter selection. Never silently substitute software.
        int integrated = Environment.GetEnvironmentVariable("UNPHASED_TERRAIN_ADAPTER") == "integrated" ? 1 : 0;
        try {
            if (terrainVersion() != 1) throw new NotSupportedException("Terrain bridge version mismatch.");
            device = openTerrain(integrated, lunar ? 1 : 0, (nuint)bytes, shader, name);
        } catch (BadImageFormatException e) {
            throw new NotSupportedException("Invalid terrain runtime.", e);
        }
        if (device.IsInvalid) {
            device.Dispose();
            throw new NotSupportedException("No eligible Vulkan device with sufficient memory.");
        }
        Adapter = "Vulkan " + Encoding.UTF8.GetString(name).TrimEnd('\0');
    }

    public static VulkanTerrain OpenPlanet(ulong bytes) => new(bytes, false, true, null);
    public static VulkanTerrain OpenMoon(ulong bytes, bool floatOverview, ulong? availableLimit = null)
        => new(bytes, true, floatOverview, availableLimit);

    public void UploadOverview(ReadOnlySpan<float> data, int width, int height, int slot = 0)
    {
        if (!overview || (uint)slot > (lunar ? 0u : 1u)) throw new ArgumentException("Unexpected float grid.");
        UploadGrid(slot, MemoryMarshal.AsBytes(data), width, height, 4);
    }

    public void Upload(int slot, byte[] packed, int width, int height)
    {
        if (!lunar || (uint)slot > 2 || (slot == 0 && overview) || width % 2 != 0)
            throw new ArgumentException("Unexpected packed height grid.");
        UploadGrid(slot, packed, width, height, 2);
    }

    private unsafe void UploadGrid(int slot, ReadOnlySpan<byte> data, int width, int height, int sampleSize)
    {
        if (width < 2 || height < 2 || (long)width * height * sampleSize != data.Length)
            throw new ArgumentException("Invalid terrain dimensions.");
        lock (gate) {
            if (grids[slot] != default || (ulong)data.Length > remaining)
                throw new InvalidOperationException("Grid replacement requires a new terrain session.");
            fixed (byte* ptr = data)
                if (uploadTerrain(device, slot, ptr, (nuint)data.Length) == 0)
                    throw new InvalidOperationException("Vulkan terrain upload failed.");
            remaining -= (ulong)data.Length;
            grids[slot] = (width, height);
        }
    }

    public byte[] RenderMasks(params TerrainShadowRequest[] requests) => Dispatch(requests, false);

    public uint[] Render(TerrainShadowRequest request, bool slopes = false)
    {
        byte[] raw = Dispatch([request], slopes);
        if (slopes) return MemoryMarshal.Cast<byte, uint>(raw).ToArray();
        var result = new uint[raw.Length];
        for (int i = 0; i < result.Length; i++) result[i] = (uint)raw[i] << 24;
        return result;
    }

    private byte[] Dispatch(TerrainShadowRequest[] requests, bool slopes)
    {
        if (requests.Length is < 1 or > 2 || (lunar && requests.Length != 1) || (slopes && !lunar))
            throw new ArgumentException("Invalid terrain batch.");
        var first = requests[0].Geometry;
        long size = (long)first.Width * first.Height;
        if (size is < 1 or > 9_000_000) throw new ArgumentException("Invalid terrain output size.");
        const int stride = TerrainShadowRequest.ConstantCount;
        var constants = new float[stride * requests.Length];
        lock (gate) {
            int used = 0;
            for (int i = 0; i < requests.Length; i++) {
                var request = requests[i];
                var values = constants.AsSpan(i * stride, stride);
                request.Pack(values);
                var g = request.Geometry;
                int slot = request.Planet?.Slot ?? 0;
                if (lunar != request.Lunar.HasValue || (used & (1 << slot)) != 0 ||
                    g.Width != first.Width || g.Height != first.Height ||
                    grids[slot] != (g.GridWidth, g.GridHeight))
                    throw new ArgumentException("Terrain request does not match the resident grids.");
                used |= 1 << slot;
                if (request.Lunar is { } moon) {
                    if (g.RayStep < 1e-6f || (moon.CapSize > 0 &&
                        (moon.CapPitch <= 0 || grids[1] != (moon.CapSize, moon.CapSize) || grids[2] != grids[1])))
                        throw new ArgumentException("Invalid lunar sampling or cap dimensions.");
                    values[3] = .00465f;
                    values[35] = overview ? 1 : 0;
                }
            }
            var output = new byte[size * requests.Length * (slopes ? 4 : 1)];
            if (renderTerrain(device, requests.Length, constants, output, (nuint)size, slopes ? 1 : 0) == 0)
                throw new InvalidOperationException("Vulkan terrain dispatch failed.");
            return output;
        }
    }

    public void Dispose() { lock (gate) device.Dispose(); }
}
