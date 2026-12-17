// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

public sealed class SaturnMaterial {
    private const int Start = 74658, Count = 140613 - Start;
    private readonly float[] tau = new float[Count];
    private readonly byte[] flags;
    private readonly Vector3[] colour = new Vector3[Count];
    private (float View, float Sun, float Phase) key;
    private SaturnStrip? visible, solar;

    private static readonly Lazy<byte[]> Outliers = new(() => {
        using var resource = typeof(SaturnMaterial).Assembly.GetManifestResourceStream("SaturnOpal.2025")
            ?? throw new InvalidDataException("Missing OPAL mask");
        using var stream = new System.IO.Compression.ZLibStream(resource, System.IO.Compression.CompressionMode.Decompress);
        var data = new byte[1800*900*4/8];
        stream.ReadExactly(data);
        return data;
    });

    public static bool Suspect(string band, int x, int y) {
        int layer = band switch {
            "photo" => 0, "rgbB" => 1, "methaneA" => 2, "methaneB" => 3,
            _ => throw new ArgumentException("Unknown Saturn band")
        };
        int bit = (layer*900 + y)*1800 + x;
        return (Outliers.Value[bit/8] & (1 << (bit%8))) != 0;
    }

    public SaturnMaterial() {
        using var resource = typeof(SaturnMaterial).Assembly.GetManifestResourceStream("SaturnProfile.v1")
            ?? throw new InvalidDataException("Missing Saturn profile");
        using var stream = new System.IO.Compression.ZLibStream(resource, System.IO.Compression.CompressionMode.Decompress);
        var data = new byte[Count * 8];
        stream.ReadExactly(data);
        flags = new byte[Count];
        stream.ReadExactly(flags);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected profile size");
        float Value(int i) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i * 2)) / 10000f;
        for (int i = 0; i < Count; i++) {
            tau[i] = SaturnGrid.Region(Start + i) == null ? 0 : Value(i*4);
            colour[i] = new(Value(i*4+1), Value(i*4+2), Value(i*4+3));
        }
    }

    public object Describe(int km) {
        int i = km - Start;
        return i < 0 || i >= Count || SaturnGrid.Region(km) is not string name
            ? new { name = "Between rings", km }
            : new { name, km, depth = tau[i], capped = (flags[i] & 1) != 0, interpolated = (flags[i] & 2) != 0 };
    }

    // Only the single admitted frame updates the cache. Camera pan and zoom reuse both integrals.
    public (SaturnStrip Visible, SaturnStrip Solar) Profiles(SaturnCamera camera) {
        float b = camera.View.Z, s = camera.Geometry.Sun.Z, phase = camera.Phase;
        if (solar == null || key.Sun != s)
            solar = new SaturnStrip(Start, Count, km =>
                new Vector4(0, 0, 0, (float)(1 - SaturnLight.Transmission(tau[km - Start], s))));
        if (visible == null || key != (b, s, phase)) {
            visible = new SaturnStrip(Start, Count, km => {
                int i = km - Start;
                double scatter = SaturnLight.Scatter(tau[i], b, s, phase);
                return new Vector4(colour[i] * (float)scatter, (float)(1 - SaturnLight.Transmission(tau[i], b)));
            });
            key = (b, s, phase);
        }
        return (visible, solar);
    }
}
