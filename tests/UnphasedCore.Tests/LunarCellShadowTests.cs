// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;
using NUnit.Framework;
using Zakfo.Unphased.Core;

namespace UnphasedCore.Tests;

public class LunarCellShadowTests
{
    private static TerrainShadowGeometry Camera(Vector3 sun) => new(
        Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, sun,
        -.0005f, -.0005f, .001f, .001f, 220, 1 / MathF.Sqrt(220 * 220 - 1),
        MathF.PI / 360, 12, 1, 1, 360, 180);

    [TestCase(2, 1)]
    [TestCase(2, -1)]
    [TestCase(8, 1)]
    [TestCase(8, -1)]
    public void CrestAcrossTheMeanSphereBisectsTheSun(int samples, int side)
    {
        // The global DEM stores km above the lunar datum. A 10 km sample
        // therefore sits on the mean sphere, two kilometres below the crest.
        // The near slope is steep enough that its apparent elevation is
        // increasing all the way to the post, even including curvature.
        var data = Enumerable.Repeat(10f, 360 * 180).ToArray();
        int centre = side > 0 ? 181 : 178;
        for (int i = centre; i < data.Length; i += 360) data[i] = 12;
        var grid = new PlanetShadowGrid(data, 360, 180, -180, -90, 180, 90);
        const double radius = 1737.4, arc = Math.PI / 120, solar = .00465;
        double horizon = Math.Atan2((radius + 2) * Math.Cos(arc) - radius, (radius + 2) * Math.Sin(arc));
        foreach (double cut in new[] { -1d, -.5, 0, .5, 1 }) {
            double altitude = horizon - cut * solar;
            Vector3 sun = new((float)Math.Sin(altitude), side * (float)Math.Cos(altitude), 0);
            var request = LunarTerrainPolicy.GlobalCellRequest(Camera(sun), -.1f);
            double area = (Math.Acos(-cut) + cut * Math.Sqrt(1 - cut * cut)) / Math.PI;
            Assert.That(grid.RenderMask(request, samples).Single(), Is.EqualTo(255 * area).Within(.51));
        }
    }

    [TestCase(2, 0)]
    [TestCase(8, 0)]
    [TestCase(2, 1)]
    [TestCase(8, 1)]
    [TestCase(2, -1)]
    [TestCase(8, -1)]
    public void CurvatureCanPutTheHorizonInsideALinearSlope(int samples, int pole)
    {
        const double radius = 1737.4, degree = Math.PI / 180, solar = .00465;
        var data = Enumerable.Repeat(10f, 360 * 180).ToArray();
        double approach = pole == 0 ? 0 : .125 * degree;
        Vector3 receiver = Vector3.UnitX, tangent = Vector3.UnitY;
        if (pole == 0) {
            for (int i = 181; i < data.Length; i += 360) data[i] = 11;
        } else {
            // The outgoing meridian lies between unequal seam posts.
            int row = pole > 0 ? 1 : 178;
            data[row * 360] = 10.5f;
            data[row * 360 + 359] = 11.5f;
            var (s, c) = MathF.SinCos((float)approach);
            receiver = new(s, 0, pole * c);
            tangent = new(-c, 0, pole * s);
        }
        var grid = new PlanetShadowGrid(data, 360, 180, -180, -90, 180, 90);
        // The near slope starts half a degree into the outgoing leg. Independently
        // scan its Cartesian cross-section at 65536 intervals. Beyond the post
        // both falling relief and curvature lower the apparent elevation.
        double horizon = 0, crest = 0;
        for (int i = 0; i <= 65536; ++i) {
            double rise = i / 65536d;
            double arc = approach + (.5 + rise) * degree;
            double horizontal = (radius + rise) * Math.Sin(arc);
            double vertical = (radius + rise) * Math.Cos(arc) - radius;
            crest = Math.Atan2(vertical, horizontal);
            horizon = Math.Max(horizon, crest);
        }
        Assert.That(horizon, Is.GreaterThan(crest + .00001));
        double altitude = crest + solar / 2;
        Vector3 sun = receiver * (float)Math.Sin(altitude) + tangent * (float)Math.Cos(altitude);
        var camera = Camera(sun) with {
            Observer = receiver, Right = tangent, Up = Vector3.Cross(receiver, tangent), PeakKm = data.Max()
        };
        var request = LunarTerrainPolicy.GlobalCellRequest(camera, -.1f);
        double cut = (horizon - altitude) / solar;
        double area = (Math.Acos(-cut) + cut * Math.Sqrt(1 - cut * cut)) / Math.PI;
        Assert.That(grid.RenderMask(request, samples).Single(), Is.EqualTo(255 * area).Within(.51));
    }

    [Test]
    public void GlobalFloatRequestDeclinesUnsupportedLayoutAndLighting()
    {
        var camera = Camera(Vector3.UnitY);
        foreach (var other in new[] { camera with { GridWidth = 359 },
            camera with { GridWidth = 23040, GridHeight = 11520 } })
            Assert.Throws<NotSupportedException>(() => LunarTerrainPolicy.GlobalCellRequest(other, -.1f));
        Assert.Throws<ArgumentException>(() => LunarTerrainPolicy.GlobalCellRequest(camera with { PeakKm = -1 }, -.1f));
        Assert.Throws<ArgumentException>(() => LunarTerrainPolicy.GlobalCellRequest(camera, float.NaN));
        Assert.Throws<ArgumentException>(() => LunarTerrainPolicy.GlobalCellRequest(camera, .1f));
    }
}
