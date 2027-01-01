// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Numerics;
using Direction = (double X, double Y, double Z);

namespace Zakfo.Unphased.Core;

/// <summary>CPU solar occlusion on a spherical body's pixel-centred, equirectangular height grid.</summary>
/// <remarks>Heights and radii are in kilometres. The caller must keep the row-major, north-first
/// heights unchanged for the lifetime of the grid. Non-finite heights denote missing coverage.</remarks>
public sealed class PlanetShadowGrid
{
    private const double Radians = Math.PI / 180;
    private readonly ReadOnlyMemory<float> heights;
    private readonly int columns, rows;
    private readonly double west, south, east, north, dx, dy, period, northPole, southPole, minHeight, peak;
    private readonly bool global;

    /// <summary>Bounds are outer edges in degrees, increasing eastwards and northwards.</summary>
    public PlanetShadowGrid(ReadOnlyMemory<float> heightsKm, int width, int height,
        double west, double south, double east, double north, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (width < 1 || height < 1 || (long)width * height != heightsKm.Length)
            throw new ArgumentException("Expected one height per grid sample.", nameof(heightsKm));
        if (!(west >= -360 && west < east && east <= 360 && east - west <= 360.15 &&
              south >= -90.075 && south < north && north <= 90.075))
            throw new ArgumentException("Invalid planetary grid bounds.");
        (heights, columns, rows) = (heightsKm, width, height);
        (this.west, this.south, this.east, this.north) = (west, south, east, north);
        global = east - west >= 359.925;
        dx = (east - west) * Radians / width;
        dy = (north - south) * Radians / height;
        period = Math.Tau / dx;
        northPole = (north - 90) * Radians / dy - .5;
        southPole = (north + 90) * Radians / dy - .5;
        if (!double.IsFinite(period + Math.PI / dy))
            throw new ArgumentException("Unrepresentable planetary grid spacing.");
        var data = heights.Span;
        // The enclosing sphere must bound this exact grid, including all-negative maps.
        for (int i = 0; i < data.Length; ++i) {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            if (!float.IsFinite(data[i])) continue;
            peak = Math.Max(peak, data[i]);
            minHeight = Math.Min(minHeight, data[i]);
        }
    }

    /// <summary>Fraction of the Sun hidden, from zero to one. Solar radius is angular, in radians.
    /// Use zero for the standard fixed-distance march, two or eight for cell traversal.</summary>
    public double Occlusion(Direction normal, Direction sun, double radiusKm, double solarRadius,
        int samplesPerCell, CancellationToken token = default)
    {
        Validate(radiusKm, solarRadius, samplesPerCell);
        return Trace(Unit(normal), Unit(sun), radiusKm, solarRadius, samplesPerCell,
            Math.Max(.00001, Math.Min(dx, dy)), -.035, token);
    }

    /// <inheritdoc cref="Occlusion(ValueTuple{double,double,double}, ValueTuple{double,double,double}, double, double, int, CancellationToken)"/>
    public float Occlusion(Vector3 normal, Vector3 sun, double radiusKm, double solarRadius,
        int samplesPerCell, CancellationToken token = default) =>
        (float)Occlusion(Xyz(normal), Xyz(sun), radiusKm, solarRadius, samplesPerCell, token);

    /// <summary>Render a row-major occlusion mask, 0 clear to 255 obscured, using the request camera.
    /// Standard (zero) uses projected chords for full resolution and fixed steps for previews.</summary>
    public byte[] RenderMask(TerrainShadowRequest request, int samplesPerCell, CancellationToken token = default)
    {
        var view = request.Geometry.Observer;
        return RenderMask(request, new(view.X, view.Y, view.Z, west, south, east, north), samplesPerCell, token);
    }

