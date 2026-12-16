// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Globalization;

namespace Zakfo.Unphased.Core;

public sealed record DisplayFormat(string Order = "ymd", bool Twelve = false, bool TimeFirst = false) {
    public string DatePattern => Order switch { "dmy" => "dd'/'MM'/'yyyy", "mdy" => "MM'/'dd'/'yyyy", _ => "yyyy-MM-dd" };
    public string TimePattern(bool seconds = false) =>
        (Twelve ? "hh:mm" : "HH:mm") + (seconds ? ":ss" : "") + (Twelve ? " tt" : "");
    public string Date(DateTime value) => value.ToString(DatePattern, CultureInfo.InvariantCulture);
    public string Time(DateTime value, bool seconds = false) => value.ToString(TimePattern(seconds), CultureInfo.InvariantCulture);
    public string Clock(DateTimeOffset value, bool utc, bool seconds = false) {
        if (utc) value = value.ToUniversalTime();
        string label = utc ? "UTC" : "Local";
        string text = Time(value.DateTime, seconds);
        string zone = utc ? "" : " (UTC" + value.ToString("zzz", CultureInfo.InvariantCulture) + ")";
        return (TimeFirst ? text + " " + label : label + ": " + text) + zone;
    }
}
