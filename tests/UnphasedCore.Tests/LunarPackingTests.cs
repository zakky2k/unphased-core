// MPL-2.0
#if VULKAN_TERRAIN
using NUnit.Framework;
using Zakfo.Unphased.Core;
using System.Runtime.InteropServices;

namespace UnphasedCore.Tests;

public class LunarPackingTests
{
    [Test]
    public void HeightsRoundTripAllResidualWidthsAndCrossWordBoundaries()
    {
        const int width = 8 * 17, height = 16;
        var grid = new ushort[width * height];
        var random = new Random(794);
        for (int i = 0; i < grid.Length; i++) {
            int bits = i % width / 8;
            int maximum = (1 << bits) - 1;
            int minimum = i < width * 8 ? 0 : ushort.MaxValue - maximum;
            int value = (i / width % 8, i % 8) switch {
                (0, 0) => 0,
                (0, 1) => maximum,
                _ => random.Next(maximum + 1)
            };
            grid[i] = (ushort)(minimum + value);
        }
        byte[] source = MemoryMarshal.AsBytes(grid.AsSpan()).ToArray();
        const int expectedWords = 2 * (17 * 2 + 2 * 136);
        var words = VulkanTerrain.PackHeights(source, width, height, expectedWords * 4, default).Span;
        Assert.That(words.Length, Is.EqualTo(expectedWords));
        // Independent, bit-by-bit decoder covers minima, flat and full-range blocks.
        var restored = new ushort[grid.Length];
        for (int i = 0; i < grid.Length; i++) {
            int x = i % width, y = i / width;
            int header = 2 * (y / 8 * (width / 8) + x / 8);
            int bits = (int)(words[header + 1] >> 16);
            int offset = (int)words[header] * 32 + (y % 8 * 8 + x % 8) * bits;
            int value = (int)(words[header + 1] & 65535);
            for (int bit = 0; bit < bits; bit++, offset++)
                value += (int)((words[offset / 32] >> (offset % 32)) & 1) << bit;
            restored[i] = checked((ushort)value);
        }
        Assert.That(restored, Is.EqualTo(grid));
        Assert.Throws<NotSupportedException>(() =>
            VulkanTerrain.PackHeights(source, width, height, expectedWords * 4 - 1, default));
    }

    [Test]
    public void ArchiveBandsKeepGlobalOffsetsAndHandleAShortLastBand()
    {
        const int width = 24, height = 520;
        var source = new byte[width * height * 2];
        new Random(548).NextBytes(source);
        var expected = VulkanTerrain.PackHeights(source, width, height, 65536, default);
        int reads = 0;
        void Read(int first, Memory<byte> band)
        {
            Assert.That(first, Is.EqualTo(reads++ * 512));
            Assert.That(band.Length, Is.EqualTo((first == 0 ? 512 : 8) * width * 2));
            source.AsMemory(first * width * 2, band.Length).CopyTo(band);
        }
        ulong budget = (ulong)expected.Length * 4;
        var actual = VulkanTerrain.PackHeights(null, width, height, budget, default, Read);
        Assert.That(reads, Is.EqualTo(2));
        Assert.That(actual.ToArray(), Is.EqualTo(expected.ToArray()));
        // The last band's first block must address residuals after all previous blocks.
        int last = 512 / 8 * (width / 8);
        Assert.That(actual.Span[last * 2], Is.EqualTo(width * height / 32 + last * 32));
        reads = 0;
        Assert.Throws<NotSupportedException>(() =>
            VulkanTerrain.PackHeights(null, width, height, budget - 1, default, Read));
        using var cancel = new CancellationTokenSource();
        reads = 0;
        Assert.Throws<OperationCanceledException>(() =>
            VulkanTerrain.PackHeights(null, width, height, budget, cancel.Token,
                (first, band) => { Read(first, band); cancel.Cancel(); }));
        Assert.That(reads, Is.EqualTo(1));
    }

    [Test]
    public void IncompleteBlocksAndCancelledEncodingDoNotProduceAnUpload()
    {
        Assert.Throws<NotSupportedException>(() => VulkanTerrain.PackHeights(new byte[8 * 6 * 2], 8, 6, 1024, default));
        Assert.Throws<OperationCanceledException>(() =>
            VulkanTerrain.PackHeights(new byte[128], 8, 8, 1024, new CancellationToken(true)));
    }
}
#endif
