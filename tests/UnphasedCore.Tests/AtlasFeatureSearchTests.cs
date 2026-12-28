// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using NUnit.Framework;
using Zakfo.Unphased.Core;

public class AtlasFeatureSearchTests {
    [Test]
    public void HighlightsDoNotExcludeMinorOrFarSideFeatures() {
        var rows = AtlasFeatureSearch.Index([
            new("Tsiolkovskiy", "Crater", -20, 129, 185, false),
            new("Copernicus", "Crater", 9.6209, -20.0786, 96.07, true),
            new("Apollo 11", "Landing site", .6742, 23.4731, 0, false),
            new("Mare Imbrium", "Mare", 34.7244, -14.9086, 1145.53, true)], false);
        Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "Mare Imbrium", "Copernicus", "Apollo 11", "Tsiolkovskiy" }));
        Assert.That(rows[0].Zoom, Is.InRange(2.77, 2.80));
        Assert.That(rows[1].Zoom, Is.InRange(32.5, 32.6));
        Assert.That(rows[2].Zoom, Is.Null);
        Assert.That(rows[3].Longitude, Is.EqualTo(129));
        Assert.That(AtlasFeatureSearch.Key("  ClÉment "), Is.EqualTo("clement"));
    }

    [Test]
    public void MarsUsesItsOwnRadiusAndKeepsPointSites() {
        var rows = AtlasFeatureSearch.Index([
            new("Curiosity", "Landing site", -4.59, 137.44, 1, false),
            new("Olympus Mons", "Mons", 18.65, -133.8, 600, true)], true);
        Assert.That(rows[0].Zoom, Is.InRange(10.1, 10.3));
        Assert.That(rows[1].Zoom, Is.Null);
        Assert.That(AtlasFeatureSearch.Index([], true), Is.Empty);
    }
}
