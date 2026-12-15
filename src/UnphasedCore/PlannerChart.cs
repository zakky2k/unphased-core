// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>A chart row uses the first night's summary and the requested noon-to-noon span.</summary>
public readonly record struct PlannerFrame(NightPayload Payload, ObservingNightInterval Interval);

public readonly record struct PlannerDay(DateOnly Morning, NightPayload Payload,
                                         DateTimeOffset NextNoon, ObservingWindows Windows);

/// <summary>Available portion of a requested chart. Polar night or day can leave it empty.</summary>
public sealed record PlannerChartData(ObservingNightInterval Interval, IReadOnlyList<PlannerDay> Days,
                                      PlannerSamples? Samples, DateOnly? PolarStop);

public static class PlannerChart
{
    public static PlannerChartData Calculate(PlannerSession session, Site site, CancellationToken token = default,
        RecentCache<PlannerNightKey, NightPayload?>? cache = null)
    {
        var calculator = new NightCalculator(site, session.Zone);
        var nights = new List<NightPayload>(session.Nights);
        var days = new List<PlannerDay>(session.Nights);
        var start = session.Interval.StartUtc;
        var noon = start;
        DateOnly? stop = null;
        for (int i = 0; i < session.Nights; i++) {
            token.ThrowIfCancellationRequested();
            var morning = session.FirstNight.AddDays(i);
            var payload = NightAt(calculator, site, session.Zone, noon, cache);
            if (payload is null) {
                stop = morning;
                break;
            }
            nights.Add(payload);
            noon = ObservingNight.Interval(morning, session.Zone).EndUtc;
            days.Add(new(morning, payload, noon, ObservingWindows.For(payload)));
        }
        var available = new ObservingNightInterval(start, noon);
        if (nights.Count == 0) return new(available, days, null, stop);
        token.ThrowIfCancellationRequested();
        var frame = Assemble(nights, nights.Count);
        var samples = new PlannerSamples(frame.Payload, available.DurationMinutes);
        // Atlas exports one time axis for all tracks. Never silently pair different instants.
        if (samples.Sun.Count != samples.Moon.Count ||
            samples.Sun.Where((s, i) => s.Time != samples.Moon[i].Time).Any())
            throw new InvalidOperationException("Sun and Moon chart samples are misaligned.");
        return new(available, days, samples, stop);
    }

    public static NightPayload? NightAt(NightCalculator calculator, Site site, TimeZoneInfo zone, DateTimeOffset noon,
        RecentCache<PlannerNightKey, NightPayload?>? cache)
    {
        NightPayload? Compute() {
            try { return calculator.Compute(noon); }
            catch (NightException e) when (e.Code == "polar") { return null; }
        }
        return cache is null ? Compute() : cache.Get(new(site, zone.Id, noon.UtcTicks), Compute);
    }

    /// <summary>Assemble overlapping rows from already calculated nights. Zoom never reruns astronomy.</summary>
    public static IEnumerable<PlannerFrame> Rows(IReadOnlyList<NightPayload> nights, int zoom,
                                                 CancellationToken token = default)
    {
        for (int i = 0; i < nights.Count; i++) {
            token.ThrowIfCancellationRequested();
            yield return Assemble(nights, zoom, i);
        }
    }

    /// <summary>Each seam belongs to the following night. A single night retains the source payload.</summary>
    public static PlannerFrame Assemble(IReadOnlyList<NightPayload> source, int nights, int firstIndex = 0)
    {
        if (nights is < 1 or > PlannerSession.MaxNights) throw new ArgumentOutOfRangeException(nameof(nights));
        if ((uint)firstIndex >= (uint)source.Count) throw new ArgumentOutOfRangeException(nameof(firstIndex));
        var first = source[firstIndex];
        var morning = ObservingNight.EndingDate(first.FrameNoon, first.TimeZone);
        var interval = ObservingNight.Interval(morning, first.TimeZone, nights);
        int take = 1;
        while (take < nights && firstIndex + take < source.Count) {
            var gap = (source[firstIndex + take].FrameNoon - source[firstIndex + take - 1].FrameNoon).TotalHours;
            if (gap is < 12 or > 36) break; // Missing polar night. Never join across a gap.
            take++;
        }
        // A short cache still has the last payload's two-day track. Clip that extension
        // only at a known gap. A cache boundary by itself is not a missing night.
        bool gapAhead = take < nights && firstIndex + take < source.Count;
        var end = gapAhead ? ObservingNight.Interval(morning, first.TimeZone, take).EndUtc : interval.EndUtc;
        var payload = take == 1 && !gapAhead ? first : Join(source, firstIndex, take, end);
        return new PlannerFrame(payload, interval);
    }

