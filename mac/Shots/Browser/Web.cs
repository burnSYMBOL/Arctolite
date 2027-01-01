using Arctolite.UI;
using Arctolite.UI.Browser;

namespace Arctolite.Checks;

/// <summary>What the browser's checks do all the time: type an address, wait for a page, ask it something.</summary>
sealed class Web(Drive d)
{
    public Drive D => d; public BrowserWindow B => (BrowserWindow)d.W; public Tab T => B.Current!;
    public async Task Eq(Func<bool> f, string what, Func<string>? why = null, int ms = 8000) { bool ok = await d.Until(f, ms); d.Is(ok, what, ok ? null : why?.Invoke() ?? T.Title + " | " + T.Url); }
    public async Task<string> Js(string js, Tab? t = null, bool inside = false) { var r = (t ?? T).Pane!.Run(js, inside); await d.Until(() => r.IsCompleted, 8000); return r.IsCompleted ? await r : "?"; }
    /// <summary>Waits until the page's answer is this (JSON).</summary>
    public async Task Says(string js, string want, string what, int ms = 8000) { var s = System.Diagnostics.Stopwatch.StartNew(); string got; do { got = await Js(js); if (got == want) break; await d.Pump(80); } while (s.ElapsedMilliseconds < ms); d.Is(got == want, what, got == want ? null : got[..Math.Min(300, got.Length)]); }
    public async Task Go(string url, string title) { B.Load(T, url); await Eq(() => T.Title == title && !T.Loading, $"“{title}” opens"); }
    public async Task Draw() { if (T.Pane is { } p) { var x = p.Draw(); await d.Until(() => x.IsCompleted, 4000); } }
    public async Task Pic(string name) { await Draw(); await d.Pic(name); }
    public async Task Small(Func<Task> f) { double w = d.W.Width, h = d.W.Height; d.W.Width = 700; d.W.Height = 520; await d.Pump(300); await f(); d.W.Width = w; d.W.Height = h; await d.Pump(200); }
}
