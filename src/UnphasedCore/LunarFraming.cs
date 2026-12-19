// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Core;

/// <summary>Disc layout in the caller's display units and crop in normalized disc radii.</summary>
public readonly record struct LunarFraming(double FitDiameter, double Radius, ViewerCrop Crop) {
    public static double Fit(double width, double height, double displayScale = 1) =>
        Math.Max(0, Math.Min(width, height) - 16 * displayScale);

    public static LunarFraming Viewer(double width, double height, double zoom, double panX, double panY,
        double displayScale = 1) {
        double fit = Fit(width, height, displayScale);
        double radius = fit / 2 * zoom;
        return new(fit, radius, new ViewerCrop(panX - width / (2 * radius), panY - height / (2 * radius),
            width / radius, height / radius));
    }

    // Recipe previews fill the height at 1x and have no Viewer margin.
    public static ViewerCrop Preview(int width, int height, double zoom, double centreX = 0, double centreY = 0) {
        double vertical = 2 / zoom, horizontal = vertical * width / height;
        return new(centreX - horizontal / 2, centreY - vertical / 2, horizontal, vertical);
    }

    public static double GlobeZoomLimit(bool photo) => photo ? 24 : 12;
    public static double PhotoFactor(int width) => width / 8192d;
    public static double AtlasZoomLimit(double resolutionFactor) => 12 * Math.Clamp(resolutionFactor, 1, 4);
}
