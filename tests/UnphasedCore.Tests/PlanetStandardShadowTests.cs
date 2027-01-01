// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;
using NUnit.Framework;
using Zakfo.Unphased.Core;

namespace UnphasedCore.Tests;

public class PlanetStandardShadowTests
{
    private const float R = 3396.19f, Solar = .003f;

    [TestCase(-.5)]
    [TestCase(.5)]
    public void FullFrameMeasuresCircularDiscAreaAtTheFirstChord(double cut)
    {
        const float pitch = MathF.PI / 180;
        // On a level sphere the first sample has the largest margin. Choose
        // the incidence near a half-disc cut and evaluate the ray radius directly.
        double mu = -.5 * pitch - cut * Solar, horizontal = Math.Sqrt(1 - mu * mu);
        double distance = R * (double)pitch;
        double radius = Math.Sqrt(Math.Pow(R + distance * mu, 2) + Math.Pow(distance * horizontal, 2));
        double u = (R - radius) / (distance * Solar * horizontal);
        double covered = (Math.Acos(-u) + u * Math.Sqrt(1 - u * u)) / Math.PI;
        var grid = new PlanetShadowGrid(new float[360 * 180], 360, 180, -180, -90, 180, 90);
        var frame = new TerrainShadowRequest(new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            new((float)mu, (float)horizontal, 0), -.0001f, -.0001f, .0002f, .0002f,
            1e5f, 1e-5f, pitch, 0, 1, 1, 360, 180),
            new(Solar, 0, true, -.035f, R, true, -180, -90, 180, 90), null);
        Assert.That(grid.RenderMask(frame, 0)[0], Is.EqualTo(Math.Round(255 * covered)).Within(1));
    }

    [TestCase(1)]
    [TestCase(-1)]
    public void FullFrameVisitsNarrowCrestBetweenFixedSteps(int direction)
    {
        // One post 5.5 pitches from the receiver. At 5.1 km its 130 m crest
        // clears the upper solar limb (~111 m), but both half-height flanks
        // stay below the lower limb at the adjacent whole steps.
        const int width = 128;
        const float pitch = 2 * MathF.PI / 180 / width;
        float[] data = new float[2 * width];
        int crest = direction > 0 ? 69 : 58;
        data[crest] = data[width + crest] = .13f;
        var grid = new PlanetShadowGrid(data, width, 2, -1, -1, 1, 1);
        var frame = new TerrainShadowRequest(new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ,
            new(.018f, direction * MathF.Sqrt(1 - .018f * .018f), 0), -.0001f, -.0001f, .0002f, .0002f,
            1e5f, 1e-5f, pitch, .13f, 1, 1, width, 2),
            new(Solar, 0, false, -.035f, R, true, -1, -1, 1, 1), null);
        Assert.That(grid.RenderMask(frame, 0)[0], Is.EqualTo(255));
        var preview = frame with { Planet = frame.Planet!.Value with { RefineNear = false } };
        Assert.That(grid.RenderMask(preview, 0)[0], Is.Zero);
        var holes = new float[2 * width];
        holes[crest] = holes[width + crest] = float.NaN;
        var missing = new PlanetShadowGrid(holes, width, 2, -1, -1, 1, 1);
        Assert.That(missing.RenderMask(frame, 0)[0], Is.Zero);
    }
}
