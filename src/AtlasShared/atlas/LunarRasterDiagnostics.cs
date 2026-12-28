// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Features.atlas;

internal static partial class LunarRasterDiagnostics {
    internal static Action<string> StandaloneReport { private get; set; }

    internal static void Error(string message, Exception error) {
        if (StandaloneReport is { } report) report($"{message} {error.Message}");
        else HostError(message, error);
    }

    internal static void Info(string message) {
        if (StandaloneReport is { } report) report(message);
        else HostInfo(message);
    }

    static partial void HostInfo(string message);
    static partial void HostError(string message, Exception error);
}
