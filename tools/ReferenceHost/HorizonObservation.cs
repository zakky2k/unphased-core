// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using CosineKitty;
using Zakfo.Unphased.Core;

internal sealed record HorizonObservation(double[] Synthetic, double[] Moon, double[] M31)
{
    internal static HorizonObservation Observe(PlannerChartData chart, Site site)
    {
        (double, double)[] points = [(0, 16), (40, 45), (120, 12), (180, 8), (245, 36), (290, 13)];
        var start = chart.Interval.StartUtc;
        var windows = chart.Days[0].Windows;
        double[] Project(Func<double, (double, double)> track) {
            var samples = PlannerHorizon.Project(chart.Interval.DurationMinutes, 0, track,
                azimuth => PlannerHorizon.AltitudeAt(points, azimuth))!;
            var at = PlannerHorizon.SampleAt(samples, 420);
            return [Math.Round(at.Azimuth, 3), Math.Round(at.Altitude, 3), Math.Round(at.Horizon, 3),
                Math.Round(at.Clearance, 3), PlannerHorizon.ClearMinutes(samples, windows.Dark),
                PlannerHorizon.ClearMinutes(samples, windows.Moonless)];
        }

        double[] altitude = [30, 10, 20, 30, 30];
        var synthetic = PlannerHorizon.Project(20, 20, m => (altitude[(int)m / 5], 0), _ => 20)!;
        HorizonSample[] east = [new(0, 359, 10, 0), new(5, 1, 10, 0)];
        HorizonSample[] west = [new(0, 1, 10, 0), new(5, 359, 10, 0)];
        (double, double)[] seam = [(10, 10), (180, 20), (350, 30)];
        double[] result = [PlannerHorizon.AltitudeAt(seam, 355), PlannerHorizon.AltitudeAt(seam, 0),
            PlannerHorizon.AltitudeAt(seam, 5), PlannerHorizon.SampleAt(east, 2.5).Azimuth,
            PlannerHorizon.SampleAt(west, 2.5).Azimuth, PlannerHorizon.TimeAboveHorizon(synthetic, 2, 18),
            PlannerHorizon.ClearMinutes(synthetic, [(6, 14)]), PlannerHorizon.SampleAt(synthetic, 10).Clearance,
            PlannerHorizon.Project(20, 20, _ => (20, 0), null) is null ? 0 : 1,
            PlannerHorizon.Project(12, 18, _ => (20, 0), _ => 0)!.Length];
        return new(result, Project(PlannerHorizon.ObserverTrack(site, start, Body.Moon)),
            Project(PlannerHorizon.ObserverTrack(site, start, .7123, 41.269)));
    }
}
