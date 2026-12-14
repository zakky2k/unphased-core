// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
namespace Zakfo.Unphased.Core;

using System.Globalization;

public static class PlannerClockText
{
    public const string UtcPrefix = "UTC:";

    public static string Local(DateTimeOffset local) =>
        local.ToString("'Local:' HH:mm '(UTC'zzz')'", CultureInfo.InvariantCulture);

    public static string UtcTime(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
}