    /// <summary>Preserve camera and solar direction at regional edges and exact pole crossings.</summary>
    public byte[] RenderMask(TerrainShadowRequest request, VulkanTerrain.PlanetOrigin origin,
        int samplesPerCell, CancellationToken token = default, Direction? preciseSun = null)
    {
        token.ThrowIfCancellationRequested();
        request.Pack(stackalloc float[TerrainShadowRequest.ConstantCount]);
        var g = request.Geometry;
        if (request.Planet is not { } settings || request.Lunar != null ||
            g.GridWidth != columns || g.GridHeight != rows || (long)g.Width * g.Height > 9_000_000 ||
            settings.WrapLongitude != global || (samplesPerCell != 0 && !settings.RefineNear))
            throw new ArgumentException("Expected a matching planetary frame and full resolution for cell traversal.");
        if ((float)origin.X != g.Observer.X || (float)origin.Y != g.Observer.Y || (float)origin.Z != g.Observer.Z ||
            origin.West != west || origin.South != south || origin.East != east || origin.North != north ||
            (float)west != settings.West || (float)south != settings.South ||
            (float)east != settings.East || (float)north != settings.North)
            throw new ArgumentException("Inconsistent planetary origin.");
        Validate(settings.RadiusKm, settings.SolarRadius, samplesPerCell);
        var observer = Unit((origin.X, origin.Y, origin.Z));
        // A float round trip of an exact meridian can introduce a real but
        // unintended eastward component at a pole. Keep true near misses distinct.
        var source = preciseSun ?? Xyz(g.Sun);
        if ((float)source.X != g.Sun.X || (float)source.Y != g.Sun.Y || (float)source.Z != g.Sun.Z)
            throw new ArgumentException("Inconsistent solar direction.", nameof(preciseSun));
        var sun = Unit(source);
        double step = g.RayStep * (settings.RefineNear ? 1 : 3);
        bool chords = samplesPerCell == 0 && settings.RefineNear;
        var camera = chords ? ChordCamera.From(g.Observer, origin, columns, rows) : default;

        double Shade(double column, double row)
        {
            if (chords) return PlanetaryCast(camera, g, settings, (float)column, (float)row, token);
            double x = g.Left + (column + .5) * g.StepX;
            double y = g.Top + (row + .5) * g.StepY;
            double r2 = x*x + y*y;
            if (r2 > 1) return 0;
            double scale = r2 * g.TangentScale * g.TangentScale;
            double axial = (g.DistanceRadii * scale + Math.Sqrt(1 - r2)) / (1 + scale);
            double lateral = (g.DistanceRadii - axial) * g.TangentScale;
            var p = Unit((observer.X * axial + (g.Right.X * x - g.Up.X * y) * lateral,
                          observer.Y * axial + (g.Right.Y * x - g.Up.Y * y) * lateral,
                          observer.Z * axial + (g.Right.Z * x - g.Up.Z * y) * lateral));
            return Trace(p, sun, settings.RadiusKm, settings.SolarRadius, samplesPerCell, step, settings.Twilight, token);
        }

        var centres = new byte[g.Width * g.Height];
        var options = new ParallelOptions { CancellationToken = token };
        Parallel.For(0, g.Height, options, y => {
            for (int x = 0; x < g.Width; ++x)
                centres[y * g.Width + x] = (byte)Math.Round(255 * Shade(x, y));
        });
        if (g.Width < 3 || g.Height < 3) return centres;
        // Match the native two-pass filter. All decisions use the immutable centre
        // bytes. Average the four new rays before rounding the final byte.
        var result = (byte[])centres.Clone();
        Parallel.For(1, g.Height - 1, options, y => {
            for (int x = 1; x < g.Width - 1; ++x) {
                int i = y * g.Width + x;
                int a = centres[i];
                if (Math.Abs(a - centres[i - 1]) < 48 && Math.Abs(a - centres[i + 1]) < 48 &&
                    Math.Abs(a - centres[i - g.Width]) < 48 && Math.Abs(a - centres[i + g.Width]) < 48) continue;
                double total = Shade(x - .25, y - .25) + Shade(x + .25, y + .25)
                             + Shade(x - .25, y + .25) + Shade(x + .25, y - .25);
                result[i] = (byte)Math.Round(255 * .25 * total);
            }
        });
        return result;
    }

