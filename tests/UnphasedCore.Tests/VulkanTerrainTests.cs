// MPL-2.0
using NUnit.Framework;
using System.Runtime.InteropServices;
using Zakfo.Unphased.Core;

namespace UnphasedCore.Tests;

public class VulkanTerrainTests
{
    [Test]
    public void AutomaticSelectionTriesHardwareInOrderAndExplicitSelectionIsStrict()
    {
        Assert.That(VulkanTerrain.AdapterOrder(null).ToArray(), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(VulkanTerrain.AdapterOrder(" ").ToArray(), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(VulkanTerrain.AdapterOrder("discrete").ToArray(), Is.EqualTo(new[] { 0 }));
        Assert.That(VulkanTerrain.AdapterOrder("Integrated").ToArray(), Is.EqualTo(new[] { 1 }));
        Assert.Throws<NotSupportedException>(() => VulkanTerrain.AdapterOrder("software").ToArray());
    }

    [TestCase("atlas_gpu.dll")]
    [TestCase("UnphasedTerrain.dll")]
    public void LocalRuntimeIsRequiredEvenWhenSiblingHasAFile(string bridge)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string folder = root.CreateSubdirectory("renderer").FullName;
            File.WriteAllText(Path.Combine(root.FullName, WindowsGpuRuntime.FileName), "sibling");
            void Open() => WindowsGpuRuntime.Require(folder, bridge);
            Assert.That(Assert.Throws<DllNotFoundException>(Open)!.Message, Does.Contain(bridge));
            File.WriteAllText(Path.Combine(folder, bridge), "fixture");
            Assert.That(Assert.Throws<DllNotFoundException>(Open)!.Message, Does.Contain("Cannot read"));
            File.WriteAllText(Path.Combine(folder, WindowsGpuRuntime.FileName), "corrupt");
            Assert.That(Assert.Throws<DllNotFoundException>(Open)!.Message, Does.Contain("Unexpected"));
        }
        finally { root.Delete(true); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GetVersion();

    [Test, Explicit("Requires a freshly built Windows x64 bridge.")]
    public void BuiltBridgeExportsTheExpectedAbi()
    {
        string path = Environment.GetEnvironmentVariable("UNPHASED_TERRAIN_TEST_DIRECTORY")
            ?? TestContext.CurrentContext.TestDirectory;
        nint library = NativeLibrary.Load(Path.GetFullPath("UnphasedTerrain.dll", path),
            typeof(VulkanTerrain).Assembly, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32);
        try {
            var version = Marshal.GetDelegateForFunctionPointer<GetVersion>(NativeLibrary.GetExport(library, "terrainVersion"));
            Assert.That(version(), Is.EqualTo(VulkanTerrain.BridgeVersion));
        } finally {
            NativeLibrary.Free(library);
        }
    }

    [Test]
    public void ManagedAssemblyContainsAllTerrainAndPhotoShaders()
    {
        var core = typeof(VulkanTerrain).Assembly;
        foreach (var shader in new[] { "Angles", "Shadow", "Planet", "Lunar", "Photo" }) {
            using var stream = core.GetManifestResourceStream($"Terrain.{shader}.wgsl");
            Assert.That(stream?.Length, Is.Positive, shader);
        }
    }
}
