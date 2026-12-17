// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;

namespace Zakfo.Unphased.Core;

public readonly record struct SaturnOptions(float Radius, bool Methane, bool Fill, bool Rings,
    bool RingShadow, bool PlanetShadow, bool Draft, bool Grid = false, bool Source = false);

public sealed class SaturnCamera {
    public readonly LunarAtlasGeometry Geometry;
    public readonly Vector3 View, Right, Up, East, Front;
    public readonly float AxisX, AxisY, SolarRadius, Phase;

    public SaturnCamera(LunarAtlasGeometry geometry, float solarRadius, Vector3 view, Vector3 up) {
        Geometry = geometry;
        SolarRadius = solarRadius;
        View = view;
        Front = view.X == 0 && view.Y == 0 ? Vector3.UnitX : Vector3.Normalize(new(view.X,view.Y,0));
        East = new Vector3(-Front.Y, Front.X, 0);
        Right = Vector3.Normalize(Vector3.Cross(up, view));
        Up = Vector3.Cross(view, Right);
        AxisX = Vector3.Dot(East, Right);
        AxisY = -Vector3.Dot(East, Up);
        Phase = MathF.Atan2(Vector3.Cross(View, Geometry.Sun).Length(),
            Vector3.Dot(View, Geometry.Sun)) * (180 / MathF.PI);
    }
}

