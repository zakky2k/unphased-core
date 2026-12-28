// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Zakfo.Unphased.Core;

public sealed partial class VulkanTerrain
{
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern uint photoVendor(Device device);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern int photoBudget(Device device, out ulong budget, out ulong usage);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern int photoBank(Device device, int id, int count);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern int photoTile(Device device, int dst, int at, int src, int from, nint pixels);
    [DllImport(Library), DefaultDllImportSearchPaths(Search)]
    private static extern int photoPass(Device device, float[] scene, Vector4[] maps, nuint mapBytes,
        uint[] lookup, nuint lookupBytes, uint[] slots, nuint slotBytes, int bank, int width, int height,
        [Out] uint[] result, nuint bytes);

    /// <summary>Serialised photo discovery, immutable tile uploads and rendering on one adapter.</summary>
    public sealed class PhotoSession : IDisposable
    {
        private readonly Device device;
        private readonly object gate = new();
        private readonly uint[] scratch = new uint[512 * 512];
        public string Adapter { get; }

        public PhotoSession(uint? vendor = null)
        {
            if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                throw new NotSupportedException("Photo acceleration requires Windows x64.");
            var name = new byte[256];
            int integrated = Environment.GetEnvironmentVariable("UNPHASED_TERRAIN_ADAPTER") == "integrated" ? 1 : 0;
            try {
                if (terrainVersion() != 4) throw new NotSupportedException("Photo bridge version mismatch.");
                lock (OpenGate) device = openTerrain(integrated, 2, 1, Shader("Angles") + "\n" + Shader("Photo"), name);
            } catch (BadImageFormatException ex) {
                throw new NotSupportedException("Invalid photo runtime.", ex);
            }
            if (device.IsInvalid) {
                device.Dispose();
                throw new AdapterUnavailableException("Vulkan photo adapter unavailable.");
            }
            if (vendor.HasValue && vendor.Value != photoVendor(device)) {
                device.Dispose();
                throw new NotSupportedException("No eligible Vulkan photo device.");
            }
            Adapter = "Vulkan " + Encoding.UTF8.GetString(name).TrimEnd('\0');
        }

        public (ulong Budget, ulong Usage) Memory()
        {
            lock (gate) {
                Check(photoBudget(device, out ulong budget, out ulong usage));
                return (budget, usage);
            }
        }

        public int Allocate(int tiles)
        {
            if (tiles is < 1 or > 512) throw new ArgumentOutOfRangeException(nameof(tiles));
            lock (gate) {
                int bank = photoBank(device, 0, tiles);
                if (bank == 0) throw new OutOfMemoryException("Vulkan photo bank unavailable.");
                return bank;
            }
        }

        public void Release(int bank)
        {
            if (bank != 0) lock (gate) Check(photoBank(device, bank, 0));
        }

        public void Copy(int dst, int at, int src, int from)
        {
            lock (gate) Check(photoTile(device, dst, at, src, from, 0));
        }

        public unsafe void Upload(int bank, int at, ReadOnlySpan<uint> pixels, int width, int height)
        {
            if (width is < 1 or > 512 || height is < 1 or > 512 || pixels.Length != width * height)
                throw new ArgumentException("Invalid photo tile.");
            lock (gate) {
                if (width != 512 || height != 512) {
                    Array.Clear(scratch);
                    for (int row = 0; row < height; row++)
                        pixels.Slice(row * width, width).CopyTo(scratch.AsSpan(row * 512));
                    pixels = scratch;
                }
                fixed (uint* ptr = pixels) Check(photoTile(device, bank, at, 0, 0, (nint)ptr));
            }
        }

        public uint[] Dispatch(ReadOnlySpan<float> constants, Vector4[] maps, uint[] lookup,
            int width, int height, int pages, int bank = 0, uint[]? slots = null)
        {
            if (constants.Length != 44 || constants[24] != width || constants[25] != height ||
                width is < 1 or > 4096 || height is < 1 or > 4096 || pages is < 1 or > 16777216 ||
                maps.Length is < 5 or > 81920 || lookup.Length is < 1 or > 65536 ||
                slots != null && slots.Length != pages)
                throw new ArgumentException("Invalid photo frame.");
            var scene = new float[48];
            constants.CopyTo(scene);
            scene[44] = slots == null ? 1 : 0;
            var result = new uint[slots == null ? (pages + 31) / 32 : width * height];
            slots ??= [0];
            lock (gate) Check(photoPass(device, scene, maps, (nuint)maps.Length * 16,
                lookup, (nuint)lookup.Length * 4, slots, (nuint)slots.Length * 4, bank,
                width, height, result, (nuint)result.Length * 4));
            return result;
        }

        private static void Check(int result)
        {
            if (result == 0) throw new InvalidOperationException("Vulkan photo operation failed.");
        }

        public void Dispose() { lock (gate) device.Dispose(); }
    }
}
