// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public readonly record struct ViewerStagePath(string? Backend, string? Reason)
{
    public bool TryGpu() => Backend == "GPU";

    public ViewerStagePath Complete(bool usedGpu, bool current = true, string? failure = null)
    {
        if (!current) return new(null, "cancelled");
        return TryGpu() && !usedGpu ? new("CPU", failure ?? "gpu-render-failed") : this;
    }
}

public static class ViewerRenderPolicy
{
    public static ViewerStagePath Select(bool useGpu, bool active = true, bool supported = true,
        bool eligible = true, string adapter = "ready", long? requiredBytes = null,
        long? availableBytes = null, bool current = true)
    {
        if (!current) return new(null, "cancelled");
        if (!active) return new(null, null);
        if (!useGpu) return new("CPU", null);
        if (!supported) return new("CPU", "stage-unsupported");
        if (!eligible) return new("CPU", "workload-ineligible");
        if (adapter != "ready") return new("CPU", adapter switch {
            "initializing" => "adapter-initializing",
            "cooldown" => "adapter-cooldown",
            _ => "adapter-unavailable"
        });
        if (requiredBytes is { } required) {
            if (availableBytes is null) return new("CPU", "budget-unavailable");
            if (required > availableBytes.Value) return new("CPU", "budget-insufficient");
        }
        return new("GPU", null);
    }
}