    private void Validate(double radius, double solar, int divisions)
    {
        if (!double.IsFinite(radius) || radius + minHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(radius));
        if (!(solar > 0 && solar < Math.PI / 4)) throw new ArgumentOutOfRangeException(nameof(solar));
        if (divisions is not (0 or 2 or 8)) throw new ArgumentOutOfRangeException(nameof(divisions));
    }

    private static Direction Xyz(Vector3 v) => (v.X, v.Y, v.Z);

    private static Direction Unit(Direction p)
    {
        double length = Math.Sqrt(p.X*p.X + p.Y*p.Y + p.Z*p.Z);
        if (!(length > 0 && double.IsFinite(length))) throw new ArgumentException("Expected a finite direction.");
        return (p.X / length, p.Y / length, p.Z / length);
    }

    private static double Wrap(double value, double span) => value - span * Math.Floor(value / span);
    private static double Snap(double x) => Math.Abs(x - Math.Round(x)) < 1e-8 ? Math.Round(x) : x;
    private static double Curve(double t) { double s = Math.Sin(.5 * t); return 2 * s * s; }
    private static double Clamp(double x) => Math.Clamp(x, 0, 1);

    private readonly record struct Patch(double A, double B, double C, double D)
    {
        internal bool Valid => double.IsFinite(A + B + C + D);
        internal double Mixed => D - C - B + A;
        internal double Height(double u, double v) => A + u * (B - A) + v * (C - A + u * Mixed);
    }

    private Patch Corners(int col, int row)
    {
        int Column(int x) => global ? (x % columns + columns) % columns : Math.Clamp(x, 0, columns - 1);
        int left = Column(col), right = Column(col + 1);
        int top = Math.Clamp(row, 0, rows - 1) * columns, bottom = Math.Clamp(row + 1, 0, rows - 1) * columns;
        var data = heights.Span;
        return new(data[top + left], data[top + right], data[bottom + left], data[bottom + right]);
    }

    private double Sample(double x, double y, bool cell = false)
    {
        if ((!global && (x < -.5 || x > columns - .5)) || y < -.5 || y > rows - .5) return double.NaN;
        // The outside half-cell repeats the edge post. Keep its actual
        // address until Corners clamps each index, otherwise a missing
        // interior neighbour can invalidate a valid boundary receiver.
        if (!cell) {
            if (!global) x = Math.Clamp(x, 0, columns - 1);
            y = Math.Clamp(y, 0, rows - 1);
        }
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
        return Corners(i, j).Height(x - i, y - j);
    }

    private double Trace(Direction p, Direction sun, double radius, double solar, int divisions,
        double step, double twilight, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        double mu = p.X * sun.X + p.Y * sun.Y + p.Z * sun.Z;
        if (mu <= twilight || mu >= .7) return 0;
        double axis = Math.Sqrt(p.X*p.X + p.Y*p.Y);
        bool polar = axis < 1e-14;
        // The outgoing solar meridian defines the address of an exact pole receiver.
        double lon = polar ? Math.Atan2(sun.Y, sun.X) : Math.Atan2(p.Y, p.X);
        double x = Snap(Wrap(lon - west * Radians, Math.Tau) / dx - .5);
        double y = Snap((north * Radians - Math.Atan2(p.Z, axis)) / dy - .5);
        double z = Sample(x, y, divisions != 0);
        if (!double.IsFinite(z)) return 0;
        double cosine = Math.Sqrt(Math.Max(0, 1 - mu*mu));
        if (cosine < 1e-6) return 0;
        if (divisions == 0)
            return Standard(p, sun, radius, solar, step, mu, cosine, z, token);
        double altitude = Math.Atan2(mu, cosine), lower = altitude - solar;
        double room = (peak - z) / (radius + peak);
        double stop = 2 * Math.Asin(Math.Sqrt(Clamp(.5 * (Curve(lower) + room * Math.Cos(lower))))) - lower;
        if (stop <= 1e-12) return 0;
        var (sl, cl) = Math.SinCos(lon);
        bool meridian = polar || Math.Abs(p.X * sun.Y - p.Y * sun.X) <= 1e-13 * axis;
        double e = meridian ? 0 : (cl * sun.Y - sl * sun.X) / cosine;
        double n = (axis * sun.Z - p.Z * (cl * sun.X + sl * sun.Y)) / cosine;
        var path = new Track(axis, p.Z, e, n, dx, dy, radius, z, divisions);
        double best = Traverse(path, x, y, meridian, stop, Math.Tan(lower), Math.Tan(altitude + solar), token);
        double cut = Math.Clamp((Math.Atan(best) - altitude) / solar, -1, 1);
        return Clamp(.5 + (Math.Asin(cut) + cut * Math.Sqrt(1 - cut * cut)) / Math.PI);
    }

