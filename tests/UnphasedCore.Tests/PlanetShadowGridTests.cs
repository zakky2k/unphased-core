// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Direction = (double X, double Y, double Z);

namespace UnphasedCore.Tests;

public class PlanetShadowGridTests
{
    private const double R = 3396.19, Solar = .00465 / 1.52371034, Deg = Math.PI / 180;
    private static Direction Equator(double angle) => (Math.Cos(angle), Math.Sin(angle), 0);

    // Independent spherical cross-section at an analytically known high point.
    private static double Horizon(double arc, double height) =>
        Math.Atan2((R + height) * Math.Cos(arc) - R, (R + height) * Math.Sin(arc));

    // Area below a chord of a uniformly bright unit disc.
    private static double Covered(double cut)
    {
        double d = Math.Clamp(cut, -1, 1);
        return (Math.Acos(-d) + d * Math.Sqrt(1 - d*d)) / Math.PI;
    }

    [TestCase(2, 1)]
    [TestCase(8, 1)]
    [TestCase(2, -1)]
    [TestCase(8, -1)]
    public void SingleColumnCrestAndHolesOnNonSquareGrid(int divisions, int sign)
    {
        const int width = 384;
        const float h = .64f;
        float[] data = new float[4 * width];
        for (int j = 0; j < 4; ++j) {
            data[j * width + (sign > 0 ? 88 : width - 89)] = h;
            data[j * width + (sign > 0 ? 73 : width - 74)] = float.NaN;
        }
        var grid = new PlanetShadowGrid(data, width, 4, sign > 0 ? -1 : -5, -.025, sign > 0 ? 5 : 1, .025);
        foreach (int pixel in Enumerable.Range(-24, 23)) {
            double lon = sign * (pixel + .5) / 64 * Deg;
            double horizon = Horizon((24 - pixel) / 64d * Deg, h);
            double altitude = .95 * Deg + sign * lon;
            double actual = grid.Occlusion(Equator(lon), Equator(sign * 89.05 * Deg), R, Solar, divisions);
            Assert.That(actual, Is.EqualTo(Covered((horizon - altitude) / Solar)).Within(1e-8), $"cell {pixel}");
        }
        double hole = sign * 9.5 / 64 * Deg;
        Assert.That(grid.Occlusion(Equator(hole), Equator(sign * 89.05 * Deg), R, Solar, divisions), Is.Zero);
    }

    [TestCase(2, 360)]
    [TestCase(8, 360)]
    [TestCase(2, 360.008)]
    [TestCase(8, 360.008)]
    public void FirstColumnLooksWestAcrossOnePhysicalTurn(int divisions, double span)
    {
        const int width = 2048;
        const float height = .22f;
        var samples = new float[width * 2];
        samples[width - 2] = samples[width * 2 - 2] = height;
        var grid = new PlanetShadowGrid(samples, width, 2, -span / 2, -.25, span / 2, .25);
        double pitch = span / width;
        double lon = (-span / 2 + pitch / 2) * Deg;
        double altitude = Horizon((360 - (width - 2) * pitch) * Deg, height);
        var sun = Equator(lon - Math.PI / 2 + altitude);
        Assert.That(grid.Occlusion(Equator(lon), sun, R, Solar, divisions), Is.EqualTo(.5).Within(1e-8));
    }

    [TestCase(2)]
    [TestCase(8)]
    public void OutgoingTangentIsTheHighestPointAndTheCropDoesNotRepeat(int divisions)
    {
        const float height = .12f;
        float[] heights = [9, 0, height, height, 9, 0, height, height];
        var grid = new PlanetShadowGrid(heights, 4, 2, -.15, -.1, .25, .1);
        double altitude = Math.Atan(height / (R * .1 * Deg));
        var sun = Equator(Math.PI / 2 - altitude);
        Assert.That(grid.Occlusion(Equator(0), sun, R, Solar, divisions), Is.EqualTo(.5).Within(1e-8));
        Assert.That(grid.Occlusion(Equator(.2 * Deg), sun, R, Solar, divisions), Is.Zero);
    }

