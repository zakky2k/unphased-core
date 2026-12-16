// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

/// <summary>Common shader geometry. RayStep uses kilometres for lunar terrain and radians for planetary grids.</summary>
public readonly record struct TerrainShadowGeometry(Vector3 Observer, Vector3 Right, Vector3 Up, Vector3 Sun,
    float Left, float Top, float StepX, float StepY, float DistanceRadii, float TangentScale,
    float RayStep, float PeakKm, int Width, int Height, int GridWidth, int GridHeight);

public readonly record struct PlanetShadowSettings(float SolarRadius, int Slot, bool WrapLongitude,
    float Twilight, float RadiusKm, bool RefineNear, float West, float South, float East, float North);

public readonly record struct LunarShadowSettings(float DatumKm, float RadiusKm, float NearReachKm,
    bool RefineNear, float CapSize, float CapPitch, float Twilight);

/// <summary>Common geometry and explicit variant parameters for the terrain shader.</summary>
public readonly record struct TerrainShadowRequest(TerrainShadowGeometry Geometry, PlanetShadowSettings? Planet,
    LunarShadowSettings? Lunar)
{
    public const int ConstantCount = 36;
    public const int WorkerVersion = 1;

    public void Pack(Span<float> constants)
    {
        if (constants.Length != ConstantCount)
            throw new ArgumentException("Expected 36 terrain shader constants.", nameof(constants));
        var g = Geometry;
        if (g.Width <= 0 || g.Height <= 0 || g.GridWidth <= 0 || g.GridHeight <= 0 ||
            g.StepX <= 0 || g.StepY <= 0 || g.DistanceRadii <= 1 || g.TangentScale <= 0 || g.RayStep <= 0 ||
            g.Observer == Vector3.Zero || g.Right == Vector3.Zero || g.Up == Vector3.Zero || g.Sun == Vector3.Zero)
            throw new ArgumentException("Invalid terrain shadow geometry.");

        PutVector(constants, 0, g.Observer);
        PutVector(constants, 4, g.Right);
        PutVector(constants, 8, g.Up);
        PutVector(constants, 12, g.Sun);
        Put(constants, 16, g.Left, g.Top, g.StepX, g.StepY);
        Put(constants, 20, g.DistanceRadii, g.TangentScale, g.RayStep, g.PeakKm);
        Put(constants, 24, g.Width, g.Height, g.GridWidth, g.GridHeight);

        if (Planet is { } p && Lunar is null) {
            if (p.Slot is < 0 or > 1 || p.SolarRadius <= 0 || p.RadiusKm <= 0 ||
                p.East <= p.West || p.North <= p.South || g.RayStep < 1e-5f)
                throw new ArgumentException("Invalid planetary shadow settings.");
            constants[3] = p.SolarRadius;
            constants[7] = p.Slot;
            constants[11] = p.WrapLongitude ? 1 : 0;
            constants[15] = p.Twilight;
            Put(constants, 28, p.RadiusKm, p.RadiusKm, 0, p.RefineNear ? 1 : 0);
            Put(constants, 32, p.West, p.South, p.East, p.North);
        } else if (Lunar is { } l && Planet is null) {
            if (l.DatumKm <= 0 || l.RadiusKm <= 0 || l.NearReachKm < 0 || l.CapSize < 0 || l.CapPitch < 0)
                throw new ArgumentException("Invalid lunar shadow settings.");
            Put(constants, 28, l.DatumKm, l.RadiusKm, l.NearReachKm, l.RefineNear ? 1 : 0);
            Put(constants, 32, l.CapSize, l.CapPitch, l.Twilight, 0);
        } else {
            throw new ArgumentException("Expected one terrain shader variant.");
        }

        foreach (float value in constants)
            if (!float.IsFinite(value)) throw new ArgumentException("Terrain shadow constants must be finite.");
    }

    private static void PutVector(Span<float> values, int index, Vector3 vector) =>
        Put(values, index, vector.X, vector.Y, vector.Z, 0);

    private static void Put(Span<float> values, int index, float x, float y, float z, float w)
    {
        values[index] = x;
        values[index + 1] = y;
        values[index + 2] = z;
        values[index + 3] = w;
    }
}
