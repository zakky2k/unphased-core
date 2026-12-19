// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;

namespace Zakfo.Unphased.Core;

/// <summary>CPU shadow coverage on the apparent lunar disc. The host can add relief or a previous preview.</summary>
public static class LunarShadowMask {
    private const float TerminatorPixels = 3;

    public delegate float SurfaceShade(Vector3 normal, float emission, float incidence, float daylight);

    /// <summary>Preview Sun in the plane of the surface normal and local east, in degrees.</summary>
    public static Vector3 PreviewSun(double latitude, double longitude, double altitude) {
        double angle = altitude * Math.PI / 180;
        return LunarCamera.Direction(latitude, longitude) * (float)Math.Sin(angle)
            + LunarCamera.Direction(0, longitude + 90) * (float)Math.Cos(angle);
    }

    /// <summary>Render into a zero-initialized alpha channel starting at its first byte.
    /// Pixel stride is in bytes. Return the number of pixels refined at four subpixel locations.</summary>
    public static int Render(LunarCamera camera, Vector3 sun, ViewerCrop bounds, int width, int height,
        Span<byte> alpha, int pixelStride, bool refineEdges, CancellationToken token,
        bool nightOnly = false, SurfaceShade? surface = null) {
        token.ThrowIfCancellationRequested();
        if (width <= 0 || height <= 0 || pixelStride <= 0 ||
            (long)width * height > (alpha.Length + (long)pixelStride - 1) / pixelStride)
            throw new ArgumentException("Expected one alpha byte per pixel.");
        float dx = (float)(bounds.Width / width), dy = (float)(bounds.Height / height);
        float left = (float)bounds.X, top = (float)bounds.Y;
        float pixel = Math.Max(dx, dy), minimumEmission = MathF.Sqrt(pixel);
        float featherSearch = 2 * TerminatorPixels * (dx + dy);

        for (int y = 0; y < height; y++) {
            token.ThrowIfCancellationRequested();
            float sy = top + (y + .5f) * dy;
            if (Math.Abs(sy) >= 1) continue;
            float half = MathF.Sqrt(1 - sy * sy);
            int start = Math.Max(0, (int)((-half - left) / dx));
            int end = Math.Min(width, (int)((half - left) / dx) + 1);
            for (int x = start; x < end; x++) {
                float sx = left + (x + .5f) * dx;
                alpha[(y * width + x) * pixelStride] = (byte)MathF.Round(255 * Coverage(sx, sy, 1));
            }
        }
        if (!refineEdges) return 0;

        // Read neighbours from the immutable first pass so traversal order cannot change edge selection.
        var coarse = new byte[width * height];
        for (int i = 0; i < coarse.Length; i++) coarse[i] = alpha[i * pixelStride];
        int refined = 0;
        for (int y = 1; y < height - 1; y++) {
            token.ThrowIfCancellationRequested();
            float sy = top + (y + .5f) * dy;
            for (int x = 1; x < width - 1; x++) {
                int i = y * width + x;
                int a = coarse[i];
                if (Math.Abs(a - coarse[i - 1]) < 48 && Math.Abs(a - coarse[i + 1]) < 48 &&
                    Math.Abs(a - coarse[i - width]) < 48 && Math.Abs(a - coarse[i + width]) < 48) continue;
                refined++;
                float sx = left + (x + .5f) * dx;
                float qx = dx * .25f, qy = dy * .25f;
                float sum = Coverage(sx - qx, sy - qy, .5f) + Coverage(sx + qx, sy - qy, .5f)
                    + Coverage(sx - qx, sy + qy, .5f) + Coverage(sx + qx, sy + qy, .5f);
                alpha[i * pixelStride] = (byte)MathF.Round(sum * (255 * .25f));
            }
        }
        return refined;

        float Coverage(float x, float y, float footprint) {
            if (!camera.TryNormalAt(x, y, out var normal, out float emission)) return 0;
            float limb = Math.Clamp((1 - MathF.Sqrt(x * x + y * y)) / (pixel * footprint) + .5f, 0, 1);
            if (nightOnly) return limb;
            float incidence = Vector3.Dot(normal, sun);
            float daylight = incidence <= 0 ? 0 : incidence * Math.Max(emission, minimumEmission) <= featherSearch
                ? Daylight(x, y, incidence) : 1;
            return (surface == null ? 1 - daylight : surface(normal, emission, incidence, daylight)) * limb;
        }

        // Feather only the sunlit side. Measure the gradient over a full pixel even during refinement.
        float Daylight(float x, float y, float incidence) {
            float At(float sx, float sy) => camera.TryNormalAt(sx, sy, out var normal, out _)
                ? Vector3.Dot(normal, sun) : incidence;
            float span = Math.Abs(At(x + dx / 2, y) - At(x - dx / 2, y))
                + Math.Abs(At(x, y + dy / 2) - At(x, y - dy / 2));
            return span > 1e-7f ? SmoothStep(incidence / (TerminatorPixels * span)) : 1;
        }
    }

    public static float SmoothStep(float value) {
        float t = Math.Clamp(value, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
