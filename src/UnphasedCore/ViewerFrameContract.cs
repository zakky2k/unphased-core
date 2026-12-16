// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public readonly record struct ViewerCrop(double X, double Y, double Width, double Height);

public readonly record struct ViewerViewport(int Width, int Height, double Scale, double Zoom,
    double PanX, double PanY, double? Latitude, double? Longitude,
    ViewerCrop? Crop = null)
{
    public bool IsValid => Width > 0 && Height > 0 && double.IsFinite(Scale) && Scale > 0
        && double.IsFinite(Zoom) && Zoom > 0 && double.IsFinite(PanX) && double.IsFinite(PanY)
        && (Latitude is null || Latitude is >= -90 and <= 90)
        && (Longitude is null || double.IsFinite(Longitude.Value))
        && (Crop is not { } c || double.IsFinite(c.X) && double.IsFinite(c.Y)
            && double.IsFinite(c.Width) && c.Width > 0 && double.IsFinite(c.Height) && c.Height > 0);
}

public readonly record struct ViewerRenderRequest(string? Id, string Body, string CacheId,
    DateTimeOffset Instant, Site Site, string Mode, ViewerViewport Viewport, bool HorizonUp,
    bool Preview, bool UseGpu, bool FullResolutionShadows)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(CacheId) && Viewport.IsValid
        && double.IsFinite(Site.Elev) && Site.Lat is >= -90 and <= 90 && Site.Lon is >= -180 and <= 180
        && (Body == "moon" && Mode is "atlas" or "photo" or "globe"
            || Body == "mars" && Mode is "photo" or "globe"
            || Body == "mercury" && (Mode == "photo" || Mode == "globe" && !HorizonUp));
}

/// <summary>Frame evidence independent of the image representation used by the host.</summary>
public readonly record struct ViewerRenderOutcome(ViewerRenderRequest Request, string? PhotoBackend,
    string? ShadowBackend, string? Fallback, double? ElapsedMs, bool Completed = true)
{
    public bool CanPresent(string? activeId, bool cancelled) =>
        Completed && !cancelled && string.Equals(Request.Id, activeId, StringComparison.Ordinal);
}
