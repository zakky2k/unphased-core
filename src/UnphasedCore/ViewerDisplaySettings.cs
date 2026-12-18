// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json;

namespace Zakfo.Unphased.Core;

public sealed record ViewerDisplayState(string Mode, bool GlobePhoto,
    IReadOnlyDictionary<string, JsonElement> Settings, IReadOnlyList<string> Available)
{
    public ViewerRenderRequest Apply(ViewerRenderRequest request) => request with {
        Mode = Mode,
        HorizonUp = Settings["HorizonUp"].GetBoolean(),
        UseGpu = Settings.TryGetValue("UseGpu", out var gpu) && gpu.GetBoolean(),
        FullResolutionShadows = Settings.TryGetValue("FullResolutionShadows", out var full) && full.GetBoolean()
    };
}

public static class ViewerDisplaySettings
{
    private sealed record Body(string[] Modes, string PhotoFallback, bool Monochrome, bool UnlitRelief);
    private sealed record Control(string Id, string Group, Dictionary<string, JsonElement> Defaults,
        double? Min, double? Max, bool Integer, string? Asset, string? MarsAsset,
        string[]? Modes, string[]? MarsModes, bool Lit, bool MarsLit,
        string[]? Requires, string[]? MarsRequires, double? MarsPhotoDefault);
    private sealed record Descriptor(int Version, Dictionary<string, Body> Bodies, Control[] Controls);
    private static readonly JsonElement Off = JsonSerializer.SerializeToElement(false);
    private static readonly Descriptor Specification = Load();

    private static Descriptor Load()
    {
        using var stream = typeof(ViewerDisplaySettings).Assembly.GetManifestResourceStream("ViewerDisplaySettings.json")
            ?? throw new InvalidOperationException("The Viewer display descriptor is missing.");
        var descriptor = JsonSerializer.Deserialize<Descriptor>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return descriptor is { Version: 1 } ? descriptor
            : throw new InvalidOperationException("Unsupported Viewer display descriptor.");
    }

    public static ViewerDisplayState Resolve(string body, string selection,
        IReadOnlyDictionary<string, bool> assets, IReadOnlyDictionary<string, JsonElement> preferences)
    {
        if (!Specification.Bodies.TryGetValue(body, out var capabilities))
            throw new ArgumentException("Unknown viewer display profile.", nameof(body));
        bool mars = body == "mars";
        bool Has(string? asset) => asset is null || !assets.TryGetValue(asset, out var present) || present;
        if (!capabilities.Modes.Contains(selection)) selection = "globe";
        if (!Has("photo")) {
            if (selection == "photo") selection = capabilities.PhotoFallback;
            else if (selection == "globe-photo") selection = "globe";
        }
        bool globePhoto = selection == "globe-photo";
        string mode = globePhoto ? "globe" : selection;

        var settings = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var control in Specification.Controls) {
            if (!control.Defaults.TryGetValue(body, out var value)) continue;
            if (mars && mode == "photo" && control.MarsPhotoDefault is { } photoDefault)
                value = JsonSerializer.SerializeToElement(photoDefault);
            if (preferences.TryGetValue(control.Id, out var candidate) && Valid(control, value, candidate))
                value = candidate;
            settings.Add(control.Id, value);
        }

        var available = new List<string>();
        double lighting = settings.TryGetValue("ShadowIntensity", out var strength) ? strength.GetDouble() : 0;
        foreach (var control in Specification.Controls) {
            if (!settings.ContainsKey(control.Id)) continue;
            var asset = (mars ? control.MarsAsset : null) ?? control.Asset;
            var modes = (mars ? control.MarsModes : null) ?? control.Modes;
            var requires = (mars ? control.MarsRequires : null) ?? control.Requires;
            bool lit = control.Lit || (mars && control.MarsLit);
            if (control.Id == "Relief" && capabilities.UnlitRelief) lit = false;
            bool active = Has(asset) && (!lit || lighting > 0) &&
                (requires is null || requires.All(id => settings[id].ValueKind == JsonValueKind.True));
            if (control.Id == "Saturation" && (capabilities.Monochrome || !Has("colour"))) {
                active = false;
                settings[control.Id] = control.Defaults[body];
            }
            bool visible = control.Group != "photo" || (Has("photo") && (body != "lunar" || mode == "photo" || globePhoto));
            if (active && visible && (modes is null || modes.Contains(mode))) available.Add(control.Id);
            // Mode restrictions govern controls. For example Mars Photo still
            // uses the retained GPU preference for terrain shadows.
            if (!active && settings[control.Id].ValueKind == JsonValueKind.True)
                settings[control.Id] = Off;
        }
        return new(mode, globePhoto, settings, available);
    }

    private static bool Valid(Control control, JsonElement fallback, JsonElement value)
    {
        if (fallback.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.ValueKind is JsonValueKind.True or JsonValueKind.False;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            && double.IsFinite(number) && number >= control.Min && number <= control.Max
            && (!control.Integer || Math.Truncate(number) == number);
    }
}
