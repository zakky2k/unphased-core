// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using Zakfo.Unphased.Core;

namespace UnphasedCore.Tests;

public class DockShadowTests {
    [Test]
    public void SettledGlobeRefinesOnceAfterOverview() {
        var input = new ViewerShadowInput(900, 1, new(ViewerShadowStages.FullDisc, 900, 900),
            Globe: true, SeparateOverview: true);
        Assert.That(ViewerShadowStages.Plan(input).Stage, Is.EqualTo(ViewerShadowStage.Overview));
        input = input with { CurrentOverviewWidth = ViewerShadowStages.GlobeSize };
        Assert.That(ViewerShadowStages.Plan(input with { Moving = true }).Stage, Is.EqualTo(ViewerShadowStage.Reuse));
        Assert.That(ViewerShadowStages.Plan(input).Stage, Is.EqualTo(ViewerShadowStage.Refine));
        Assert.That(ViewerShadowStages.Plan(input with { CurrentCropCovers = true }).Stage, Is.EqualTo(ViewerShadowStage.Reuse));
        Assert.That(ViewerShadowStages.Plan(input with { HasTerrain = false }).Stage, Is.EqualTo(ViewerShadowStage.Reuse));
    }
}