    // Mirror the full-resolution planet constants and camera-relative projection.
    // Keep the offset from the view centre separate until after angular projection.
    private readonly record struct ChordCamera(Vector3 View, Vector2 Centre, Vector2 Scale)
    {
        internal static ChordCamera From(Vector3 view, VulkanTerrain.PlanetOrigin origin, int width, int height)
        {
            double lon = Math.Atan2(origin.Y, origin.X);
            double lat = Math.Atan2(origin.Z, Math.Sqrt(origin.X * origin.X + origin.Y * origin.Y));
            double sx = width * (180 / Math.PI) / (origin.East - origin.West);
            double sy = height * (180 / Math.PI) / (origin.North - origin.South);
            double x = Math.IEEERemainder(lon - origin.West * Math.PI / 180, Math.Tau) * sx;
            double y = (origin.North * Math.PI / 180 - lat) * sy;
            return new(view, new((float)x, (float)y), new((float)sx, (float)sy));
        }

        internal Vector2 Project(Vector3 offset, int width, bool wrap)
        {
            var v = new Vector2(View.X, View.Y);
            var o = new Vector2(offset.X, offset.Y);
            float h = v.Length(), dot = Vector2.Dot(v, o);
            float dh = (2 * dot + o.LengthSquared()) / Math.Max(1e-10f, h + (v + o).Length());
            float dy = MathF.Atan2(h * offset.Z - View.Z * dh, 1 + View.Z * offset.Z + h * dh);
            float dx = h < .00001f
                ? MathF.Atan2(v.Y + o.Y, v.X + o.X) - MathF.Atan2(v.Y, v.X)
                : MathF.Atan2(v.X * o.Y - v.Y * o.X, h * h + dot);
            var q = Centre + new Vector2(dx, -dy) * Scale;
            float full = MathF.Tau * Scale.X, gap = wrap ? 0 : .5f * (full - width);
            q.X -= MathF.Floor((q.X + gap) / full) * full;
            return q - new Vector2(.5f);
        }
    }

