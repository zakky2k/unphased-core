// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

public static class IceGiantGrid {
    // OPAL navigation ellipsoids. Use planetographic normals and east-positive texture coordinates.
    public static bool Intersect(string body, Vector3 ray, Vector3 offset, out Vector3 normal) {
        float ratio = body switch {
            "uranus" => 25559f / 24973f, "neptune" => 24764f / 24341f,
            _ => throw new ArgumentOutOfRangeException(nameof(body))
        };
        return IoGrid.Intersect(new Vector3(1, 1, ratio), ray, offset, out _, out normal);
    }
}
