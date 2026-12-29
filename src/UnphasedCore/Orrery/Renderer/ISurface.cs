// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Windows;

interface ISurface : IDisposable {
    FrameworkElement View { get; }
    Task Open(string folder, string profile, Action<string> receive);
    void Send(string json);
    Task Capture(string path);
    Task<string> Frames();
}