    // Planet.wgsl planetaryCast and Shadow.wgsl traceChord. Evaluate all chords
    // directly here. The GPU's conservative block-peak skip is only an acceleration.
    private float PlanetaryCast(in ChordCamera camera, in TerrainShadowGeometry g, in PlanetShadowSettings settings,
        float column, float row, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        float x = g.Left + (column + .5f) * g.StepX, y = g.Top + (row + .5f) * g.StepY;
        float r2 = x * x + y * y;
        if (r2 > 1) return 0;
        float scale = r2 * g.TangentScale * g.TangentScale;
        float axial = (g.DistanceRadii * scale + MathF.Sqrt(1 - r2)) / (1 + scale);
        var lateral = (g.Right * x - g.Up * y) * ((g.DistanceRadii - axial) * g.TangentScale);
        var n = g.Observer * axial + lateral;
        float mu = Vector3.Dot(n, g.Sun);
        if (mu <= settings.Twilight || mu >= .7f) return 0;
        var offset = lateral + g.Observer * (axial - 1);
        var start = camera.Project(offset, columns, global);
        float local = (float)Sample(start.X, start.Y);
        if (!float.IsFinite(local)) return 0;
        float radius = settings.RadiusKm, origin = radius + local;
        float cosine = MathF.Sqrt(Math.Max(0, 1 - mu * mu));
        float pitch = g.RayStep * radius, slope = settings.SolarRadius * cosine, lower = mu - slope;
        float reach = Math.Min(.15f * radius, MathF.Sqrt(origin * origin * lower * lower +
            2 * origin * Math.Max(0, g.PeakKm - local)) - origin * lower + pitch);
        float axis = new Vector2(n.X, n.Y).Length();
        float first = pitch, floor = Math.Max(.03f, Math.Max(g.StepX, g.StepY) * .5f * radius);
        if (global && floor < pitch) {
            var east = new Vector3(-n.Y, n.X, 0) / Math.Max(.001f, axis);
            var toward = (g.Sun - n * mu) / cosine;
            float cell = radius * MathF.Tau / columns;
            float horizontal = cell * axis / Math.Max(.001f, Math.Abs(Vector3.Dot(toward, east)));
            float vertical = cell / Math.Max(.001f, Math.Abs(Vector3.Dot(toward, Vector3.Cross(n, east))));
            first = Math.Clamp(Math.Min(horizontal, vertical), floor, pitch);
        }

        float Margin(Vector2 point, float distance)
        {
            float sample = (float)Sample(point.X, point.Y);
            if (!float.IsFinite(sample)) return -1;
            float delta = distance * (2 * origin * mu + distance);
            float rise = delta / (MathF.Sqrt(origin * origin + delta) + origin);
            return (sample - local - rise) / (distance * slope);
        }

        var p = camera.Project(offset + g.Sun * (first / origin), columns, global);
        float deepest = Math.Max(-1, Margin(p, first));
        float chunk = Math.Clamp(.0005f * radius * axis, pitch * .5f, 8 * pitch);
        static float Next(float v, float delta, float speed) => delta == 0 ? 2 :
            (delta > 0 ? 1 - (v - MathF.Floor(v)) : v - MathF.Floor(v)) / speed;
        for (float d = first; d < reach && deepest < 1; d += chunk) {
            token.ThrowIfCancellationRequested();
            float span = Math.Min(chunk, reach - d);
            var raw = camera.Project(offset + g.Sun * ((d + span) / origin), columns, global);
            var end = raw;
            if (global && Math.Abs(end.X - p.X) > columns * .5f)
                end.X -= MathF.Round((end.X - p.X) / columns) * columns;
            if (!global && ((end.X > columns - .5f && p.X > columns - .5f) || (end.X < -.5f && p.X < -.5f))) break;
            var delta = end - p;
            float At(float t) => Margin(p + t * delta, d + t * span);
            if (global && d < 4 * pitch && span <= pitch)
                for (int i = 1; i < 4; ++i) deepest = Math.Max(deepest, At(.25f * i));
            var speed = Vector2.Max(Vector2.Abs(delta), new Vector2(1e-8f));
            float nx = Next(p.X, delta.X, speed.X), ny = Next(p.Y, delta.Y, speed.Y), previous = 0;
            for (int i = 0; i < 32 && deepest < 1; ++i) {
                float at = Math.Min(1, Math.Min(nx, ny));
                deepest = Math.Max(deepest, At(at));
                if ((at - previous) * Math.Min(speed.X, speed.Y) > .2f)
                    deepest = Math.Max(deepest, At((at + previous) * .5f));
                if (at >= 1) break;
                previous = at;
                if (nx <= ny) nx += 1 / speed.X;
                else ny += 1 / speed.Y;
            }
            p = raw;
        }
        if (deepest >= 1) return 1;
        if (deepest <= -1) return 0;
        return .5f + (MathF.Asin(deepest) + deepest * MathF.Sqrt(1 - deepest * deepest)) / MathF.PI;
    }

    private double Standard(Direction p, Direction sun, double radius, double solar, double step,
        double mu, double cosine, double z, CancellationToken token)
    {
        double start = radius + z, shade = 0, pitch = radius * step;
        for (double d = pitch; d < .15 * radius; d += pitch) {
            token.ThrowIfCancellationRequested();
            double x = start * p.X + d * sun.X, y = start * p.Y + d * sun.Y, w = start * p.Z + d * sun.Z;
            double r = Math.Sqrt(x*x + y*y + w*w), half = d * solar * cosine;
            if (r - radius > peak + half && d + start * mu > 0) break;
            double h = Sample(Wrap(Math.Atan2(y, x) - west * Radians, Math.Tau) / dx - .5,
                              (north * Radians - Math.Asin(Math.Clamp(w / r, -1, 1))) / dy - .5);
            if (!double.IsFinite(h)) continue;
            shade = Math.Max(shade, .5 + (h - (r - radius)) / (2 * half));
            if (shade >= 1) return 1;
        }
        return shade;
    }

