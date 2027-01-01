// MPL-2.0
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Numerics;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("UnphasedCore.Tests")]

namespace Zakfo.Unphased.Core;

/// <summary>One serialised Windows Vulkan session per immutable grid revision.</summary>
public sealed partial class VulkanTerrain : IDisposable
{
    // Photo and relief can warm concurrently. Initialise the Vulkan loader and
    // select the physical adapter once at a time, then dispatch independently.
    private static readonly object OpenGate = new();
    public sealed class AdapterUnavailableException(string message) : NotSupportedException(message);

    internal const uint BridgeVersion = 4;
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
    private static unsafe extern int uploadTerrain(Device device, int slot, void* data, nuint bytes, int width, int height);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern int renderTerrain(Device device, int count, float[] scene,
        [Out] byte[] pixels, nuint countPerFrame, int slopes);

    private readonly Device device;
    private readonly bool lunar, overview, compressed;
    private readonly ulong uploadLimit;
    public ulong ResidentLunarBytes { get; private set; }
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

    // Explicit requests must never silently select a different adapter.
    internal static ReadOnlySpan<int> AdapterOrder(string? preference) => preference?.Trim().ToLowerInvariant() switch {
        null or "" => [0, 1],
        "discrete" => [0],
        "integrated" => [1],
        _ => throw new NotSupportedException("Unknown Vulkan adapter preference.")
    };

