// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using static System.Math;
using static Bodies;
using System.Text.Json;
using System.Diagnostics;
sealed partial class Scene {
    const long Start = -2208988800000, End = 4133980740000;
    const string DefaultSite = "Set the observing site in N.I.N.A. Using 0° N, 0° E.";
    string siteLabel = DefaultSite, message = "";
    public long utc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    string? focus, selected;
    string view = "whole", styleName = "sphere", unit = "day";
    double yaw = -.25, pitch = .88, distance = 80, opticalZoom = 1, observerOpticalLimit = 160;
    bool autoFitWhole = true, playing, drag, connected;
    double Limit => 2.2 * All[focus ?? "Sun"].Km / AU;
    static readonly double ZoomStep = Log(2) / 8;
    int rate = 10, revision, size;
    long clock;
    HashSet<string> layers = ["planets"], overlays = ["names", "orbits", "trails", "shadows"];
    List<long> ticks = [];
    public Action<string> Post = delegate { };
    public HashSet<string> Destinations = [];
    public string Scheme = "Default";
    public bool Dirty = true;
    public bool NeedsFrame => Dirty || playing;
    void Send(object state) => Post(JsonSerializer.Serialize(state));
    public void Ready() {
        Recenter();
        Send(new { ready = true, bodies = All.Keys.OrderBy(n => n != "Lunar").ToArray() });
    }
    void Focus(string name, bool earth = false) {
        if (!All.TryGetValue(name, out var b)) return;
        if (earth && name == "Earth") { Focus("Lunar", true); return; }
        layers.Add(b.Layer);
        if (b.Required != "") layers.Add(b.Required);
        selected = focus = name;
        view = earth ? "observer" : "body";
        autoFitWhole = false;
        double orbit = All.Values.Where(v => v.Parent == name && Active(v)).Select(v => v.Orbit).DefaultIfEmpty().Max();
        distance = orbit > 0 ? 3.5 * orbit : 12 * b.Km / AU;
        if (earth) {
            double range = Position(name, utc) is { } p ? (p - Station()).Length : 1;
            opticalZoom = Max(1, .17 * range * AU / b.Km);
            observerOpticalLimit = Max(opticalZoom, .43 * range * AU / b.Km);
        }
    }
    void Fit() {
        double d = overlays.Contains("kuiper") ? 125 : 80;
        foreach (var b in All.Values)
            if (b.Parent == "" && b.Layer != "planets" && Active(b) && Position(b.Name, utc) is { } p) d = Max(d, p.Length * 2.5);
        distance = Min(1120, d);
    }
    void SetView(string v) {
        focus = null;
        view = v;
        autoFitWhole = v == "whole";
        if (autoFitWhole) Fit(); else distance = 4.2;
    }
    long Step(int k) {
        var d = DateTimeOffset.FromUnixTimeMilliseconds(utc);
        return (unit switch {
            "hour" => d.AddHours(k),
            "day" => d.AddDays(k),
            "month" => d.AddMonths(k),
            _ => d.AddYears(k * (unit == "100 years" ? 100 : unit == "10 years" ? 10 : 1))
        }).ToUnixTimeMilliseconds();
    }
    void Recenter() {
        ticks.Clear();
        for (int i = -30; i <= 30; i++) {
            long t;
            try { t = Clamp(Step(i), Start, End); } catch (ArgumentOutOfRangeException) { t = i < 0 ? Start : End; }
            if (ticks.Count == 0 || ticks[^1] != t) ticks.Add(t);
        }
    }
    void Seek(long t, bool recenter = true) {
        playing = false;
        utc = Clamp(t, Start, End);
        message = utc == t ? "" : "Reached the edge of the date range.";
        if (recenter) Recenter();
        if (autoFitWhole) Fit();
    }
    void Zoom(double k, bool absolute = false) {
        double f = Exp(k * ZoomStep);
        autoFitWhole = false;
        if (view == "observer") opticalZoom = Clamp((absolute ? 1 : opticalZoom) * f, 1, observerOpticalLimit);
        else distance = Clamp((absolute ? 1120 : distance) / f, Limit, 1120);
    }
    void Flags(IEnumerable<string> list) {
        layers.Clear();
        overlays.Clear();
        foreach (var k in list) (k is "planets" or "belt" or "pluto" or "comet" or "moon" or "voyager" ? layers : overlays).Add(k);
        if (selected != null && (!All.TryGetValue(selected, out var item) || !Active(item))) selected = null;
        if (focus != null && (!All.TryGetValue(focus, out var target) || !Active(target))) { selected = null; SetView("whole"); }
        if (autoFitWhole) Fit();
    }
    public void Receive(string json) {
        var m = JsonSerializer.Deserialize<JsonElement>(json);
        Dirty = true;
        if (m.TryGetProperty("latitude", out var latitude)) {
            lat = lon = elev = 0;
            siteLabel = DefaultSite;
            if (latitude.ValueKind == JsonValueKind.Number && m.TryGetProperty("longitude", out var l) && l.ValueKind == JsonValueKind.Number) {
                lat = latitude.GetDouble();
                lon = l.GetDouble();
                elev = m.TryGetProperty("elevation", out var z) && z.ValueKind == JsonValueKind.Number ? z.GetDouble() : 0;
                siteLabel = $"N.I.N.A. · {lat}°, {lon}° · {elev} m";
            }
            Scheme = m.TryGetProperty("scheme", out var scheme) ? scheme.GetString() ?? "Default" : "Default";
            horizon = m.TryGetProperty("horizon", out var hz) && hz.ValueKind == JsonValueKind.Array ? hz.Deserialize<double[][]>()! : [];
            return;
        }
        if (!m.TryGetProperty("command", out var command)) {
            if (!playing && view == "observer" && m.TryGetProperty("body", out var b) && b.GetString() == focus && m.GetProperty("utc").GetInt64() == utc && m.TryGetProperty("altitude", out _)) observation = m;
            return;
        }
        if (m.TryGetProperty("revision", out var rev)) revision = rev.GetInt32();
        lastPost = 0;
        m.TryGetProperty("value", out var v);
        string? text = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        switch (command.GetString()) {
            case "connect":
                connected = true;
                if (v.ValueKind != JsonValueKind.Object) break;
                var cam = v.GetProperty("camera");
                yaw = cam.GetProperty("yaw").GetDouble();
                pitch = cam.GetProperty("pitch").GetDouble();
                distance = cam.GetProperty("distance").GetDouble();
                opticalZoom = cam.GetProperty("opticalZoom").GetDouble();
                observerOpticalLimit = cam.GetProperty("observerOpticalLimit").GetDouble();
                autoFitWhole = cam.GetProperty("autoFitWhole").GetBoolean();
                view = v.GetProperty("view").GetString()!;
                focus = v.GetProperty("focus").GetString();
                selected = v.GetProperty("selected").GetString();
                styleName = v.GetProperty("styleName").GetString()!;
                size = v.GetProperty("size").GetInt32();
                unit = v.GetProperty("unit").GetString()!;
                rate = v.GetProperty("rate").GetInt32();
                Seek(v.GetProperty("utc").GetInt64());
                Flags(v.GetProperty("layers").Deserialize<string[]>()!.Concat(v.GetProperty("overlays").Deserialize<string[]>()!));
                break;
            case "flags": Flags(v.Deserialize<string[]>()!); break;
            case "focus": if (text != null) Focus(text, view == "observer" && text != "Earth"); break;
            case "whole": case "inner": SetView(command.GetString()!); break;
            case "earth-view": Focus(selected ?? "Lunar", view != "observer"); break;
            case "reset":
                yaw = -.25;
                pitch = .88;
                selected = null;
                SetView("whole");
                break;
            case "camera-zoom": Zoom(v.GetDouble(), true); break;
            case "zoom-in": Zoom(1); break;
            case "zoom-out": Zoom(-1); break;
            case "utc": Seek(v.GetInt64()); break;
            case "now": Seek(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()); break;
            case "play":
                if (playing) Pause();
                else {
                    playing = utc < End;
                    message = playing ? "" : "Choose an earlier date to play forward.";
                    clock = Stopwatch.GetTimestamp();
                }
                break;
            case "pause": Pause(); break;
            case "step":
                playing = false;
                unit = text!;
                Recenter();
                break;
            case "speed":
                Advance();
                rate = int.Parse(v.ToString(), System.Globalization.CultureInfo.InvariantCulture);
                break;
            case "back": Seek(Step(-1)); break;
            case "forward": Seek(Step(1)); break;
            case "scrub": Seek(ticks[Clamp(v.GetInt32(), 0, ticks.Count - 1)], false); break;
            case "body-style": styleName = text!; break;
            case "body-size": size = v.GetInt32(); break;
            case "atlas-handoff":
            case "atlas-offer-button":
                if (selected != null && Destinations.Contains(selected)) { playing = false; Send(new { body = selected, utc }); }
                break;
            case "shadow-example":
                if (text is not ("Jupiter" or "Saturn" or "Lunar")) break;
                styleName = "sphere";
                layers.UnionWith(["planets", "moon"]);
                overlays.Add("shadows");
                Seek(DateTimeOffset.Parse(text switch { "Lunar" => "2025-03-14T06:58Z", "Jupiter" => "2025-03-14T18:15Z", _ => "2025-08-03T08:30Z" }).ToUnixTimeMilliseconds());
                Focus(text, text == "Lunar");
                if (text != "Lunar") {
                    size = 0;
                    distance = 3.5 * All[text].Km / AU;
                    V sun = Position(text, utc)!.Value.Unit * (-1);
                    yaw = Atan2(sun.X, sun.Y);
                    pitch = -Asin(sun.Z);
                }
                break;
        }
    }
    double dx, dy;
    bool down;
    public void Input(string name, double x, double y, string key) {
        void Rotate(double a, double b) { if (view != "observer") { yaw -= a * .009; pitch = Clamp(pitch + b * .009, -PI / 2, PI / 2); } }
        Dirty = true;
        switch (name) {
            case "pointerdown":
                dx = x;
                dy = y;
                down = true;
                drag = false;
                break;
            case "pointermove" when down:
                if (drag || Pow(x - dx, 2) + Pow(y - dy, 2) >= 16) { drag = true; Rotate(x - dx, y - dy); dx = x; dy = y; }
                break;
            case "pointerup":
                if (down && !drag && view != "observer") {
                    var hits = marks.AsEnumerable().Reverse().Where(m => Pow(x - m.X, 2) + Pow(y - m.Y, 2) <= Pow(Max(10, m.R + 3), 2)).ToList();
                    string? hit = overlays.Contains("names") ?
                        hits.FirstOrDefault(m => labels.ContainsKey(m.B.Name))?.B.Name ?? labels.FirstOrDefault(k => k.Value.Contains((float)x, (float)y)).Key ?? hits.FirstOrDefault(m => m.B.Parent == "")?.B.Name :
                        hits.FirstOrDefault(m => !hits.Any(p => p.B.Name == m.B.Parent && Pow(p.X - m.X, 2) + Pow(p.Y - m.Y, 2) < 100))?.B.Name;
                    if (hit != null) Focus(hit);
                }
                down = drag = false;
                break;
            case "lostpointercapture": down = drag = false; break;
            case "wheel": Zoom(-Sign(y)); break;
            case "keydown":
                if (key is "+" or "-") Zoom(key == "+" ? 1 : -1);
                else Rotate(key == "ArrowLeft" ? -18 : key == "ArrowRight" ? 18 : 0, key == "ArrowUp" ? -18 : key == "ArrowDown" ? 18 : 0);
                break;
        }
    }
    string? lastRequest;
    void Pause() {
        Advance();
        playing = false;
        Recenter();
    }
    void Advance() {
        if (!playing) return;
        long now = Stopwatch.GetTimestamp();
        utc = Clamp(utc + (long)Round(Stopwatch.GetElapsedTime(clock, now).TotalSeconds * rate * Day), Start, End);
        clock = now;
        if (utc == End) {
            playing = false;
            message = "Reached the end of the date range.";
            Recenter();
        }
        else if (utc > ticks[^1]) Recenter();
    }
    public void Begin() {
        Dirty = false;
        Advance();
        string? k = view == "observer" && !playing && focus != null && (focus == "Lunar" || All[focus].Layer == "planets") ? $"{focus}/{utc}/{lat}/{lon}/{elev}" : null;
        if (k != lastRequest) {
            observation = null;
            lastRequest = k;
            if (k != null) Send(new { observation = new { Body = focus, Utc = utc, Latitude = lat, Longitude = lon, Elevation = elev } });
        }
    }
    long lastPost;
    string Coverage(string name) {
        var s = series[name];
        return $"{name} available {DateTimeOffset.FromUnixTimeMilliseconds((long)s.Start):yyyy-MM-dd} – {DateTimeOffset.FromUnixTimeMilliseconds((long)s.Last):yyyy-MM-dd} UTC";
    }
    public void Publish() {
        if (!connected) return;
        if (lastPost != 0 && (playing || drag) && Stopwatch.GetElapsedTime(lastPost).TotalMilliseconds < 100) return;
        lastPost = Stopwatch.GetTimestamp();
        double span = Log(observer ? observerOpticalLimit : 1120 / Limit), offset = Log(observer ? opticalZoom : 1120 / distance);
        int max = (int)Ceiling(span / ZoomStep), value = Clamp(offset >= span ? max : (int)Round(offset / ZoomStep), 0, max);
        string text = observer ? $"{opticalZoom:G3}× from Earth" : distance >= .01 ? $"{distance:G3} AU" : $"{distance * AU:G3} km";
        string status = focus == null ? "" : !points.ContainsKey(focus) ? Coverage(focus) : observer ? $"{focus} from Earth · " + (observation.HasValue ? "Apparent, airless" : "Geometric estimate") : focus == "Earth" ? "Following Earth · Lunar shown" :
            "Following " + focus + (All[focus].Parent != "" ? " · " + All[focus].Parent + " system" : "");
        double alt = Asin(Clamp(-toward.Dot(zenith), -1, 1)) / Rad, az = (Atan2(-toward.Dot(east), -toward.Dot(north)) / Rad + 360) % 360;
        if (observation is { } angles && observer) { alt = angles.GetProperty("altitude").GetDouble(); az = angles.GetProperty("azimuth").GetDouble(); }
        string readout = observer ? $"Alt {alt:F1}° · Az {az:F1}°" + (alt < Horizon(az) ? " · Below horizon" : "") : "";
        Send(new {
            revision,
            state = new {
                utc,
                playing,
                rate,
                unit,
                tick = ticks.Select((t, i) => (t, i)).MinBy(p => Abs(p.t - utc)).i,
                ticks = ticks.Count - 1,
                firstUtc = ticks[0],
                lastUtc = ticks[^1],
                view,
                focus,
                selected,
                status,
                readout,
                message,
                site = view == "observer" ? siteLabel : "",
                zoom = new { max, value, text, offer = focus != null && Destinations.Contains(focus) && offset >= span },
                camera = new { yaw, pitch, distance, opticalZoom, observerOpticalLimit, autoFitWhole },
                layers,
                overlays,
                styleName,
                size
            }
        });
    }
}