    // Solve the latitude crossing for tan(arc/2), choosing the root on this side of the turn.
    private static double RowExit(double axis, double pole, double b, double latitudeDelta, int sign)
    {
        double diff = axis * Math.Sin(latitudeDelta) - pole * Curve(latitudeDelta);
        double sum = 2 * pole + diff, disc = b*b - diff * sum;
        if (disc < 0) return double.PositiveInfinity;
        double root = sign * Math.Sqrt(disc);
        double t = b * sign <= 0 ? diff / (b - root) : (b + root) / sum;
        return t > 0 && double.IsFinite(t) ? 2 * Math.Atan(t) : double.PositiveInfinity;
    }

    private readonly record struct Track(double Axis, double Pole, double E, double N,
        double Dx, double Dy, double Radius, double Z, int Divisions)
    {
        // Apparent slope and derivative sign in one bilinear patch. Keeping height
        // differences separate from the planetary radius preserves near-field detail.
        internal (double Slope, double Sign) Sample(Patch h, double x0, double y0, int sy, double t)
        {
            var (sn, cs) = Math.SinCos(t);
            double east = E * sn, radial = Axis * cs - N * Pole * sn;
            double rho = Math.Max(1e-20, Math.Sqrt(radial*radial + east*east));
            double dr = radial > 0 ? east * east / (rho + radial) : rho - radial;
            double u = Clamp((E == 0 ? 0 : Math.Atan2(east, radial) / Dx) - x0);
            double v = Clamp((E == 0 ? sy * t : -Math.Atan2(N * sn - Pole * dr, cs + Axis * dr)) / Dy - y0);
            double level = h.Height(u, v);
            // A meridian keeps its column on each leg. At the pole the row
            // velocity reverses without dividing by the vanishing parallel.
            double rate = E == 0 ? (h.C - h.A + h.Mixed * u) * sy / Dy
                : (h.B - h.A + h.Mixed * v) * Axis * E / (Dx * rho * rho)
                + (h.C - h.A + h.Mixed * u) * (Pole * sn - Axis * N * cs) / (Dy * rho);
            double curvature = Curve(t);
            return (((level - Z) / (Radius + level) - curvature) / sn,
                    rate * sn - (Radius + level) * ((level - Z) / (Radius + Z) + curvature));
        }

        internal double Obstruction(Patch h, double x0, double y0, int sy, double start, double end,
            bool entering, double best, double full, CancellationToken token)
        {
            if (!h.Valid) return best;
            if (start == 0) {
                double slope = (h.B - h.A - h.Mixed * y0) * (E == 0 ? 0 : E / (Dx * Axis))
                             - (h.C - h.A - h.Mixed * x0) * N / Dy;
                best = Math.Max(best, slope / (Radius + Z));
            }
            if (end <= start || best >= full) return best;
            double ceiling = Math.Max(Math.Max(h.A, h.B), Math.Max(h.C, h.D));
            double nearest = Math.Clamp(Math.Atan(-best), start, end);
            double required = Curve(nearest) + best * Math.Sin(nearest);
            if (ceiling - Z < (Radius + ceiling) * required - 1e-9) return best;
            for (int i = entering && start > 0 ? 0 : 1; i <= Divisions; ++i) {
                double t = start + (end - start) * i / Divisions;
                best = Math.Max(best, Sample(h, x0, y0, sy, t).Slope);
            }
            if (best >= full) return best;
            // Curvature can put the apparent maximum between grid posts even
            // on a linear equatorial slope. Use the gradient inside this patch.
            double lo = start > 0 ? start : end / 1024, hi = end;
            if (Sample(h, x0, y0, sy, lo).Sign <= 0 || Sample(h, x0, y0, sy, hi).Sign >= 0) return best;
            for (int i = 0; i < (Divisions == 2 ? 7 : 9); ++i) {
                token.ThrowIfCancellationRequested();
                double mid = (lo + hi) / 2;
                var test = Sample(h, x0, y0, sy, mid);
                best = Math.Max(best, test.Slope);
                if (test.Sign > 0) lo = mid;
                else hi = mid;
            }
            return best;
        }
    }

