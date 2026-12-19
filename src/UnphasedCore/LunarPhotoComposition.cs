// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;

namespace Zakfo.Unphased.Core;

/// <summary>Transition boundaries in percent of the fitted lunar disc.</summary>
public interface ILunarLayerBand {
    double Start { get; }
    double End { get; }
}

/// <summary>Resolve the visible layers once per view, then accumulate the graded BGR samples per pixel.</summary>
public struct LunarPhotoComposition {
    private Vector3 sum;
    public readonly Vector3 Color => Vector3.Clamp(sum, Vector3.Zero, new Vector3(255));
    public void Add(Vector3 color, float weight) => sum += color * weight;

    // Later layers cover earlier layers. Do not load assets hidden by an opaque layer.
    // The Windows recipe guarantees a base even for a caller-supplied band with nonzero bounds.
    public static IEnumerable<(T Band, float Weight)> Layers<T>(T[] bands, double zoom, bool opaqueBase = false)
        where T : ILunarLayerBand {
        float remaining = 1;
        for (int i = bands.Length - 1; i >= 0 && remaining > 0; i--) {
            var band = bands[i];
            float opacity = i == 0 && opaqueBase ? 1 : ViewerBlendPolicy.Weight(zoom * 100, band.Start, band.End);
            if (opacity <= 0) continue;
            yield return (band, remaining * opacity);
            remaining *= 1 - opacity;
        }
    }
}

/// <summary>A regional BGR sample with spatial coverage and low-frequency luminance.</summary>
public readonly record struct LunarPhotoLayer(Vector3 Color, float Weight, float LowLight) {
    // Resolve gaps front to back before applying the recipe's regional zoom transition.
    public LunarPhotoLayer Over(LunarPhotoLayer background) {
        float underneath = (1 - Weight) * background.Weight;
        if (underneath <= 0) return this;
        if (Weight <= 0) return background;
        float combined = Weight + underneath;
        float mix = underneath / combined;
        return new(Vector3.Lerp(Color, background.Color, mix), combined, LowLight + mix * (background.LowLight - LowLight));
    }

    public LunarPhotoLayer AtOpacity(float opacity) => this with { Weight = Weight * opacity };
    public Vector3 On(Vector3 backdrop) => Vector3.Lerp(backdrop, Color, Weight);
}
