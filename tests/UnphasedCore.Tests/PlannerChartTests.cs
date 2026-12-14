// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using Zakfo.Unphased.Core;

namespace UnphasedCore.Tests;

public class PlannerChartTests
{
    private static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
    private static readonly Site Site = new(50.0755, 14.4378);

    [Test]
    public void LocalNoonsAndHourlyChangesKeepOneGrid()
    {
        foreach (var (morning, hours) in new[] {
            (new DateOnly(2026, 3, 29), 23), (new DateOnly(2026, 10, 25), 25)
        }) {
            var session = new PlannerSession(morning, Prague, 2);
            var result = PlannerChart.Calculate(session, Site);
            var chart = result.Samples!;
            var seam = result.Interval.StartUtc.AddHours(hours);
            Assert.That(result.Days[0].NextNoon, Is.EqualTo(seam));
            Assert.That(chart.Sun.Count, Is.EqualTo((hours + 24) * 6 + 1));
            Assert.That(chart.Sun.Count(s => s.Time == seam), Is.EqualTo(1));
            for (int i = 0; i < chart.Sun.Count; i++) {
                var t = session.Interval.StartUtc.AddMinutes(i * 10);
                Assert.That(chart.Sun[i].Time, Is.EqualTo(t));
                Assert.That(chart.Moon[i].Time, Is.EqualTo(t));
                Assert.That(chart.Illumination[i].Time, Is.EqualTo(t));
            }
        }
    }

    [Test]
    public void MissingNightsDoNotBridgeTheGap()
    {
        var calc = new NightCalculator(Site, Prague);
        var noon = ObservingNight.StartUtc(new DateOnly(2026, 11, 5), Prague);
        var first = calc.Compute(noon);
        var later = calc.Compute(noon.AddDays(2));
        var frames = PlannerChart.Rows([first, later], 3).ToArray();
        Assert.That(frames.Length, Is.EqualTo(2));
        Assert.That(frames[0].Interval.DurationMinutes, Is.EqualTo(4320));
        Assert.That(frames[0].Payload.SunSeries[^1].Time, Is.EqualTo(noon.AddDays(1)));
        Assert.That(frames[0].Payload.MoonSamples[^1].Time, Is.EqualTo(noon.AddDays(1)));
        Assert.That(frames[1].Payload.FrameNoon, Is.EqualTo(later.FrameNoon));
        Assert.That(PlannerChart.Assemble([first], 1).Payload, Is.SameAs(first));
    }

    [Test]
    public void ClippingAndMarkerInterpolationRespectCoverage()
    {
        var day = new NightCalculator(Site, Prague).Compute(new DateTimeOffset(2026, 1, 1, 11, 0, 0, TimeSpan.Zero));
        var clipped = new PlannerSamples(day, 25);
        Assert.That(clipped.Sun.Count, Is.EqualTo(4));
        Assert.That(clipped.Sun[^1].Time, Is.EqualTo(day.FrameNoon.AddMinutes(25)));
        Assert.That(clipped.Sun[^1].Altitude, Is.EqualTo((day.SunSeries[2].Altitude + day.SunSeries[3].Altitude) / 2).Within(1e-10));
        Assert.That(PlannerSamples.ValueAt(clipped.Moon, day.FrameNoon.AddMinutes(26)), Is.NaN);
        Assert.That(PlannerSamples.ValueAt(clipped.Sun, day.FrameNoon.AddMinutes(-1)), Is.NaN);
        Assert.That(new PlannerSamples(day, 20).Moon.Count, Is.EqualTo(3), "Single closing point");
    }

    [Test]
    public void DarknessAndMoonlessWindowsUseFirstNight()
    {
        var session = new PlannerSession(new DateOnly(2026, 10, 23), Prague, 7);
        var result = PlannerChart.Calculate(session, Site);
        var week = PlannerChart.Assemble(result.Days.Select(d => d.Payload).ToArray(), 7);
        var windows = ObservingWindows.For(week.Payload);
        Assert.That(windows.Dark, Is.EqualTo(result.Days[0].Windows.Dark));
        Assert.That(windows.Moonless, Is.EqualTo(result.Days[0].Windows.Moonless));
        Assert.That(windows.DarkMinutes, Is.EqualTo(603));
        Assert.That(windows.MoonlessMinutes, Is.EqualTo(108));
        Assert.That(ObservingWindows.WholeMinutes(1.99999999999), Is.EqualTo(2));
        var summer = PlannerChart.Calculate(new PlannerSession(new DateOnly(2026, 6, 21), Prague), Site);
        Assert.That(summer.Days.Single().Windows.Dark, Is.Empty);
        Assert.That(summer.Days.Single().Windows.Moonless, Is.Empty);
    }

    [Test]
    public void PolarStopAndCancellationReturnNoInventedSamples()
    {
        var session = new PlannerSession(new DateOnly(2026, 6, 21), TimeZoneInfo.Utc, 7);
        var polar = PlannerChart.Calculate(session, new Site(85, 0));
        Assert.That(polar.PolarStop, Is.EqualTo(session.FirstNight));
        Assert.That(polar.Interval.DurationMinutes, Is.Zero);
        Assert.That(polar.Days, Is.Empty);
        Assert.That(polar.Samples, Is.Null);
        Assert.Throws<OperationCanceledException>(() => PlannerChart.Calculate(session, Site, new CancellationToken(true)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlannerChart.Assemble([], 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlannerChart.Assemble([], 8));
    }
}
