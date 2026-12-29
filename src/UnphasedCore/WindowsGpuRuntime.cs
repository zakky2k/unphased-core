// MPL-2.0
using System.IO;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Core;

// Windows can satisfy an import from a module already mapped by another renderer.
// Check the files beside this assembly before each device open, including retries.
internal static class WindowsGpuRuntime
{
    internal const string FileName = "Unphased.Wgpu.2553D71226C96F97.dll";
    private const string Digest = "2553D71226C96F97AED09D899FE9D530FFAB726187C5D2C0BA87228901968BD6";

    internal static void Require(string? directory, string bridge)
    {
        if (string.IsNullOrEmpty(directory) || !File.Exists(Path.Combine(directory, bridge)))
            throw new DllNotFoundException($"Missing local graphics bridge {bridge}.");
        try
        {
            using var stream = File.OpenRead(Path.Combine(directory, FileName));
            if (Convert.ToHexString(SHA256.HashData(stream)) != Digest)
                throw new DllNotFoundException($"Unexpected local graphics runtime {FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DllNotFoundException($"Cannot read local graphics runtime {FileName}.", ex);
        }
    }
}
