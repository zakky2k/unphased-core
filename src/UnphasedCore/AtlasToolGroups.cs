// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

/// <summary>Logical tool groups for the shared Planner and Atlas screens.</summary>
public static class AtlasToolGroups
{
    public static IReadOnlyList<string> Planner { get; } = Array.AsReadOnly(new[] {
        "date", "zoom", "time", "overlays", "chart-elements", "palette"
    });

    public static IReadOnlyList<string> Viewer { get; } = Array.AsReadOnly(new[] {
        "date", "zoom", "time", "options", "palette", "console", "colours"
    });
}
