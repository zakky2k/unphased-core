// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

/// <summary>Stable logical control groups shared by the Planner presentation checks.</summary>
public static class PlannerChartControls
{
    public static IReadOnlyList<string> DefaultElements { get; } = Array.AsReadOnly(new[] {
        "sun-curve", "sun-glyph", "sun-label", "moon-curve", "moon-glyph", "moon-label",
        "planet-curve", "planet-glyph", "planet-label", "target-curve", "target-glyph", "target-label",
        "sunrise", "sunset", "moonrise", "moonset"
    });

    public static IReadOnlyList<string> AdditionalElements { get; } = Array.AsReadOnly(new[] {
        "custom-horizon", "horizon-reference", "lunar-occultations", "deep-sky-proximity",
        "find-occultation", "measure-scrub"
    });

    public static IReadOnlyList<string> Actions { get; } = Array.AsReadOnly(new[] {
        "all", "none", "default", "print"
    });
}
