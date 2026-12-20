// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;

public static class Entry {
    public static (FrameworkElement View, Action<string> Send, IDisposable Lifetime) Open(
        string folder, string destinations, Action<string> receive, Action<Exception> fail) {
        var native = new NativeSurface(false) { Destinations = destinations, Failed = fail };
        try {
            static Brush Background(string scheme) => scheme switch {
                "Night" => Brushes.Black,
                "Enhanced" => new SolidColorBrush(Color.FromRgb(7, 19, 39)),
                _ => new SolidColorBrush(Color.FromRgb(11, 17, 28))
            };
            var host = new Grid { Background = Background("Default"), Children = { native.View } };
            // Skia leaves the empty sky transparent. Paint the host behind it just
            // as the browser paints the page background outside the scene filter.
            void Send(string json) {
                if (json.Contains("\"scheme\"", StringComparison.Ordinal)) {
                    using var message = JsonDocument.Parse(json);
                    if (message.RootElement.TryGetProperty("scheme", out var scheme))
                        host.Background = Background(scheme.GetString() ?? "Default");
                }
                native.Send(json);
            }
            native.Open(folder, "", receive).GetAwaiter().GetResult();
            return (host, Send, native);
        } catch {
            native.Dispose();
            throw;
        }
    }
}
