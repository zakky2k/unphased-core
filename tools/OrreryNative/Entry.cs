// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Windows;
using System.Windows.Controls;

public static class Entry {
    public static (FrameworkElement View, Action<string> Send, IDisposable Lifetime) Open(
        string folder, string destinations, Action<string> receive, Action<Exception> fail) {
        var native = new NativeSurface(false) { Destinations = destinations, Failed = fail };
        try {
            var host = new Grid { Children = { native.View } };
            native.Open(folder, "", receive).GetAwaiter().GetResult();
            return (host, native.Send, native);
        } catch {
            native.Dispose();
            throw;
        }
    }
}
