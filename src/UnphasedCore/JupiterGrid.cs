// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

public static class JupiterGrid {
    // OPAL navigation ellipsoid. The surface normal gives planetographic latitude.
    private static readonly Vector3 Scale = new(1, 1, 71492f / 66854f);
    public static bool Intersect(Vector3 ray, Vector3 offset, out Vector3 normal) =>
        IoGrid.Intersect(Scale, ray, offset, out _, out normal);

    public static double West(double east) => ((-east % 360) + 360) % 360;
    public static bool Covered(double latitude) => Math.Abs(latitude) < 79.8;
    public static string Interval(string rotation) => rotation switch {
        "A" => "17 Apr 2018 01:15-09:19 UTC",
        "B" => "17 Apr 2018 10:47-18:52 UTC",
        "methaneA" => "17 Apr 2018 01:29-09:27 UTC",
        "methaneB" => "17 Apr 2018 11:01-18:59 UTC",
        _ => throw new ArgumentException("Unknown OPAL rotation")
    };
}
