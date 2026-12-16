// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.

namespace Zakfo.Unphased.Core;

/// <summary>An Orrery instant anchored to a monotonic timestamp supplied by the host.</summary>
public readonly record struct OrreryPlayback {
    public DateTimeOffset Instant { get; }
    public int DaysPerSecond { get; }
    public TimeSpan Anchor { get; }

    public OrreryPlayback(DateTimeOffset instant, TimeSpan anchor) : this(instant, anchor, 0) { }

    private OrreryPlayback(DateTimeOffset instant, TimeSpan anchor, int rate) {
        Instant = instant < OrreryEphemeris.Start ? OrreryEphemeris.Start :
            instant > OrreryEphemeris.End ? OrreryEphemeris.End : instant.ToUniversalTime();
        Anchor = anchor;
        DaysPerSecond = Instant == OrreryEphemeris.End ? 0 : rate;
    }

    public OrreryPlayback At(TimeSpan now) {
        if (now < Anchor) throw new ArgumentOutOfRangeException(nameof(now));
        if (DaysPerSecond == 0) return this;
        var elapsed = (now - Anchor).TotalSeconds * DaysPerSecond;
        return elapsed >= (OrreryEphemeris.End - Instant).TotalDays
            ? new(OrreryEphemeris.End, now)
            : new(Instant.AddDays(elapsed), now, DaysPerSecond);
    }

    public OrreryPlayback SetRate(int daysPerSecond, TimeSpan now) {
        if (daysPerSecond is not (0 or 1 or 10 or 100))
            throw new ArgumentOutOfRangeException(nameof(daysPerSecond));
        return new(At(now).Instant, now, daysPerSecond);
    }

    public OrreryPlayback Seek(DateTimeOffset instant, TimeSpan now) {
        if (now < Anchor) throw new ArgumentOutOfRangeException(nameof(now));
        return new(instant, now);
    }
}
