// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

using System.Collections.ObjectModel;
using System.Text.Json;

/// <summary>Portable Planner palette values. A host may supply its own Default theme.</summary>
public static class PlannerPalettes
{
    public sealed record Preset(string Label, bool TintsControls,
        string Sun, string Moon, string Horizon, string Canvas, string Grid, string Ink,
        string Chip, string Scrub, IReadOnlyList<string> Twilight);

    public static IReadOnlyDictionary<string, Preset> All { get; } = Load();

    private static IReadOnlyDictionary<string, Preset> Load()
    {
        using var resource = typeof(PlannerPalettes).Assembly.GetManifestResourceStream("PlannerPalettes.json")
            ?? throw new InvalidOperationException("The Planner palette catalogue is missing.");
        var presets = JsonSerializer.Deserialize<Dictionary<string, Preset>>(resource, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("The Planner palette catalogue is empty.");
        return new ReadOnlyDictionary<string, Preset>(presets);
    }
}
