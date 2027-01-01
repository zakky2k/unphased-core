// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public static class LunarTerrainPolicy
{
    public const int EdgeContrast = 48;
    public static bool Refine(float pixel, float step) => pixel <= step * .5f;
    public static bool AcceptCorrections(int count, int pixels) => count <= Math.Min(4096, pixels / 100);

    /// <summary>Bind the shared planetary traversal to a single global lunar DEM.
    /// Each float sample is in kilometres above a datum 10 km below the mean radius.
    /// The camera still projects the mean sphere. The returned mask contains only
    /// solar occlusion, before phase, limb and slope lighting.</summary>
    public static TerrainShadowRequest GlobalCellRequest(TerrainShadowGeometry geometry, float twilight)
    {
        if (geometry.GridHeight < 2 || geometry.GridWidth != 2L * geometry.GridHeight ||
            (long)geometry.GridWidth * geometry.GridHeight > (512L << 20) / sizeof(float))
            throw new NotSupportedException("Expected one compact global lunar grid.");
        if (geometry.PeakKm is < 0 or > ushort.MaxValue * .0005f || !(twilight >= -1 && twilight < 0))
            throw new ArgumentException("Invalid lunar height or twilight limit.");
        return new(geometry, new PlanetShadowSettings(.00465f, 0, true, twilight,
            (float)LunarAtlasGeometry.RadiusKm - 10, true, -180, -90, 180, 90), null);
    }
}