    private static NightPayload Join(IReadOnlyList<NightPayload> source, int firstIndex, int take,
                                     DateTimeOffset frameEnd)
    {
        var first = source[firstIndex];
        int minutes = (int)Math.Min((take + 1) * 1440, (frameEnd - first.FrameNoon).TotalMinutes);
        var sun = new List<SunSample>(minutes / NightCalculator.SunGridMin + 1);
        var moon = new List<MoonSample>(minutes / NightCalculator.MoonGridMin + 1);
        var events = new List<TwilightEvent>();
        var rises = new List<DateTimeOffset>();
        var sets = new List<DateTimeOffset>();

        for (int i = 0; i < take; i++) {
            var p = source[firstIndex + i];
            // Day slice [this payload's noon, the next payload's noon). Using each
            // payload's own noon rather than noon + i*24 h keeps the seams exact
            // across a summer-time change, where consecutive local noons are 23 or
            // 25 hours apart. The last slice keeps its closing sample.
            var from = p.FrameNoon;
            bool last = i + 1 >= take;
            var sliceEnd = from.AddDays(2);
            var to = last ? (frameEnd < sliceEnd ? frameEnd : sliceEnd) : source[firstIndex + i + 1].FrameNoon;

            foreach (var s in p.SunSeries) {
                if (s.Time < from) continue;
                if (last ? s.Time > to : s.Time >= to) break;
                sun.Add(s);
            }
            foreach (var m in p.MoonSamples) {
                if (m.Time < from) continue;
                if (last ? m.Time > to : m.Time >= to) break;
                moon.Add(m);
            }
            // Twilight events belong to the night that starts at this payload's
            // noon, so they are inside its own slice by construction.
            foreach (var e in p.Events) {
                if (e.Time < from) continue;
                if (last ? e.Time > to : e.Time >= to) break;
                events.Add(e);
            }
            // Moonrise/set lists cover the payload's whole 48 h, so they overlap
            // with the next payload's; the day slice keeps each crossing once, and a
            // crossing exactly on a seam belongs to the slice that starts there.
            foreach (var t in p.Moon.Rise) { if (t >= from && (last ? t <= to : t < to)) rises.Add(t); }
            foreach (var t in p.Moon.Set) { if (t >= from && (last ? t <= to : t < to)) sets.Add(t); }
        }

        return new NightPayload {
            Location = first.Location,
            TimeZone = first.TimeZone,
            FrameNoon = first.FrameNoon,
            NightStart = first.NightStart,
            NightEnd = first.NightEnd,
            Sunset = first.Sunset,
            Sunrise = first.Sunrise,
            Events = events,
            TrueDarkness = first.TrueDarkness,
            DeepestSunAltitude = sun.Count > 0 ? System.Math.Round(sun.Min(s => s.Altitude), 2) : first.DeepestSunAltitude,
            SunSeries = sun,
            MoonSamples = moon,
            Moon = new MoonEvents(rises, sets),
            Waxing = first.Waxing,
            Limb = first.Limb,
            MidnightTime = first.MidnightTime,
            MidnightIllumFraction = first.MidnightIllumFraction,
            MidnightMoonAltitude = first.MidnightMoonAltitude,
            MidnightMoonAzimuth = first.MidnightMoonAzimuth,
            DarkMinutes = first.DarkMinutes,
            MoonUpDuringDark = first.MoonUpDuringDark,
        };
    }
}
