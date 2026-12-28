// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text;

namespace Zakfo.Unphased.Core;

/// <summary>One named surface location. Diameter is the catalogue surface distance in km.</summary>
public sealed record AtlasFeature(string Name, string Kind, double Latitude, double Longitude,
                                  double Diameter, bool Major);

public sealed record AtlasSearchTarget(string Name, string Kind, double Latitude, double Longitude,
                                       string Key, double? Zoom, double Diameter, bool Major);

public static class AtlasFeatureSearch {
    private static readonly string[] Moon = ["Mare Imbrium", "Copernicus", "Apollo 11", "Tycho",
        "Mare Tranquillitatis", "Plato", "Aristarchus", "Clavius", "Oceanus Procellarum", "Apollo 17"];
    private static readonly string[] Mars = ["Olympus Mons", "Valles Marineris", "Jezero", "Gale",
        "Perseverance / Ingenuity", "Curiosity", "Hellas Planitia", "Elysium Mons", "Spirit", "Opportunity",
        "InSight", "Phoenix", "Viking 1", "Viking 2", "Pathfinder", "Beagle 2"];

    public static string Key(string value) => new(value.Trim().Normalize(NormalizationForm.FormD)
        .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
        .Select(char.ToLowerInvariant).ToArray());

    public static AtlasSearchTarget[] Index(IEnumerable<AtlasFeature> features, bool mars) {
        var highlights = mars ? Mars : Moon;
        double radius = mars ? 3396.19 : 1737.4;
        return features.OrderBy(f => {
            int rank = Array.IndexOf(highlights, f.Name);
            return rank < 0 ? highlights.Length : rank;
        }).ThenByDescending(f => f.Major).ThenByDescending(f => f.Diameter)
          .ThenBy(f => f.Name, StringComparer.Ordinal)
          .Select(f => new AtlasSearchTarget(f.Name, f.Kind, f.Latitude, f.Longitude, Key(f.Name),
              Fit(f, radius), f.Diameter, f.Major)).ToArray();
    }

    // One globe diameter fits the shorter viewport dimension. Project the angular
    // radius onto the centred disk, leaving 5% each side for perspective and the rim.
    // Overlay rings are anonymous. A nearby ring may belong to another named mare.
    private static double? Fit(AtlasFeature feature, double radius) {
        if (feature.Diameter <= 0 || feature.Kind is "Landing site" or "Impact site" or "Crash site")
            return null; // Point targets use the active map's zoom ceiling.
        double angle = Math.Min(Math.PI / 2, feature.Diameter / (2 * radius));
        return .9 / Math.Sin(angle);
    }
}