    [TestCase(2, 1)]
    [TestCase(8, 1)]
    [TestCase(2, -1)]
    [TestCase(8, -1)]
    public void PoleTransitTestsTheOutgoingLimitWithoutSweepingOtherMeridians(int divisions, int pole)
    {
        const float height = .1f;
        double distance = .1 * Deg;
        double altitude = Horizon(distance, height);
        Direction normal = (Math.Sin(distance), 0, pole * Math.Cos(distance));
        Direction sun = (-Math.Cos(distance + altitude), 0, pole * Math.Sin(distance + altitude));
        foreach (bool onPath in new[] { false, true }) {
            var data = new float[360 * 180];
            for (int i = 0; i < data.Length; i += 360) {
                data[i + 270] = 4;
                if (onPath) data[i] = data[i + 359] = height;
            }
            var grid = new PlanetShadowGrid(data, 360, 180, -180, -90, 180, 90);
            Assert.That(grid.Occlusion(normal, sun, R, Solar, divisions),
                Is.EqualTo(onPath ? .5 : 0).Within(1e-8));
            Assert.That(grid.Occlusion((0, 0, pole), sun, R, Solar, divisions), Is.Zero);
        }
    }

    [TestCase(2, 1)]
    [TestCase(8, 1)]
    [TestCase(2, -1)]
    [TestCase(8, -1)]
    public void ObliqueRayFindsCrestAfterLatitudeTurn(int divisions, int pole)
    {
        const float h = .2f;
        var data = new float[360 * 180];
        for (int i = 270; i < data.Length; i += 360) data[i] = h;
        var grid = new PlanetShadowGrid(data, 360, 180, -180, -90, 180, 90);
        // Intersect the ray plane with the 90.5 degree meridian containing the crest.
        var (s, c) = Math.SinCos(89.75 * Deg);
        var (e, n) = Math.SinCos(30 * Deg);
        var (y, x) = Math.SinCos(90.5 * Deg);
        double arc = Math.Atan2(c * y, e * x + s * n * y);
        Assert.That(arc, Is.GreaterThan(Math.Atan(c * n / s)));
        var (up, along) = Math.SinCos(Horizon(arc, h));
        Direction p = (c, 0, pole * s);
        Direction sun = (up * c - along * n * s, along * e, pole * (up * s + along * n * c));
        Assert.That(grid.Occlusion(p, sun, R, Solar, divisions), Is.EqualTo(.5).Within(1e-8));
    }

    [TestCase(2)]
    [TestCase(8)]
    public void NearMeridianNeverCrossesTheAntipodalColumn(int divisions)
    {
        var grid = new PlanetShadowGrid(new float[360 * 180], 360, 180, -180, -90, 180, 90);
        var (s, c) = Math.SinCos(.1 * Deg);
        Assert.That(grid.Occlusion((s, 0, c), (-c, 1e-5, s), R, Solar, divisions),
            Is.EqualTo(.5).Within(1e-8));
    }

    [TestCase(2, .0001)]
    [TestCase(8, .00001)]
    public void ObliquePathFindsTheInteriorBilinearCrest(int divisions, double tolerance)
    {
        // This diagonal passes between two elevated posts. Independently scan
        // the spherical path at 65536 intervals directly in Cartesian space.
        const double pitch = .02 * Deg;
        var data = new float[8 * 8];
        data[3 * 8 + 3] = .16f;
        data[4 * 8 + 4] = .08f;
        var grid = new PlanetShadowGrid(data, 8, 8, -.03, -.03, .13, .13);
        double limit = 0;
        for (int i = 1; i <= 65536; i++) {
            double t = 8 * pitch * i / 65536;
            double q = Math.Sin(t) / Math.Sqrt(2);
            double u = 1 + Math.Atan2(q, Math.Cos(t)) / pitch;
            double v = 6 - Math.Asin(q) / pitch;
            double h = 0;
            for (int j = 3; j <= 4; j++)
                h += data[j * 8 + j] * Math.Max(0, 1 - Math.Abs(j - u)) * Math.Max(0, 1 - Math.Abs(j - v));
            limit = Math.Max(limit, Horizon(t, h));
        }
        Assert.That(limit, Is.GreaterThan(.01));
        double side = Math.Cos(limit) / Math.Sqrt(2);
        Assert.That(grid.Occlusion((1, 0, 0), (Math.Sin(limit), side, side), R, Solar, divisions),
            Is.EqualTo(.5).Within(tolerance));
    }