    private double Traverse(Track path, double x, double y, bool meridian, double stop,
        double best, double full, CancellationToken token)
    {
        double b = path.Axis * path.N;
        int sx = path.E < 0 ? -1 : 1, sy = b > 0 || (b == 0 && path.Pole < 0) ? -1 : 1;
        int col = (int)Math.Floor(x) - (sx < 0 && x == Math.Floor(x) ? 1 : 0);
        int row = (int)Math.Floor(y) - (sy < 0 && y == Math.Floor(y) ? 1 : 0);
        double turn = path.Pole * b > 0 ? Math.Atan2(Math.Abs(b), Math.Abs(path.Pole)) : double.PositiveInfinity;
        double arc = 0;
        bool entering = false, split = global && Math.Abs(period - columns) > 1e-8;
        for (long remaining = columns + 2L * rows + 6; remaining > 0; --remaining) {
            token.ThrowIfCancellationRequested();
            int edgeX = col + (sx > 0 ? 1 : 0), edgeY = row + (sy > 0 ? 1 : 0);
            bool outX = !global && (edgeX < 0 || edgeX >= columns);
            bool outY = (edgeY < 0 && north < 90) || (edgeY >= rows && south > -90);
            bool seam = split && (edgeX < 0 || edgeX >= period - .5);
            double next = split ? Math.Clamp(edgeX, -.5, period - .5)
                        : outX ? Math.Clamp(edgeX, -.5, columns - .5) : edgeX;
            double delta = Math.Abs(next - x) * dx;
            // A non-meridional great circle cannot reach the opposite longitude
            // in less than half an orbit. atan2 beyond it returns a past crossing.
            double tx = meridian || delta >= Math.PI ? double.PositiveInfinity : Math.Atan2(path.Axis * Math.Sin(delta),
                Math.Abs(path.E) * Math.Cos(delta) + path.N * path.Pole * Math.Sin(delta));
            double offset = ((outY ? Math.Clamp(edgeY, -.5, rows - .5) : edgeY) - y) * dy;
            double ty = !outY && (edgeY < northPole || edgeY > southPole) ? double.PositiveInfinity
                      : meridian ? Math.Abs(offset) : RowExit(path.Axis, path.Pole, b, -offset, sy);
            double end = Math.Min(Math.Min(tx, ty), Math.Min(turn, stop));
            if (end < arc - 1e-9) throw new InvalidOperationException("Non-monotone terrain crossing.");
            end = Math.Max(arc, end);
            best = path.Obstruction(Corners(col, row), col - x, row - y, sy, arc, end, entering, best, full, token);
            if (best >= full || end >= stop || (outX && tx <= end) || (outY && ty <= end)) return best;

            arc = end;
            entering = false;
            if (tx <= end) {
                col += sx;
                if (seam) {
                    // Wrap in physical degrees, preserving the published pitch and both seam limits.
                    x -= sx * period;
                    col = sx > 0 ? -1 : (int)Math.Ceiling(period - .5) - 1;
                    entering = true;
                }
            }
            if (ty <= end && ty < turn) row += sy;
            if (turn <= end) {
                if (meridian) {
                    // A pole transit changes meridians instantaneously at the same ray distance.
                    y = 2 * (path.Pole > 0 ? northPole : southPole) - y;
                    x = Wrap(x + .5 + period / 2, period) - .5;
                    if (!global && x > columns - .5) return best;
                    col = (int)Math.Floor(x);
                    entering = true;
                }
                sy = -sy;
                turn = double.PositiveInfinity;
            }
        }
        throw new InvalidOperationException("Unresolved planetary terrain crossing.");
    }
}
