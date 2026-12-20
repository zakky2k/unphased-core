// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Windows;
#if !NATIVE_ONLY
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
#endif

interface ISurface : IDisposable {
    FrameworkElement View { get; }
    Task Open(string folder, string profile, Action<string> receive);
    void Send(string json);
    Task Capture(string path);
    Task<string> Frames();
    const string Meter = """
        globalThis.frameTimes=[];
        const schedule=globalThis.requestAnimationFrame.bind(globalThis);
        globalThis.requestAnimationFrame=callback=>schedule(t=>{
            if(globalThis.frameTimes.length<2048)globalThis.frameTimes.push(t);
            callback(t);
        });
        """;
    const string Take = "globalThis.frameTimes.splice(0)";
}

#if !NATIVE_ONLY
sealed class WebSurface : ISurface {
    const string Page = "https://orrery.unphased.invalid/viewport.html";
    readonly WebView2CompositionControl control = new();
    public FrameworkElement View => control;

    public async Task Open(string folder, string profile, Action<string> receive) {
        var env = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        await control.EnsureCoreWebView2Async(env);
        var core = control.CoreWebView2;
        Console.WriteLine("WebView2 " + env.BrowserVersionString);
        core.SetVirtualHostNameToFolderMapping("orrery.unphased.invalid", folder, CoreWebView2HostResourceAccessKind.DenyCors);
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += (_, e) => { if (e.Source == Page) receive(e.WebMessageAsJson); };
        await core.AddScriptToExecuteOnDocumentCreatedAsync(ISurface.Meter);
        core.Navigate(Page);
    }
    public Task<string> Frames() => control.CoreWebView2.ExecuteScriptAsync(ISurface.Take);
    public void Send(string json) => control.CoreWebView2.PostWebMessageAsJson(json);
    public async Task Capture(string path) {
        using var output = System.IO.File.Create(path);
        await control.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
    }
    public void Dispose() => control.Dispose();
}
#endif
