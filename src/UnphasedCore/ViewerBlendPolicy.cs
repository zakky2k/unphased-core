// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

// All three coordinates use the same units. Cache recipes use zoom percent.
// Weight controls the transition only. Spatial coverage remains per sample.
public static class ViewerBlendPolicy {
    public const string Id = "smoothstep-inclusive-v1";

    public static (float Photo, float Terrain) Mars(double zoom, bool viking, bool mola,
            (double Start, double End)? photo = null, (double Start, double End)? terrain = null) {
        var p = photo ?? (400d, 900d);
        var t = terrain ?? (200d, 600d);
        return (Weight(zoom * 100, p.Item1, p.Item2, viking), Weight(zoom * 100, t.Item1, t.Item2, mola));
    }

    public static float Weight(double position, double start, double end, bool baseVisible = true) {
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end < start)
            throw new ArgumentException("Expected finite, ordered, nonnegative blend bounds.");
        if (!double.IsFinite(position) || position < 0)
            throw new ArgumentOutOfRangeException(nameof(position));
        if (!baseVisible || position >= end) return 1;
        if (position <= start) return 0;
        float t = (float)((position - start) / (end - start));
        return t * t * (3 - 2 * t);
    }
}
