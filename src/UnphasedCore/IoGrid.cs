// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

public static class IoGrid {
    // Orthographic ray intersection. Coordinates use the longest semiaxis as unit.
    private static readonly Vector3 Scale = new(1, 1829.4f / 1819.4f, 1829.4f / 1815.7f);
    public static bool Intersect(Vector3 ray, Vector3 offset, out Vector3 position, out Vector3 normal) {
        return Intersect(Scale, ray, offset, out position, out normal);
    }

    internal static bool Intersect(Vector3 scale, Vector3 ray, Vector3 offset, out Vector3 position, out Vector3 normal) {
        var q = offset * scale;
        var d = ray * scale;
        float a = d.LengthSquared(), b = Vector3.Dot(d, q);
        float delta = b*b + a*(1-q.LengthSquared());
        if (delta < 0) { position = normal = default; return false; }
        position = offset + ray * ((MathF.Sqrt(delta)-b)/a);
        normal = Vector3.Normalize(position * scale * scale);
        return true;
    }

    // USGS Tvashtar equirectangular pixel corners, 63.7712 degree standard parallel.
    public static (int X, int Y) Cell(double east, double latitude, int pitch) {
        const double metres = 1821460 * Math.PI / 180;
        return ((int)Math.Floor((1806750 + Math.IEEERemainder(east, 360) * metres *
            Math.Cos(63.7712 * Math.PI / 180)) / pitch),
            (int)Math.Floor((2344950 - latitude * metres) / pitch));
    }

    public static string Day(string id) => id switch {
        "ssi5700" or "ssi5713" => "1999-11-26", "ssi9426" => "2000-02-22", _ => ""
    };
}
