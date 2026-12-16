// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.Json.Serialization;

namespace Zakfo.Unphased.Core;

public readonly record struct ViewerShadowRaster(ViewerCrop Crop, int Width, int Height);

// The dock keeps an overview beneath an independently rendered crop. A server
// reply carries one mask and can directly return a crop on a settled globe.
[method: JsonConstructor]
public readonly record struct ViewerShadowInput(double FitDiameter, double Zoom,
    ViewerShadowRaster? Viewport = null, bool Enabled = true, bool Globe = false,
    bool Moving = false, bool FullResolution = false, bool HasTerrain = true,
    bool SeparateOverview = false, int CurrentOverviewWidth = 0, bool CurrentCropCovers = false);

public enum ViewerShadowStage { Skip, Reuse, Overview, Refine }

public readonly record struct ViewerShadowPlan(ViewerShadowStage Stage, string Reason,
    ViewerShadowRaster? Raster = null);

// Mars shades inside the frame. The host supplies layer availability after visibility filtering.
public readonly record struct MarsShadowInput(bool Enabled, bool Global, bool Regional,
    bool RegionalWeightPositive, bool Moving, bool Full, bool ReducedMotionRays);
public readonly record struct MarsShadowPlan(bool Global, bool Regional, bool Trace, bool Full, bool AllowGpu);

public static class ViewerShadowStages
{
    public static MarsShadowPlan PlanMars(MarsShadowInput input) {
        bool global = input.Enabled && input.Global;
        bool regional = input.Enabled && input.Regional && input.RegionalWeightPositive;
        bool trace = (global || regional) && (!input.Moving || input.ReducedMotionRays);
        return new(global, regional, trace, trace && !input.Moving && input.Full, trace && !input.Moving);
    }

    public const int ReliefSize = 768, MaxReliefSize = 1536;
    public const int GlobePreviewSize = 256, GlobeSize = 512;
    public static readonly ViewerCrop FullDisc = new(-1, -1, 2, 2);

    public static int OverviewResolution(double diameter, bool fullResolution) => fullResolution
        ? (int)Math.Clamp(Math.Round(diameter / 256) * 256, ReliefSize, MaxReliefSize) : ReliefSize;

    public static bool NeedsVisibleCrop(double fitDiameter, double zoom) =>
        zoom > 1.05 || fitDiameter > MaxReliefSize;

    private static bool OnDisc(ViewerShadowRaster viewport) =>
        viewport.Width > 0 && viewport.Height > 0 && viewport.Crop.Width > 0 && viewport.Crop.Height > 0 &&
        double.IsFinite(viewport.Crop.Width) && double.IsFinite(viewport.Crop.Height) &&
        double.IsFinite(viewport.Crop.X) && double.IsFinite(viewport.Crop.Y) &&
        viewport.Crop.X <= 1 && viewport.Crop.Y <= 1 &&
        viewport.Crop.X + viewport.Crop.Width >= -1 && viewport.Crop.Y + viewport.Crop.Height >= -1;

    public static ViewerShadowPlan Plan(ViewerShadowInput input) {
        if (!input.Enabled) return new(ViewerShadowStage.Skip, "shadows-off");
        if (input.Viewport is { } invalid && !OnDisc(invalid))
            return new(ViewerShadowStage.Skip, "outside-disc");

        bool dock = input.SeparateOverview;
        if (dock && input.Globe && input.Moving)
            return input.CurrentOverviewWidth > 0
                ? new(ViewerShadowStage.Reuse, "moving-globe-mask")
                : new(ViewerShadowStage.Skip, "moving-globe");

        bool wantsCrop = input.Viewport.HasValue && !input.Moving && (input.Globe
            ? !dock && input.HasTerrain && (input.FullResolution || input.Zoom > 1.05)
            : NeedsVisibleCrop(input.FitDiameter, input.Zoom));
        int size = input.Globe ? GlobeSize : input.Moving && !dock ? GlobePreviewSize
            : OverviewResolution(input.FitDiameter * input.Zoom, input.FullResolution);

        // A current overview can remain underneath a pending crop. On returning
        // to fit, its size must again match the selected overview quality.
        bool needsOverview = dock && (input.CurrentOverviewWidth <= 0 ||
            (!wantsCrop && input.CurrentOverviewWidth != size));
        if (needsOverview || (!dock && !wantsCrop))
            return new(ViewerShadowStage.Overview, "full-disc", new(FullDisc, size, size));
        if (wantsCrop && !input.CurrentCropCovers)
            return new(ViewerShadowStage.Refine, "visible-crop", input.Viewport);
        return new(ViewerShadowStage.Reuse, wantsCrop ? "current-crop" : "current-overview");
    }
}