    private static TerrainShadowRequest Frame() => new(
        new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            new((float)Math.Sin(Solar / 2), (float)Math.Cos(Solar / 2), 0),
            -.015f, -.015f, .01f, .01f, 10_000_000, 1e-7f, (float)Deg, 0, 3, 3, 360, 180),
        new((float)Solar, 0, true, -.035f, (float)R, true, -180, -90, 180, 90), null);

    [TestCase(2)]
    [TestCase(8)]
    public void MaskKeepsBorderCentresAndAveragesFourRaysAtHighContrast(int divisions)
    {
        var grid = new PlanetShadowGrid(new float[360 * 180], 360, 180, -180, -90, 180, 90);
        var origin = new VulkanTerrain.PlanetOrigin(1, 0, 0, -180, -90, 180, 90);
        byte[] image = grid.RenderMask(Frame(), origin, divisions);
        // The distant camera's projection agrees with orthographic to sub-byte precision.
        static double Shade(double x) => Covered(-(.5 + Math.Asin(x) / Solar));
        byte border = (byte)Math.Round(255 * Shade(0));
        byte interior = (byte)Math.Round(255 * .5 * (Shade(-.0025) + Shade(.0025)));
        Assert.That(border, Is.Not.EqualTo(interior));
        Assert.That(image, Is.EqualTo(new byte[] { 255, border, 0, 255, interior, 0, 255, border, 0 }));
        Assert.That(grid.RenderMask(Frame(), divisions), Is.EqualTo(image));
    }

    [TestCase(2)]
    [TestCase(8)]
    public void OnlyOnDiscPixelsSeeASolarTangent(int divisions)
    {
        var grid = new PlanetShadowGrid(new float[360 * 180], 360, 180, -180, -90, 180, 90);
        var frame = Frame();
        frame = frame with { Geometry = frame.Geometry with {
            Width = 5, Height = 1, Left = -1.5f, Top = -.005f, StepX = .6f, Sun = Vector3.UnitZ
        } };
        Assert.That(grid.RenderMask(frame, divisions), Is.EqualTo(new byte[] { 0, 128, 128, 128, 0 }));
    }

    [Test]
    public void StandardUsesFirstDistanceStepAndPreservesLinearPenumbra()
    {
        var grid = new PlanetShadowGrid(new float[360 * 180], 360, 180, -180, -90, 180, 90);
        // At mu = -pitch/2 the ray returns to the receiver's radius after exactly one step.
        double angle = Math.Acos(-Deg / 2);
        Assert.That(grid.Occlusion(Equator(0), Equator(angle), R, Solar, 0), Is.EqualTo(.5).Within(1e-8));
        Assert.That(grid.RenderMask(Frame(), 0), Has.Length.EqualTo(9));
    }

    [Test]
    public void RejectsUnsupportedPrecisionMismatchedGeometryAndCancellation()
    {
        var data = new float[360 * 180];
        var grid = new PlanetShadowGrid(data, 360, 180, -180, -90, 180, 90);
        var frame = Frame();
        var coarse = frame with { Planet = frame.Planet!.Value with { RefineNear = false } };
        var wrong = frame with { Geometry = frame.Geometry with { GridWidth = 361 } };
        foreach (int samples in new[] { -1, 1, 3, 4, 9 }) {
            Assert.Throws<ArgumentOutOfRangeException>(() => grid.RenderMask(frame, samples));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                grid.Occlusion(Vector3.UnitX, Vector3.UnitY, R, Solar, samples));
        }
        Assert.Throws<ArgumentException>(() => grid.RenderMask(coarse, 2));
        Assert.Throws<ArgumentException>(() => grid.RenderMask(wrong, 8));
        Assert.Throws<ArgumentException>(() => grid.RenderMask(frame, new(0, 1, 0, -180, -90, 180, 90), 2));
        Assert.Throws<ArgumentException>(() => grid.Occlusion(Vector3.Zero, Vector3.UnitY, R, Solar, 2));
        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => new PlanetShadowGrid(data, 360, 180, -180, -90, 180, 90, cancelled));
        Assert.Throws<OperationCanceledException>(() => grid.RenderMask(frame, 2, cancelled));
        Assert.Throws<OperationCanceledException>(() => grid.Occlusion(Vector3.UnitX, Vector3.UnitY, R, Solar, 8, cancelled));
    }
}