public sealed class SaturnProjection(SaturnOptions state, SaturnCamera camera,
    Func<int, int, Vector4> sample, SaturnStrip visible, SaturnStrip solar) {
    private static readonly Vector3 Sky = new(.0015f, .0027f, .0052f);
    private static readonly byte[] Srgb = Enumerable.Range(0, 16385).Select(i => {
        double f = i / 16384.0;
        return (byte)Math.Round(255 * (f <= .0031308 ? 12.92*f : 1.055*Math.Pow(f, 1/2.4) - .055));
    }).ToArray();

    public static byte Encode(float x) => Srgb[Math.Clamp((int)(x*16384 + .5f), 0, 16384)];

    private const float R = SaturnGrid.Radius, Outer = 140613f/R;
    private readonly float pixel = 1 / state.Radius;
    private readonly bool mono = state.Methane;

    // A missing pole stays on the opaque ellipsoid. Only the narrow masked strip
    // is eligible for a same-longitude, same-rotation estimate.
    private Vector3 Texel(int x, int y, bool raw) {
        var value = sample((x+1800)%1800, Math.Clamp(y, 0, 899));
        int mask = (int)value.W;
        if (mask == 0 || !raw && mask != 255) return new(-1);
        if (mono) return new(Math.Min(1, value.X / (255f*.51f)));
        return new Vector3(value.X, value.Y, value.Z * 1.24f) / 255;
    }

    private Vector3 Texture(float x, float y, bool raw = false) {
        int col = (int)MathF.Floor(x), row = (int)MathF.Floor(y);
        float fraction = y - row;
        int next = row + 1;
        if (!raw && row is >= 424 and < 452) {
            if (!state.Fill) return new(-1);
            row = 424;
            next = 452;
            fraction = (y - row)/(next - row);
        }
        Vector3 a = Texel(col,row,raw), b = Texel(col+1,row,raw);
        Vector3 c = Texel(col,next,raw), d = Texel(col+1,next,raw);
        if (a.X < 0 || b.X < 0 || c.X < 0 || d.X < 0) return new(-1);
        return Vector3.Lerp(Vector3.Lerp(a,b,x-col), Vector3.Lerp(c,d,x-col), fraction);
    }

    private float CloudShadow(Vector3 position, Vector3 normal, float incidence) {
        var sun = camera.Geometry.Sun;
        float s = MathF.Abs(sun.Z), alpha = camera.SolarRadius;
        if (MathF.Abs(position.Z) > 3.4f*(s+alpha)) return 0;
        // Each sample spans a chord of the solar disc. At equinox some chords
        // illuminate the opposite hemisphere. Never decide this using the camera.
        int steps = state.Draft ? 3 : 7;
        float total = 0, weight = 0;
        Vector3 vertical = Vector3.Normalize(Vector3.UnitZ - sun.Z * sun);
        for (int i = 0; i < steps; i++) {
            float u = (2*i+1f)/steps - 1;
            float w = MathF.Sqrt(1-u*u);
            weight += w;
            var dir = sun + vertical * (alpha*u);
            if (position.Z * dir.Z >= 0) continue;
            float t = -position.Z/dir.Z;
            if (t > Outer + 1) continue;
            var plane = position + t*dir;
            float radius = plane.Length();
            if (radius < .001f) continue;
            // Radial derivative on the local tangent plane, projected to the image.
            Vector3 grad = plane / radius;
            grad.Z = -Vector3.Dot(grad, dir) / dir.Z;
            grad -= normal * (Vector3.Dot(grad, camera.View) / Math.Max(.05f, incidence));
            float footprint = R * MathF.Sqrt(pixel*pixel * grad.LengthSquared() +
                MathF.Pow(t*alpha*2 / (steps*MathF.Abs(dir.Z)), 2));
            float km = radius*R;
            if (km + footprint*.5f < 74657 || km - footprint*.5f > 140613) continue;
            total += w * solar.Average(km, Math.Max(.1f, footprint)).W;
        }
        return total / weight;
    }

    private Vector3 Clouds(Vector3 position, Vector3 normal) {
        float x = MathF.Atan2(normal.Y, normal.X) * (900/MathF.PI);
        if (x < 0) x += 1800;
        float y = 449.5f - MathF.Asin(Math.Clamp(normal.Z, -1, 1)) * (900/MathF.PI);
        var col = Texture(x - .5f, y);
        float mu = Math.Max(0, Vector3.Dot(normal, camera.Geometry.Sun));
        float light = MathF.Pow(mu, .57f);
        // Feather the increasingly sparse polar rows into a neutral, shaded
        // no-data mask. A missing texel always stays masked, including on the night side.
        Vector3 missing = new Vector3(.20f,.21f,.22f) * (.009f + light);
        if (col.X < 0) return missing;
        float coverage = Math.Clamp(Math.Min((y-48)/25, (873-y)/16), 0, 1);
        if (coverage == 0) return missing;
        if (state.RingShadow && mu > 0) {
            float view = Vector3.Dot(normal, camera.View);
            light *= 1 - .93f * CloudShadow(position, normal, view);
        }
        var result = Vector3.Lerp(missing, col * (.006f + light), coverage);
        if (state.Grid) {
            float half = Math.Min(10, pixel * 170);
            if (Math.Abs(MathF.IEEERemainder(x, 75)) < half ||
                Math.Abs(MathF.IEEERemainder(y + .5f, 75)) < half) result = result*.5f + new Vector3(.35f);
        }
        return result;
    }

    private Vector3 Composite(Vector3 behind, float x, float q, float dq, bool disc) {
        if (disc && q <= 0) return behind;
        float radius = MathF.Sqrt(x*x + q*q);
        if (radius < 1 || radius > Outer + .1f) return behind;
        float width = MathF.Sqrt(x*x*pixel*pixel + q*q*dq*dq) / radius;
        var v = visible.Average(radius * R, Math.Max(.1f, width*R));
        if (v.W <= 0) return behind;
        float light = 1;
        if (state.PlanetShadow) {
            var location = camera.East*x + camera.Front*q;
            // The projected pixel can be much larger than the penumbra.
            if (!state.Draft && Vector3.Dot(location, camera.Geometry.Sun) < 0) {
                var stepX = camera.East * (.25f*pixel);
                var stepQ = camera.Front * (.25f*dq);
                float At(Vector3 p) => SaturnGrid.Sunlight(p, camera.Geometry.Sun, camera.SolarRadius);
                light = .25f*(At(location-stepX-stepQ)+At(location+stepX-stepQ)
                             +At(location-stepX+stepQ)+At(location+stepX+stepQ));
            } else light = SaturnGrid.Sunlight(location, camera.Geometry.Sun, camera.SolarRadius);
        }
        // Even the portion in Saturn's shadow still attenuates the background.
        return behind*(1 - v.W) + new Vector3(v.X, v.Y, v.Z) * light;
    }

    private Vector3 Trace(float dx, float dy) {
        float x = dx*camera.AxisX + dy*camera.AxisY;
        float v = dy*camera.AxisX - dx*camera.AxisY;
        Vector3 pos = default, normal = default;
        bool disc = dx*dx + dy*dy <= 1.00001f &&
            SaturnGrid.Intersect(camera.View, dx*camera.Right - dy*camera.Up, out pos, out normal);
        var behind = disc ? Clouds(pos, normal) : Sky;
        float b = camera.View.Z;
        if (!state.Rings || b == 0 || MathF.Abs(v) > Outer*MathF.Abs(b) + pixel*.5f) return behind;
        float q = v/b, dq = pixel/MathF.Abs(b);
        if (dq < .035f) return Composite(behind, x, q, dq, disc);

        // Close to edge-on, a single pixel may contain BOTH arcs. Integrate along
        // the compressed axis and retain the fraction of the footprint off the rings.
        float lo = Math.Max(-Outer, q - dq*.5f), hi = Math.Min(Outer, q + dq*.5f);
        if (hi <= lo) return behind;
        int count = Math.Clamp((int)MathF.Ceiling((hi - lo) / .04f), 2, state.Draft ? 24 : 96);
        float step = (hi - lo)/count;
        var sum = Vector3.Zero;
        for (int i = 0; i < count; i++) sum += Composite(behind, x, lo + (i+.5f)*step, step, disc);
        return behind + (sum - behind*count)*(step/dq);
    }

    public Vector3 Pixel(float dx, float dy) {
        if (state.Source) {
            if (Math.Abs(dx) >= 1 || Math.Abs(dy) >= .5f) return Sky;
            var sample = Texture(899.5f + dx*900, 449.5f + dy*900, true);
            return sample.X < 0 ? new Vector3(.014f,.02f,.03f) : sample;
        }
        float d2 = dx*dx + dy*dy;
        if (d2 > (Outer+.02f)*(Outer+.02f)) return Sky;
        // Supersample the limb where ring/planet ordering can change inside a pixel.
        if (!state.Draft && d2 > .8f && d2 < 1.03f) {
            float p = pixel*.25f;
            return (Trace(dx-p,dy-p) + Trace(dx-p,dy+p) + Trace(dx+p,dy-p) + Trace(dx+p,dy+p)) * .25f;
        }
        return Trace(dx,dy);
    }
}
