// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;

namespace Zakfo.Unphased.Core;

/// <summary>Perspective in body-fixed coordinates. Projected coordinates use apparent disc radii,
/// positive right and down. Preserve single-precision operations at the limb and in raster sampling.</summary>
public readonly struct LunarCamera {
    public Vector3 ViewDirection { get; }
    public Vector3 Up { get; }
    public Vector3 Right { get; }
    public float DistanceRadii => distance;
    private readonly float distance, tangent;

    private LunarCamera(Vector3 view, Vector3 up, double distanceInRadii) {
        ViewDirection = view;
        Up = up;
        Right = Vector3.Cross(up, view);
        distance = (float)distanceInRadii;
        tangent = 1 / MathF.Sqrt(distance * distance - 1);
    }

    public static (double Latitude, double Longitude) GlobeCentre(Vector3 observer,
        double? latitude = null, double? longitude = null) => (
        latitude ?? Math.Asin(Math.Clamp(observer.Z, -1, 1)) * 180 / Math.PI,
        longitude ?? Math.Atan2(observer.Y, observer.X) * 180 / Math.PI);

    // The meridian tangent gives a stable north-up basis even at either pole.
    public static LunarCamera Globe(double latitude, double longitude, double distanceInRadii) =>
        new(Direction(latitude, longitude), Direction(latitude + 90, longitude), distanceInRadii);

    public static LunarCamera FromGeometry(LunarAtlasGeometry geometry, bool horizonUp,
        (double Latitude, double Longitude)? globe = null, double radiusKm = LunarAtlasGeometry.RadiusKm) {
        double distance = geometry.ObserverDistanceKm / radiusKm;
        return globe is { } centre ? Globe(centre.Latitude, centre.Longitude, distance)
            : new LunarCamera(geometry.Observer, horizonUp ? geometry.Horizon : geometry.North, distance);
    }

    public static Vector3 Direction(double latitude, double longitude) {
        double lat = latitude * Math.PI / 180, lon = longitude * Math.PI / 180;
        return new((float)(Math.Cos(lat) * Math.Cos(lon)), (float)(Math.Cos(lat) * Math.Sin(lon)),
            (float)Math.Sin(lat));
    }

    public bool TryProject(Vector3 direction, out Vector2 normalized) {
        float z = Vector3.Dot(direction, ViewDirection);
        float scale = 1 / ((distance - z) * tangent);
        normalized = new(Vector3.Dot(direction, Right) * scale, -Vector3.Dot(direction, Up) * scale);
        return z >= 1 / distance;
    }

    public bool TryNormalAt(float x, float y, out Vector3 normal, out float emission) {
        float r2 = x * x + y * y;
        if (r2 > 1) {
            normal = default;
            emission = 0;
            return false;
        }
        float z = AxialAt(r2);
        normal = ViewDirection * z + (Right * x - Up * y) * ((distance - z) * tangent);
        emission = z - 1 / distance;
        return true;
    }

    public bool MayContainSunAbove(Vector3 sun, float minX, float minY, float maxX, float maxY,
        float minimumIncidence) {
        float nearX = Math.Max(0, Math.Max(minX, -maxX)), nearY = Math.Max(0, Math.Max(minY, -maxY));
        float nearR2 = nearX * nearX + nearY * nearY;
        if (nearR2 > 1 + 1e-6f) return false;
        float farX = Math.Max(Math.Abs(minX), Math.Abs(maxX)), farY = Math.Max(Math.Abs(minY), Math.Abs(maxY));
        float nearZ = AxialAt(Math.Min(1, nearR2)), farZ = AxialAt(Math.Min(1, farX * farX + farY * farY));
        float axial = Vector3.Dot(sun, ViewDirection), x = Vector3.Dot(sun, Right), y = -Vector3.Dot(sun, Up);
        float screen = Math.Max(x * minX, x * maxX) + Math.Max(y * minY, y * maxY);
        // Bound the axial and screen terms separately. A rectangle crossing the limb
        // can overestimate daylight, but the bound must never discard a lit pixel.
        float upper = axial * (axial >= 0 ? nearZ : farZ)
            + screen * ((distance - (screen >= 0 ? farZ : nearZ)) * tangent);
        return upper >= minimumIncidence - 1e-6f;
    }

    private float AxialAt(float radiusSquared) {
        float slope2 = radiusSquared * tangent * tangent;
        return (distance * slope2 + MathF.Sqrt(1 - radiusSquared)) / (1 + slope2);
    }
}
