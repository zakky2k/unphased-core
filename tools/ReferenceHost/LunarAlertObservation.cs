// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using CosineKitty;
using Zakfo.Unphased.Core;

internal static class LunarAlertObservation
{
    internal static IReadOnlyDictionary<string, bool> Observe()
    {
        var october = new DateTimeOffset(2026, 10, 6, 6, 0, 0, TimeSpan.Zero);
        var memphis = new Site(35.15, -90.05);
        var jupiter = new LunarAlertTarget("Jupiter", "Jupiter", Body.Jupiter);
        var local = LunarAlertSearch.Find(jupiter, memphis, october, october.AddHours(5), () => false).Single();
        var inside = new Site(49.2, -105);
        var outside = new Site(50.1, -105);
        var limit = LunarAlertSearch.Find(jupiter, inside, october, october.AddHours(5), () => false).Single();
        var next = LunarAlertSearch.FindNext([jupiter], inside, october, october.AddHours(5), () => false, _ => true);
        var march = new DateTimeOffset(2026, 3, 27, 3, 0, 0, TimeSpan.Zero);
        var star = new LunarAlertTarget("HIP 37740", "Kappa Geminorum", ObjectType: "1STAR",
            RightAscensionHours: 7 + 44 / 60.0 + 26.844 / 3600, DeclinationDegrees: 24 + 23 / 60.0 + 52.787 / 3600);
        var boulder = new Site(40, -105.3, 1624);
        var stellar = LunarAlertSearch.Find(star, boulder, march, march.AddHours(3), () => false).Single();
        var near = SyntheticExtent(memphis, october.AddHours(2.75), 1.2);
        var far = SyntheticExtent(memphis, october.AddHours(2.75), 3);
        var target = new LunarAlertTarget("test", "Synthetic nebula", ObjectType: "BRTNB", Extent: near);
        IReadOnlyList<LunarAlert> Proximity(LunarAlertTarget item, int clearance) =>
            LunarAlertSearch.Find(item, memphis, october, october.AddHours(12), () => false, clearance);
        return new Dictionary<string, bool> {
            ["jupiter"] = local.Start >= october.AddHours(2) && local.Start <= october.AddHours(2.5) &&
                local.Start < local.Closest && local.Closest < local.End && local.SeparationDegrees < .26,
            ["northernLimit"] = LunarAlertSearch.Find(jupiter, outside, october, october.AddHours(5), () => false).Count == 0 &&
                next != null && Math.Abs((next.Closest - limit.Closest).TotalSeconds) < 1,
            ["singleStar"] = stellar.Start >= march.AddMinutes(62) && stellar.Start <= march.AddMinutes(67) &&
                LunarAlertSearch.Find(star with { ObjectType = null }, boulder, march, march.AddHours(3), () => false).Count == 0,
            ["proximity"] = Proximity(target, 1).Count == 0 && Proximity(target, 60).Single().EdgeClearanceArcminutes is > 1 and < 60 &&
                Proximity(target with { Extent = far }, 60).Count == 0 &&
                Proximity(target with { Extent = far }, 300).Single().EdgeClearanceArcminutes is > 60 and < 300 &&
                Proximity(target with { Extent = null }, 300).Count == 0,
            ["cancelled"] = LunarAlertSearch.FindNext([jupiter], memphis, october, october.AddDays(90), () => true, _ => true) == null,
            ["targetLimit"] = PlannerTargetRules.MaximumPlotted == 10 && PlannerTargetRules.ValidCoordinates(0, -90) &&
                !PlannerTargetRules.ValidCoordinates(24, 0) && !PlannerTargetRules.ValidCoordinates(0, double.NaN)
        };
    }

    private static LunarAlertExtent SyntheticExtent(Site site, DateTimeOffset closest, double offset)
    {
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        Equatorial MoonAt(DateTimeOffset t) => Astronomy.Equator(Body.Moon, new AstroTime(t.UtcDateTime),
            observer, EquatorEpoch.J2000, Aberration.Corrected);
        var moon = MoonAt(closest);
        var before = MoonAt(closest.AddMinutes(-5));
        var after = MoonAt(closest.AddMinutes(5));
        double cos = Math.Cos(moon.dec * Math.PI / 180);
        double east = (after.ra - before.ra) * 15 * cos, north = after.dec - before.dec;
        double length = Math.Sqrt(east * east + north * north);
        return new(moon.ra - offset * north / (length * 15 * cos), moon.dec + offset * east / length, 3600);
    }
}
