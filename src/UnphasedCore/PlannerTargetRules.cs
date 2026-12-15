// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

public static class PlannerTargetRules
{
    public const int MaximumPlotted = 10;

    public static bool ValidCoordinates(double raHours, double decDegrees) =>
        double.IsFinite(raHours) && raHours is >= 0 and < 24 &&
        double.IsFinite(decDegrees) && Math.Abs(decDegrees) <= 90;

    public static bool SamePosition(double ra, double dec, double otherRa, double otherDec) =>
        Math.Abs(ra - otherRa) < 1e-6 && Math.Abs(dec - otherDec) < 1e-5;
}