    private static Device OpenDevice(int kind, nuint bytes, string code, byte[] name)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new NotSupportedException("Vulkan acceleration requires Windows x64.");
        try {
            WindowsGpuRuntime.Require(Path.GetDirectoryName(typeof(VulkanTerrain).Assembly.Location), Library);
            if (terrainVersion() != BridgeVersion) throw new NotSupportedException("Terrain bridge version mismatch.");
            lock (OpenGate) {
                foreach (int integrated in AdapterOrder(Environment.GetEnvironmentVariable("UNPHASED_TERRAIN_ADAPTER"))) {
                    Array.Clear(name);
                    var candidate = openTerrain(integrated, kind, bytes, code, name);
                    if (!candidate.IsInvalid) return candidate;
                    candidate.Dispose();
                }
            }
        } catch (BadImageFormatException e) {
            throw new NotSupportedException("Invalid Vulkan runtime.", e);
        }
        throw new AdapterUnavailableException("No eligible Vulkan device with sufficient memory.");
    }

    private VulkanTerrain(ulong bytes, bool lunar, bool overview, ulong? available)
    {
        const ulong reserve = 128UL << 20;
        ulong availableBytes = available ?? ulong.MaxValue;
        uploadLimit = Math.Min(512UL << 20, availableBytes > reserve ? availableBytes - reserve : 0);
        compressed = lunar && !overview && bytes > uploadLimit;
        // A compressed block requires at least its two-word header per 64 heights.
        if (bytes == 0 || (compressed ? bytes > uploadLimit * 16 : bytes > uploadLimit))
            throw new OutOfMemoryException("Terrain exceeds the selected upload budget.");
        this.lunar = lunar;
        this.overview = overview;
        remaining = bytes;
        var name = new byte[256];
        string shader = Shader("Angles") + "\n" + Shader("Shadow") + "\n" + Shader(lunar ? "Lunar" : "Planet");
        if (lunar) {
            shader = "const compressedHeights = " + (compressed ? "true" : "false") + ";\n"
                + "const floatOverview = " + (overview ? "true" : "false") + ";\n" + shader;
        }
        device = OpenDevice(lunar ? 1 : 0, (nuint)Math.Min(bytes, uploadLimit), shader, name);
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

    public void Upload(int slot, byte[] packed, int width, int height) =>
        Upload(slot, packed, width, height, CancellationToken.None);

    public void Upload(int slot, byte[] packed, int width, int height, CancellationToken token)
    {
        if (!lunar || (uint)slot > 2 || (slot == 0 && overview) || width % 2 != 0)
            throw new ArgumentException("Unexpected packed height grid.");
        UploadGrid(slot, packed, width, height, 2, compressed ? packed : null, token);
    }

    /// <summary>Compressed grids can be loaded in tile rows without allocating a second full grid.</summary>
    public bool UsesCompressedHeights => compressed;

    /// <summary>Fill the supplied little-endian 16-bit rows starting at the given row.
    /// Each buffer holds 512 rows except for the last and is reused after the callback.</summary>
    public void UploadCompressedRows(int slot, int width, int height, Action<int, Memory<byte>> readRows,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(readRows);
        if (!compressed || (uint)slot > 2) throw new ArgumentException("Expected a compressed lunar grid.");
        UploadGrid(slot, default, width, height, 2, null, token, readRows);
    }

    private unsafe void UploadGrid(int slot, ReadOnlySpan<byte> data, int width, int height, int sampleSize,
        byte[]? toCompress = null, CancellationToken token = default, Action<int, Memory<byte>>? readRows = null)
    {
        if (width < 2 || height < 2 || (long)width * height > int.MaxValue / sampleSize)
            throw new ArgumentException("Invalid terrain dimensions.");
        int sourceBytes = width * height * sampleSize;
        if (readRows == null && sourceBytes != data.Length) throw new ArgumentException("Unexpected terrain size.");
        if (toCompress != null || readRows != null) {
            ulong budget;
            lock (gate) {
                CheckSlot(slot, (ulong)sourceBytes);
                budget = uploadLimit - ResidentLunarBytes;
            }
            // Archive reads may call user code. Recheck the slot and budget under the
            // session lock before submitting, without holding the lock during I/O.
            data = MemoryMarshal.AsBytes(PackHeights(toCompress, width, height, budget, token, readRows).Span);
        }
        lock (gate) {
            CheckSlot(slot, (ulong)sourceBytes);
            if (lunar && (ulong)data.Length > uploadLimit - ResidentLunarBytes)
                throw new NotSupportedException("Terrain exceeds the selected upload budget.");
            token.ThrowIfCancellationRequested();
            fixed (byte* ptr = data)
                if (uploadTerrain(device, slot, ptr, (nuint)data.Length, width, height) == 0)
                    throw new InvalidOperationException("Vulkan terrain upload failed.");
            remaining -= (ulong)sourceBytes;
            if (lunar) ResidentLunarBytes += (ulong)data.Length;
            grids[slot] = (width, height);
        }
    }

    private void CheckSlot(int slot, ulong sourceBytes)
    {
        ObjectDisposedException.ThrowIf(device.IsClosed, this);
        if (grids[slot] != default || sourceBytes > remaining)
            throw new InvalidOperationException("Grid replacement requires a new terrain session.");
    }

    // Eight by eight heights share an unsigned minimum and a fixed residual width.
    // 64 residuals occupy exactly 2 * bits words, so adjacent blocks never share
    // words. The shader can fetch any of the original 16-bit heights directly.
    internal static ReadOnlyMemory<uint> PackHeights(byte[]? source, int width, int height, ulong budget,
        CancellationToken token, Action<int, Memory<byte>>? readRows = null)
    {
        if (width <= 0 || height <= 0 || width % 8 != 0 || height % 8 != 0 ||
            (long)width * height > int.MaxValue / 2 || (source == null) != (readRows != null) ||
            (source != null && width * height * 2 != source.Length))
            throw new NotSupportedException("Packed terrain requires complete 8 by 8 blocks.");
        token.ThrowIfCancellationRequested();
        int blocks = width * height / 64;
        int words = 2 * blocks;
        // Reserve at most the upload budget or 16 bits per residual plus headers.
        // Write the headers directly, then upload only the completed prefix.
        int capacity = (int)Math.Min(budget / sizeof(uint), (ulong)blocks * 34);
        if (words > capacity) throw new NotSupportedException("Insufficient terrain header budget.");
        var result = GC.AllocateUninitializedArray<uint>(capacity);
        const int bandHeight = 512;
        var buffer = source ?? GC.AllocateUninitializedArray<byte>(width * Math.Min(height, bandHeight) * 2);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 8 };
        for (int first = 0; first < height; first += bandHeight) {
            token.ThrowIfCancellationRequested();
            int rows = Math.Min(bandHeight, height - first);
            var band = buffer.AsMemory(source == null ? 0 : first * width * 2, rows * width * 2);
            readRows?.Invoke(first, band);
            words = PackBand(band, width, first, result, words, options);
        }
        return result.AsMemory(0, words);
    }

    private static int PackBand(ReadOnlyMemory<byte> source, int width, int first, uint[] result,
        int words, ParallelOptions options)
    {
        int columns = width / 8, rows = source.Length / (width * 16);
        int firstHeader = first / 8 * columns * 2;
        Parallel.For(0, rows, options, y => {
            var heights = MemoryMarshal.Cast<byte, ushort>(source.Span);
            int header = firstHeader + y * columns * 2;
            for (int x = 0; x < columns; x++, header += 2) {
                uint low = ushort.MaxValue, high = 0;
                for (int row = 0; row < 8; row++) {
                    int start = (8 * y + row) * width + 8 * x;
                    for (int i = start; i < start + 8; i++) {
                        low = Math.Min(low, heights[i]);
                        high = Math.Max(high, heights[i]);
                    }
                }
                result[header + 1] = low | ((uint)(32 - BitOperations.LeadingZeroCount(high - low)) << 16);
            }
        });
        for (int i = firstHeader; i < firstHeader + rows * columns * 2; i += 2) {
            result[i] = (uint)words;
            words += 2 * (int)(result[i + 1] >> 16);
        }
        if (words > result.Length)
            throw new NotSupportedException("Lossless terrain exceeds the selected upload budget.");
        Parallel.For(0, rows, options, y => {
            var heights = MemoryMarshal.Cast<byte, ushort>(source.Span);
            int header = firstHeader + y * columns * 2;
            for (int x = 0; x < columns; x++, header += 2) {
                int bits = (int)(result[header + 1] >> 16);
                if (bits == 0) continue;
                uint low = result[header + 1] & 65535;
                int output = (int)result[header], used = 0;
                ulong buffer = 0;
                for (int row = 0; row < 8; row++) {
                    int start = (8 * y + row) * width + 8 * x;
                    for (int i = start; i < start + 8; i++) {
                        buffer |= (ulong)(heights[i] - low) << used;
                        used += bits;
                        if (used < 32) continue;
                        result[output++] = (uint)buffer;
                        buffer >>= 32;
                        used -= 32;
                    }
                }
            }
        });
        return words;
    }

    public byte[] RenderMasks(params TerrainShadowRequest[] requests) => Dispatch(requests, false);

    // Keep source precision for the small difference between camera centre and grid origin.
    public readonly record struct PlanetOrigin(double X, double Y, double Z,
        double West, double South, double East, double North);

    public byte[] RenderPlanetMasks(TerrainShadowRequest[] requests, PlanetOrigin[] origins)
    {
        if (lunar || origins.Length != requests.Length) throw new ArgumentException("Expected one origin per planet grid.");
        return Dispatch(requests, false, origins);
    }

    /// <summary>Trace great-circle cell intervals on full-resolution planet grids.
    /// Two samples cover midpoint and exit. Eight subdivide the same interval more finely.</summary>
    public byte[] RenderPlanetMasks(TerrainShadowRequest[] requests, PlanetOrigin[] origins, int samplesPerCell)
    {
        if (lunar || origins.Length != requests.Length) throw new ArgumentException("Expected one origin per planet grid.");
        if (samplesPerCell is not (2 or 8)) throw new ArgumentOutOfRangeException(nameof(samplesPerCell));
        if (requests.Any(r => r.Planet is not { RefineNear: true }))
            throw new ArgumentException("Cell traversal requires a full-resolution planet request.");
        return Dispatch(requests, false, origins, samplesPerCell);
    }

    public uint[] Render(TerrainShadowRequest request, bool slopes = false)
    {
        byte[] raw = Dispatch([request], slopes);
        if (slopes) return MemoryMarshal.Cast<byte, uint>(raw).ToArray();
        var result = new uint[raw.Length];
        for (int i = 0; i < result.Length; i++) result[i] = (uint)raw[i] << 24;
        return result;
    }

    private byte[] Dispatch(TerrainShadowRequest[] requests, bool slopes, PlanetOrigin[]? origins = null,
                            int samplesPerCell = 0)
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
                if (request.Planet is { RefineNear: true } planet) {
                    var v = g.Observer;
                    var o = origins?[i] ?? new PlanetOrigin(v.X, v.Y, v.Z, planet.West, planet.South, planet.East, planet.North);
                    if ((float)o.X != v.X || (float)o.Y != v.Y || (float)o.Z != v.Z ||
                        (float)o.West != planet.West || (float)o.East != planet.East ||
                        (float)o.North != planet.North || (float)o.South != planet.South)
                        throw new ArgumentException("Inconsistent planetary origin.");
                    double lon = Math.Atan2(o.Y, o.X);
                    double lat = Math.Atan2(o.Z, Math.Sqrt(o.X * o.X + o.Y * o.Y));
                    double sx = g.GridWidth * (180 / Math.PI) / (o.East - o.West);
                    double sy = g.GridHeight * (180 / Math.PI) / (o.North - o.South);
                    double offset = Math.IEEERemainder(lon - o.West * Math.PI / 180, Math.Tau);
                    // Wrap in double before narrowing. Adding a rounded period to a
                    // negative float can put a grid post on the wrong side of a crest.
                    if (samplesPerCell != 0 && planet.WrapLongitude && offset < 0) offset += Math.Tau;
                    values[32] = (float)(offset * sx);
                    values[33] = (float)((o.North * Math.PI / 180 - lat) * sy);
                    values[34] = (float)sx;
                    values[35] = (float)sy;
                    if (samplesPerCell != 0) {
                        // Planet-only constants. Keep the 36-word layout, grid slot and both
                        // lunar and legacy planet settings intact for existing callers.
                        values[29] = (float)((o.North - 90) * sy * (Math.PI / 180) - .5);
                        values[30] = samplesPerCell;
                        // Cell traversal has no fixed pitch. Bias the two sub-post
                        // offsets by one so the pitch and RefineNear words remain
                        // positive for the native ABI and legacy dispatch guards.
                        double column = offset * sx - .5;
                        double row = (o.North * Math.PI / 180 - lat) * sy - .5;
                        values[32] = (float)Math.Round(column);
                        values[33] = (float)Math.Round(row);
                        values[22] = (float)(1 + (column - values[32]));
                        values[31] = (float)(1 + (row - values[33]));
                    }
                    if (!float.IsFinite(values[32]) || !float.IsFinite(values[33]) ||
                        !float.IsFinite(values[34]) || !float.IsFinite(values[35]))
                        throw new ArgumentException("Unrepresentable planetary grid.");
                }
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
