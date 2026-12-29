// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Threading.Tasks;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Globalization;
using SkiaSharp;
using static System.Math;
using static Bodies;
record struct V(double X, double Y, double Z) {
    public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
    public V Cross(V b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Sqrt(Dot(this));
    public V Unit => Length > 0 ? this * (1 / Length) : new(0, 0, 1);
    public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V operator *(V a, double b) => new(a.X * b, a.Y * b, a.Z * b);
    public double[] Array => [X, Y, Z];
    public static V From(JsonElement e) => new(e[0].GetDouble(), e[1].GetDouble(), e[2].GetDouble());
}
sealed partial class Scene : IDisposable {
    const double AU = 149597870.7, Day = 86400000, Rad = PI / 180, Epoch = 946728000000;
    readonly float[] samples;
    public readonly Painter Paint;
    record Series(double Start, double Last, double Step, int Count, int Offset);
    readonly Dictionary<string, Series> series = new();
    readonly SKTypeface face = SKTypeface.FromFamilyName("Segoe UI");
    readonly SKFont font;
    readonly SKPaint ink = new() { IsAntialias = true };
    public Scene(string folder, bool software) {
        var root = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(folder, "catalogue.json")));
        if (root.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unsupported orbital catalogue.");
        samples = Packed(Path.Combine(folder, "states.bin"), root.GetProperty("bytes").GetInt32());
        foreach (var kv in root.GetProperty("series").EnumerateObject()) {
            var v = kv.Value;
            double first = DateTimeOffset.Parse(v.GetProperty("start").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();
            double step = v.GetProperty("hours").GetDouble() * 3600000;
            int n = v.GetProperty("count").GetInt32();
            double last = v.TryGetProperty("end", out var e) ? e.GetDouble() : first + (n - 1) * step;
            int offset = v.GetProperty("offset").GetInt32();
            if (n < 2 || offset < 0 || n > (samples.Length - offset) / 6 || step <= 0 || last <= first + (n - 2) * step || last > first + (n - 1) * step)
                throw new InvalidDataException("Invalid orbital series for " + kv.Name);
            series.Add(kv.Name == "Moon" ? "Lunar" : kv.Name, new(first, last, step, n, offset));
        }
        if (!All.Keys.Where(k => k != "Sun").ToHashSet().SetEquals(series.Keys)) throw new InvalidDataException("Body list disagrees with catalogue.");
        Paint = new Painter(folder, software);
        font = new SKFont(face, 12);
    }
    // Interpolate on the original UTC grid, including its shortened final interval.
    V? Relative(Series s, double t) {
        if (t < s.Start || t > s.Last) return null;
        int k = Min(s.Count - 2, (int)Floor((t - s.Start) / s.Step));
        double first = s.Start + k * s.Step, duration = Min(s.Step, s.Last - first), a = (t - first) / duration, b = a * a * (3 - 2 * a);
        double Axis(int j) {
            int i = s.Offset + 6 * k + j;
            return samples[i] * (1 - b) + samples[i + 6] * b + duration / Day * a * (1 - a) * ((1 - a) * samples[i + 3] - a * samples[i + 9]);
        }
        return new V(Axis(0), Axis(1), Axis(2));
    }
    public V? Position(string name, double time) {
        if (name == "Sun") return new V();
        var local = Relative(series[name], time);
        var parent = All[name].Parent;
        return parent == "" ? local : local + Position(parent, time);
    }
    V right, up, toward, center, north, east, zenith;
    double width, height, depth, focal, lat, lon, elev;
    double[][] horizon = [];
    JsonElement? observation;
    V Transform(V v) => new(v.Dot(right), v.Dot(up), v.Dot(toward));
    V Station() {
        double d = (utc - Epoch) / Day, t = d / 36525;
        double sid = ((280.46061837 + 360.98564736629 * d + .000387933 * t * t - t * t * t / 38710000 + lon) % 360) * Rad;
        double s = Sin(lat * Rad), c = Cos(lat * Rad), p = Sin(sid), q = Cos(sid), ob = 23.43928 * Rad;
        V E(double x, double y, double z) => new(x, y * Cos(ob) + z * Sin(ob), -y * Sin(ob) + z * Cos(ob));
        zenith = E(c * q, c * p, s);
        north = E(-s * q, -s * p, c);
        east = E(-p, q, 0);
        const double e = .00669437999014;
        double r = 6378.137 / Sqrt(1 - e * s * s);
        return Position("Earth", utc)!.Value + (zenith * (r + elev / 1000) - E(0, 0, 1) * (r * e * s)) * (1 / AU);
    }
    bool observer;
    // Observer and free cameras share the same J2000 ecliptic frame.
    public void Camera(int w, int h) {
        width = w;
        height = h;
        V? loc = focus == null ? null : Position(focus, utc);
        center = loc ?? new V();
        observer = view == "observer" && loc.HasValue;
        depth = focus != null && !loc.HasValue ? Max(distance, 80) : distance;
        toward = new(Sin(yaw) * Cos(pitch), Cos(yaw) * Cos(pitch), -Sin(pitch));
        right = new(-Cos(yaw), Sin(yaw), 0);
        if (observer) {
            var v = Station() - center;
            depth = v.Length;
            toward = v.Unit;
            if (observation is { } obs) {
                double a = obs.GetProperty("azimuth").GetDouble() * Rad, b = obs.GetProperty("altitude").GetDouble() * Rad;
                toward = (north * Cos(a) + east * Sin(a)) * (-Cos(b)) - zenith * Sin(b);
            }
            var horizontal = zenith.Cross(toward);
            right = horizontal.Length > 1e-8 ? horizontal.Unit : east;
        }
        up = toward.Cross(right);
        focal = Min(w * .86, h) * (observer ? opticalZoom : 1);
    }
    public record Marker(Body B, V Point, double X, double Y, double D, double R);
    // Centroid scale uses axial depth, angular radius uses the full off-axis range.
    public Marker? Project(Body b, V point) {
        var v = Transform(point - center);
        double d = depth - v.Z;
        if (d < depth * .01) return null;
        double scale = focal / d, r = b.Km / AU, len = v.X * v.X + v.Y * v.Y + d * d;
        return new(b, point, width / 2 + v.X * scale, height / 2 - v.Y * scale, d,
            r * focal / Sqrt(Max(.01 * len, len - r * r)) * Pow(2, size / 4.0));
    }
    readonly List<Marker> marks = [];
    readonly Dictionary<string, SKRect> labels = new();
    readonly Dictionary<string, V> points = new();
    readonly List<(string name, float x, float y, double radius, double depth)> spots = [];

    void Sphere(SKCanvas canvas, Marker m) {
        string name = m.B.Name;
        var point = m.Point;
        V n = name == "Saturn" ? new(Sin(.47) * Sin(.2), -Sin(.47) * Cos(.2), Cos(.47)) : new(0, 0, 1);
        V e = n.Cross(new(1, 0, 0)).Unit, p = e.Cross(n);
        if (name == "Earth") {
            double a = (280.46061837 + 360.98564736629 * (utc - Epoch) / Day) * Rad, t = 23.43928 * Rad;
            n = new(0, Sin(t), Cos(t));
            p = new(Cos(a), Sin(a) * Cos(t), -Sin(a) * Sin(t));
            e = n.Cross(p);
        }
        else if (name == "Lunar") {
            p = (points["Earth"] - point).Unit;
            e = n.Cross(p).Unit;
            n = p.Cross(e);
        }
        V light = Transform(point * (-1)).Unit;
        e = Transform(e);
        n = Transform(n);
        p = Transform(p);
        List<double> shadows = [];
        if (name != "Sun" && m.B.Layer != "voyager" && overlays.Contains("shadows")) {
            foreach (var (other, pos) in points) {
                if (other == "Sun" || other == name || All[other].Layer == "voyager") continue;
                V delta = Transform(pos - point) * (AU / m.B.Km);
                double along = delta.Dot(light);
                if (along <= 0) continue;
                double lateral = Sqrt(Max(0, delta.Dot(delta) - along * along)), spread = along * 696340 / (point.Length * AU), r = All[other].Km / m.B.Km;
                if (lateral >= 1 + spread + r) continue;
                shadows.AddRange([delta.X, delta.Y, delta.Z, r, spread]);
                var off = delta - light * along;
                if ((name == "Jupiter" || name == "Saturn") && m.R >= 40 && All[other].Parent == name && off.Dot(off) < 1) {
                    double ht = Sqrt(1 - off.Dot(off));
                    var spot = off + light * ht;
                    if (along > ht && spot.Z > 0) spots.Add((other + " shadow", (float)(m.X + m.R * spot.X), (float)(m.Y - m.R * spot.Y), m.R * (r + spread), m.D));
                }
            }
        }
        if (name == "Lunar" && observation is { } obs && obs.TryGetProperty("lunar", out var lunar) && lunar.ValueKind == JsonValueKind.Object) {
            var o = V.From(lunar.GetProperty("observer"));
            var u = V.From(lunar.GetProperty("up"));
            var a = u.Cross(o);
            var l = V.From(lunar.GetProperty("sun"));
            p = new(a.X, u.X, o.X);
            e = new(a.Y, u.Y, o.Y);
            n = new(a.Z, u.Z, o.Z);
            light = new(a.Dot(l), u.Dot(l), o.Dot(l));
        }
        if (m.B.Layer == "voyager") { e = toward; light = (point * (-1)).Unit; }
        Paint.Draw(canvas, name == "Lunar" ? "Moon" : name, m.X, m.Y, m.R, [.. e.Array, .. n.Array, .. p.Array, .. light.Array], shadows.ToArray(), utc);
    }
    bool Active(Body b) => layers.Contains(b.Layer) && (b.Required == "" || layers.Contains(b.Required)) || b.Name == "Lunar" && focus == "Earth" && layers.Contains("planets");
    void Line(SKCanvas canvas, IEnumerable<V> pts, string color, bool sky = false, float weight = 1, float[]? dash = null) {
        ink.Color = SKColor.Parse(color);
        ink.StrokeWidth = weight;
        using var effect = dash == null ? null : SKPathEffect.CreateDash(dash, 0);
        ink.PathEffect = effect;
        ink.Style = SKPaintStyle.Stroke;
        using var path = new SKPath();
        bool pen = false;
        foreach (var pt in pts) {
            var v = Transform(sky ? pt : pt - center);
            double d = sky ? -v.Z : depth - v.Z;
            if (d < (sky ? .015 : depth * .01)) { pen = false; continue; }
            float x = (float)(width / 2 + v.X * focal / d), y = (float)(height / 2 - v.Y * focal / d);
            if (pen) path.LineTo(x, y); else path.MoveTo(x, y);
            pen = true;
        }
        canvas.DrawPath(path, ink);
        ink.PathEffect = null;
        ink.Style = SKPaintStyle.Fill;
    }
    double Horizon(double a) {
        if (horizon.Length < 2) return 0;
        var i = Array.FindIndex(horizon, v => v[0] > a);
        var lo = i <= 0 ? horizon[^1] : horizon[i - 1];
        var hi = i < 0 ? horizon[0] : horizon[i];
        double span = (hi[0] - lo[0] + 360) % 360;
        return span > 0 ? lo[1] + (hi[1] - lo[1]) * ((a - lo[0] + 360) % 360) / span : lo[1];
    }
    // Keep parent-relative orbits stable when scrubbing sub-percent time steps.
    readonly Dictionary<string, (double First, V[] Points)> guides = new();
    void Guides(SKCanvas canvas) {
        if (observer) {
            var sky = Enumerable.Range(0, 361).Select(i => {
                double a = i * Rad, h = Horizon(i % 360) * Rad;
                return (north * Cos(a) + east * Sin(a)) * Cos(h) + zenith * Sin(h);
            }).ToArray();
            Line(canvas, sky, "#91b5bd", true, 1, [5, 4]);
            ink.Color = SKColor.Parse("#c9e6e8");
            for (int i = 0; i < 4; i++) {
                var v = Transform(sky[i * 90]);
                if (v.Z < -.015) canvas.DrawText("NESW"[i].ToString(), (float)(width / 2 - v.X * focal / v.Z + 5), (float)(height / 2 + v.Y * focal / v.Z - 5) + 4, SKTextAlign.Left, font, ink);
            }
            return;
        }
        if (overlays.Contains("grid")) {
            foreach (var r in new[] { 1, 5, 10, 30, 50, 100 })
                Line(canvas, Enumerable.Range(0, 145).Select(i => new V(r * Cos(i * Tau / 144), r * Sin(i * Tau / 144), 0)), "#365367", false, 1, [2, 4]);
            Line(canvas, [new(-100, 0, 0), default, new(100, 0, 0)], "#4b687b");
            Line(canvas, [new(0, -100, 0), default, new(0, 100, 0)], "#4b687b");
        }
        foreach (var (key, inner, outer, z) in new[] { ("asteroids", 2.1, 3.3, .15), ("kuiper", 30d, 50d, 4d) }) {
            if (!overlays.Contains(key)) continue;
            ink.Color = SKColor.Parse(key == "kuiper" ? "#808eacd6" : "#80b7a283");
            for (int i = 0; i < 360; i++) {
                double a = i * 2.39996323, r = inner + (i * 61 % 359) / 359.0 * (outer - inner);
                if (Project(All["Sun"], new(r * Cos(a), r * Sin(a), z * Sin(i * 3.17))) is { } m) canvas.DrawRect((float)m.X, (float)m.Y, 1.5f, 1.5f, ink);
            }
        }
        foreach (var b in All.Values.Where(Active)) {
            if (!points.ContainsKey(b.Name) || b.Name == "Sun") continue;
            var s = series[b.Name];
            bool ship = b.Layer == "voyager";
            if (!overlays.Contains(ship ? "trails" : "orbits")) continue;
            double span = ship ? utc - s.Start : Min(b.Period * Day, s.Last - s.Start);
            double first = ship ? s.Start : Clamp(utc - span / 2, s.Start, Max(s.Start, s.Last - span));
            V offset = b.Parent == "" ? default : points[b.Parent];
            int steps = ship ? 160 : 144;
            if (ship || !guides.TryGetValue(b.Name, out var guide) || Abs(guide.First - first) > span / 100) {
                guide = (first, Enumerable.Range(0, steps + 1).Select(i => Relative(s, Min(s.Last, first + span * (i / (double)steps)))!.Value).ToArray());
                if (!ship) guides[b.Name] = guide;
            }
            Line(canvas, guide.Points.Select(v => v + offset), b.Name == selected ? "#80aecc" : b.Layer == "planets" ? "#354763" : "#75" + b.Color[1..], false, b.Name == selected ? 1.4f : 1, ship || b.Layer == "comet" ? [4, 4] : null);
        }
    }
    public void Draw(SKCanvas c, int w, int h) {
        Camera(w, h);
        c.Clear(SKColors.Transparent);
        points.Clear();
        marks.Clear();
        labels.Clear();
        spots.Clear();
        foreach (var b in All.Values) if (Position(b.Name, utc) is { } p) points.Add(b.Name, p);
        Guides(c);
        Paint.Shadows = overlays.Contains("shadows");
        Paint.Yaw = yaw;
        Paint.Pitch = pitch;
        Paint.Moving = playing || drag;
        foreach (var b in All.Values.Where(Active)) {
            if (observer && b.Name == "Earth" || !points.TryGetValue(b.Name, out var p) || Project(b, p) is not { } m) continue;
            double ext = Max(2, m.R * (b.Name == "Saturn" ? 140270d / 58232 : 1));
            if (m.X + ext >= 0 && m.Y + ext >= 0 && m.X - ext <= w && m.Y - ext <= h) marks.Add(m);
        }
        marks.Sort((a, b) => b.D.CompareTo(a.D));
        foreach (var m in marks) {
            float x = (float)m.X, y = (float)m.Y, r = (float)m.R;
            if (m.B.Name == selected && (m.B.Layer != "voyager" || r < 11)) {
                ink.Style = SKPaintStyle.Stroke;
                ink.Color = SKColor.Parse("#b7eee8");
                ink.StrokeWidth = 1.5f;
                using var path = new SKPath();
                path.AddCircle(x, y, (float)(m.R + 5));
                c.DrawPath(path, ink);
                ink.Style = SKPaintStyle.Fill;
            }
            if (r < 1.3) { ink.Color = SKColor.Parse(m.B.Color); c.DrawRect((float)(m.X - 1), (float)(m.Y - 1), 2, 2, ink); }
            else if (styleName == "glyph") Paint.Glyph(c, m.B.Name == "Lunar" ? "Moon" : m.B.Name, m.X, m.Y, m.R);
            else Sphere(c, m);
        }
        Paint.EndFrame();
        if (!overlays.Contains("names")) return;
        var occupied = new List<SKRect>();
        foreach (var spot in spots) {
            float x = spot.x, y = spot.y;
            if (x < 0 || y < 0 || x >= w || y >= h || marks.Any(f => f.D < spot.depth && Pow(f.X - x, 2) + Pow(f.Y - y, 2) < f.R * f.R)) continue;
            double gap = Max(12, spot.radius + 6);
            float len = font.MeasureText(spot.name);
            foreach (int dy in new[] { -1, 1, -2, 2 }) {
                float cy = (float)(y + dy * (gap + 6));
                if (cy < 11 || cy > h - 11) continue;
                float left = Clamp((float)(x + (x < w / 2 ? gap : -gap - len)), 5, Max(5, w - len - 5)), rightEdge = left + len;
                if (occupied.Any(z => Abs(z.MidY - cy) < 17 && z.Left < rightEdge + 5 && z.Right > left - 5)) continue;
                if (spots.Any(s => Abs(s.y - cy) < s.radius + 9 && s.x > left - s.radius && s.x < rightEdge + s.radius)) continue;
                float end = Clamp(x, left, rightEdge);
                double t = (spot.radius + 1) / Sqrt(Pow(end - x, 2) + Pow(cy - y, 2));
                using var leader = new SKPath();
                leader.MoveTo((float)(x + t * (end - x)), (float)(y + t * (cy - y)));
                leader.LineTo(end, cy);
                foreach (bool border in new[] { true, false }) {
                    ink.Color = SKColor.Parse(border ? "#0b1321" : "#ffe199");
                    ink.StrokeWidth = border ? 3 : 1;
                    ink.Style = SKPaintStyle.Stroke;
                    c.DrawPath(leader, ink);
                    if (!border) ink.Style = SKPaintStyle.Fill;
                    c.DrawText(spot.name, left, cy + 4, SKTextAlign.Left, font, ink);
                }
                occupied.Add(new(left, cy - 7, rightEdge, cy + 7));
                break;
            }
        }
        foreach (var m in marks.AsEnumerable().Reverse().OrderBy(v => v.B.Parent != "").ThenBy(v => v.B.Name != selected)) {
            if (styleName != "glyph" && marks.Any(f => f.D < m.D && f.B.Layer != "voyager" && Sqrt(Pow(f.X - m.X, 2) + Pow(f.Y - m.Y, 2)) + m.R <= f.R)) continue;
            var text = m.B.Name;
            float len = font.MeasureText(text), y = (float)m.Y;
            float x = (float)(m.X + m.R + 10 + len > w ? m.X - m.R - 8 - len : m.X + m.R + 8);
            if (y < 86 || y > h - 31 || x < 4 || occupied.Any(z => Abs(z.MidY - y) < 15 && z.Left < x + len + 4 && z.Right > x - 4)) continue;
            ink.Color = SKColor.Parse("#0b1321");
            ink.Style = SKPaintStyle.Stroke;
            ink.StrokeWidth = 3;
            c.DrawText(text, x, y + 4, SKTextAlign.Left, font, ink);
            ink.Style = SKPaintStyle.Fill;
            ink.Color = SKColor.Parse(text == selected ? "#b7eee8" : "#dce7fa");
            c.DrawText(text, x, y + 4, SKTextAlign.Left, font, ink);
            labels.Add(text, new SKRect(x, y - 7, x + len, y + 7));
            occupied.Add(labels[text]);
        }

    }
    public void Dispose() { Paint.Dispose(); font.Dispose(); face.Dispose(); ink.Dispose(); }

    // Six float32 values per sample (position and velocity), stored by byte plane.
    static float[] Packed(string path, int length) {
        if (!BitConverter.IsLittleEndian || length <= 0 || length % 24 != 0) throw new InvalidDataException("Invalid ephemeris data.");
        using var zip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        byte[] raw = new byte[length];
        zip.ReadExactly(raw);
        if (zip.ReadByte() != -1) throw new InvalidDataException();
        var result = new float[raw.Length / 4];
        var bytes = MemoryMarshal.AsBytes(result.AsSpan());
        int count = raw.Length / 24;
        for (int p = 0; p < 24; p++) for (int i = 0; i < count; i++) bytes[24 * i + p] = raw[p * count + i];
        return result;
    }
}
