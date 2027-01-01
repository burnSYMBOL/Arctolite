using Arctolite.Core.Files;
using Arctolite.Files;
using Arctolite.Services;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>Arctolite Files: connecting to servers, which then are drives like any other.</summary>
public sealed partial class FilesWindow
{
    static readonly HashSet<string> _connecting = [];
    public async Task ConnectSheet(string start = "")
    {
        IDisposable? look = null; string? typed; try { typed = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Connect to a server", "A shared folder on another computer, a network drive or a WebDAV address. macOS asks for the name and password itself and can keep them in your Keychain; Files doesn't see them."));
            var box = new GlassTextBox("smb://nas/films, or just the server's name", start, 15) { Margin = new(0, 0, 0, 6) }; AutomationProperties.SetName(box.Box, "Address"); s.Children.Add(box); var hint = Ui.Text("Without a beginning it's a Windows or Mac share (SMB). WebDAV starts with https://. FTP can only be read.", 12, Skin.SubText, wrap: true); hint.Margin = new(2, 0, 0, 10); s.Children.Add(hint);
            // Who is nearby: looked for only while this is open.
            var near = new StackPanel(); var nearHead = Ui.Text("Nearby", 13, Skin.SubText, FontWeight.SemiBold); nearHead.Margin = new(2, 4, 0, 6); s.Children.Add(nearHead); s.Children.Add(near); var found = new HashSet<NearServer>(); bool over = false, asking = false; (string Text, bool Settings)? trouble = null;
            void Near()
            {
                near.Children.Clear(); foreach (var v in found.Where(v => v.Type != "_afpovertcp._tcp" || !found.Contains(v with { Type = "_smb._tcp" })).OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(v => v.Order)) { var b = new GlassButton("sf:network", Nearby.Shown(v.Name) + "  ·  " + v.Kind) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new(0, 0, 0, 6) }; b.Click += () => _ = Choose(v); near.Children.Add(b); }
                if (trouble is not { } t) { if (near.Children.Count == 0) { var l = Ui.Text("Servers on your network show up here as soon as they answer.", 12.5, Skin.SubText, wrap: true); l.Margin = new(2, 0, 0, 10); near.Children.Add(l); } return; }
                var no = Ui.Text(t.Text, 12.5, Skin.Text, wrap: true); no.Margin = new(2, 0, 0, 8); near.Children.Add(no); if (t.Settings) { var b = new GlassButton(null, "Open System Settings") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 0, 0, 10) }; b.Click += () => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_LocalNetwork"); near.Children.Add(b); }
            }
            async Task Choose(NearServer v)
            {
                if (asking) return; asking = true; hint.Foreground = Skin.SubText; hint.Text = $"Asking “{Nearby.Shown(v.Name)}” for its address…"; var at = await Nearby.Where(v); asking = false; if (over) return; if (at is not null) { done(at); return; } hint.Foreground = Skin.Danger; hint.Text = $"“{Nearby.Shown(v.Name)}” doesn't answer any more.";
            }
            void Stop() { over = true; look?.Dispose(); look = null; } near.DetachedFromVisualTree += (_, _) => Stop(); // (also when the whole window closes)
            look = Nearby.Look((v, there) => Dispatcher.UIThread.Post(() => { if (over) return; if (there ? found.Add(v) : found.Remove(v)) Near(); }), refused => Dispatcher.UIThread.Post(() => { if (over) return; trouble = refused ? ("macOS doesn't let Files use your local network, so servers near you can't be shown. Turn Arctolite Files on in System Settings, under Privacy & Security › Local Network.", true) : ("Servers near you can't be looked for right now. You can still type an address.", false); Near(); })); Near();
            if (M.Servers.Count > 0) { var l = Ui.Text("Before", 13, Skin.SubText, FontWeight.SemiBold); l.Margin = new(2, 4, 0, 6); s.Children.Add(l); foreach (var v in M.Servers.ToList()) { var row = new DockPanel { Margin = new(0, 0, 0, 6) }; var x = IconButton("sf:xmark", "Forget " + v.Name, () => { M.Servers.Remove(v); FilesApp.Save(); s.Children.Remove(row); EachWindow(w => w.BuildSidebar()); }, 40); DockPanel.SetDock(x, Dock.Right); row.Children.Add(x); var b = new GlassButton("sf:network", v.Name + "  ·  " + v.Url) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true }; b.Click += () => done(v.Url); row.Children.Add(b); s.Children.Add(row); } }
            var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); var ok = new GlassButton(null, "Connect", accent: true); void Go() { if (ServerAddress.Read(box.Text).Problem is { } p) { hint.Text = p; hint.Foreground = Skin.Danger; box.Box.Focus(); } else done(box.Text); } ok.Click += Go; box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Go(); } }; s.Children.Add(SheetHost.Buttons(no, ok)); Dispatcher.UIThread.Post(() => box.Box.Focus()); return new ScrollViewer { Content = s };
        }, 560); } finally { look?.Dispose(); } if (typed is not null) await Connect(typed);
    }
    /// <summary>Connects and goes there; the server is remembered (its address, never a password).</summary>
    internal async Task Connect(string typed)
    {
        var (url, bad) = ServerAddress.Read(typed); if (url is null) { Toast(bad!); return; } if (!_connecting.Add(url)) { Toast("Still connecting…"); return; } Toast($"Connecting to “{ServerAddress.Title(url)}”…");
        try
        {
            var (at, no) = await Task.Run(() => Servers.Connect(url)); if (at is null) { if (no is not null && await Sheets.Confirm("That didn't work", no, "Change the address", cancel: "Close")) await ConnectSheet(url); return; }
            M.Servers.RemoveAll(s => s.Url == url); M.Servers.Insert(0, new() { Url = url, Name = ServerAddress.Title(url) }); if (M.Servers.Count > 12) M.Servers.RemoveRange(12, M.Servers.Count - 12); FilesApp.Save(); await ReadDrives(); EachWindow(w => w.BuildSidebar()); await _active.Go(at);
        }
        finally { _connecting.Remove(url); }
    }
}
