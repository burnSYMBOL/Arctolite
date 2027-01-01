using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.UI.Browser;

/// <summary>The downloads: the list, the card when one is done, opening them (never by themselves).</summary>
public sealed partial class BrowserWindow
{
    StackPanel? _downloadList; string _downloadFind = ""; readonly Dictionary<DownloadItem, (TextBlock Text, Border Bar, DownloadState State)> _downloadRows = new();
    void OnDownloads()
    {
        if (_closing) return; if (_buttons.TryGetValue(ToolbarLayout.Downloads, out var b)) { RefreshDownloadButton(b); } if (_downloadList is null) return; bool same = _downloadRows.Count == DownloadHistory.Search(Downloads.Items, _downloadFind).Count() && _downloadRows.All(r => r.Key.State == r.Value.State); if (!same) { FillDownloads(); return; } foreach (var (i, r) in _downloadRows) if (i.State == DownloadState.Downloading) { r.Text.Text = StatusOf(i); r.Bar.Width = BarWidth(i); }
    }
    void RefreshDownloadButton(GlassButton b) { b.IsVisible = Downloads.AnyRunning || Downloads.Items.Any(i => i.When > DateTime.Now.AddDays(-1)); b.GlyphText = Downloads.AnyRunning ? "sf:arrow.down.circle.fill" : "sf:arrow.down.circle"; b.SetForeground(Downloads.AnyRunning ? P.AccentInk : P.Text); if (Downloads.AnyRunning) b.ToolTip = $"Downloads: {Downloads.Items.Count(i => i.Live is not null)} running"; else b.ToolTip = "Downloads"; }
    static double BarWidth(DownloadItem i) => i.Total > 0 ? Math.Clamp(300.0 * i.Received / i.Total, 3, 300) : 40;
    static string StatusOf(DownloadItem i) => i.State == DownloadState.Failed && i.Reason.Length > 0 ? i.Reason : i.State == DownloadState.Paused && i.Reason.Length > 0 ? "Interrupted: " + i.Reason : DownloadText.Status(i, i.Rate.BytesPerSecond, i.Rate.TimeLeft(i.Received, i.Total), DateTime.Now);

    /// <summary>The card (as a message with "Open"), or a notification when the browser is behind other windows.</summary>
    void OnFinished(DownloadItem i)
    {
        if (_closing || (Windows.FirstOrDefault(w => w.IsActive) ?? Windows.FirstOrDefault()) != this) return; RefreshBar(); if (i.State == DownloadState.Failed) { Toast($"“{i.Name}” couldn't be downloaded. {i.Reason}", "Downloads", () => DownloadsSheet()); return; } if (i.State != DownloadState.Done) return;
        if (S.DownloadCard) Toast($"Downloaded “{i.Name}” ({DownloadText.Size(i.Total)})", "Show in Finder", () => Mac.Reveal(i.FilePath)); if (!IsActive && !MacApp.Headless) Mac.Notify("Download finished", i.Private ? "A file from a private tab" : i.Name);
    }
    async Task OpenFile(DownloadItem i)
    {
        if (!await Task.Run(() => i.There)) { Toast("The file isn't there any more."); return; } if (Downloads.CanRun(i.Name) && !await Sheets.Confirm($"Open “{i.Name}”?", "This kind of file can run a program or change your Mac. Only open it when you know who made it." + (i.Url.Length > 0 ? $" It came from {Names.Site(i.Url)}." : ""), "Open", danger: true)) return;
        if (Path.GetExtension(i.Name).Equals(".pdf", StringComparison.OrdinalIgnoreCase) && S.OpenPdfsInReader && ArctoliteApps.Installed("reader")) ArctoliteApps.Open("reader", i.FilePath); else if (Path.GetExtension(i.FilePath).Equals(".crx", StringComparison.OrdinalIgnoreCase)) Dispatcher.UIThread.Post(() => _ = AddExtension(i.FilePath)); else OpenDownload(i.FilePath);
    }
    /// <summary>For the checks: what would have been opened.</summary>
    internal static Action<string>? FileStandIn { get; set; } static void OpenDownload(string p) { if (FileStandIn is { } see) see(p); else if (!Mac.Quiet) Mac.OpenFile(p); }

    void DownloadsSheet() => _ = ShowDownloads();
    async Task ShowDownloads()
    {
        if (Sheets.IsOpen) return; _downloadFind = ""; await Sheets.Show<bool?>(done =>
        {
            var root = new DockPanel { Height = Math.Max(300, Math.Min(560, Bounds.Height - 120)) }; void Top(Control c) { DockPanel.SetDock(c, Dock.Top); root.Children.Add(c); } Top(SheetHost.Header("Downloads", "Saved in " + Path.GetFileName(Downloads.Folder) + ". Nothing opens by itself.")); if (Downloads.Items.Count > 6) { var f = new GlassTextBox("Search downloads") { Margin = new Thickness(0, 0, 0, 8) }; f.Box.TextChanged += (_, _) => { _downloadFind = f.Text; FillDownloads(); }; Top(f); }
            var clear = new GlassButton(null, "Clear list"); clear.Click += () => { Downloads.Clear(); FillDownloads(); }; var show = new GlassButton(Glyph.Folder, "Open folder"); show.Click += () => { if (!Mac.Quiet) Mac.OpenFile(Downloads.Folder); }; var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var b = SheetHost.Buttons(clear, show, ok); DockPanel.SetDock(b, Dock.Bottom); root.Children.Add(b); _downloadList = new StackPanel { Margin = new Thickness(0, 0, 14, 0) }; root.Children.Add(new ScrollViewer { Content = _downloadList, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }); FillDownloads(); return root;
        }, 620); _downloadList = null; _downloadRows.Clear();
    }
    void FillDownloads()
    {
        if (_downloadList is not { } l) return; l.Children.Clear(); _downloadRows.Clear(); foreach (var i in DownloadHistory.Search(Downloads.Items, _downloadFind))
        {
            var r = new DockPanel(); var icon = Ui.Icon(i.State switch { DownloadState.Done => Path.GetExtension(i.Name).ToLowerInvariant() switch { ".pdf" => "sf:doc.richtext", ".zip" or ".gz" or ".7z" or ".rar" => "sf:doc.zipper", ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".heic" => "sf:photo", ".mp4" or ".mov" or ".mkv" => "sf:film", ".mp3" or ".m4a" or ".flac" or ".wav" => "sf:music.note", ".dmg" or ".pkg" => "sf:shippingbox", _ => "sf:doc" }, DownloadState.Failed or DownloadState.Blocked => "sf:exclamationmark.triangle", DownloadState.Cancelled => "sf:xmark.circle", _ => "sf:arrow.down.circle" }, 22, Skin.SubText); icon.Width = 34; icon.Margin = new Thickness(2, 0, 10, 0); DockPanel.SetDock(icon, Dock.Left); r.Children.Add(icon);
            var b = Row(); void Add(string glyph, string name, Action act) => b.Children.Add(Small(glyph, name, act)); switch (i.State) { case DownloadState.Downloading when i.Live is not null: Add("sf:pause", "Pause " + i.Name, () => Downloads.Pause(i)); Add(Glyph.Close, "Cancel " + i.Name, () => Downloads.Cancel(i)); break; case DownloadState.Paused when i.Live is not null: Add("sf:play", "Resume " + i.Name, () => { if (!Downloads.Resume(i)) Toast("It can't go on from here. Download it again."); }); Add(Glyph.Close, "Cancel " + i.Name, () => Downloads.Cancel(i)); break; case DownloadState.Done: Add(Glyph.Folder, "Show " + i.Name + " in Finder", () => Mac.Reveal(i.FilePath)); break; default: if (i.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Add(Glyph.Refresh, "Download " + i.Name + " again", () => Again(i)); break; }
            Border row = null!; Add(Glyph.More, "More for " + i.Name, () => DownloadMenu(i, row)); DockPanel.SetDock(b, Dock.Right); r.Children.Add(b); var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; x.Children.Add(Ui.Text(i.Name, 14)); var st = Ui.Text(StatusOf(i), 12, i.State == DownloadState.Failed ? Skin.Danger : Skin.SubText); x.Children.Add(st); var bar = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = Skin.AccentInk, HorizontalAlignment = HorizontalAlignment.Left, Width = BarWidth(i), Margin = new Thickness(0, 5, 0, 0), IsVisible = i.State is DownloadState.Downloading or DownloadState.Paused }; x.Children.Add(bar); r.Children.Add(x);
            row = new Border { Child = r, MinHeight = 54, Padding = new Thickness(6, 5), CornerRadius = new CornerRadius(11), Background = Brushes.Transparent }; AutomationProperties.SetName(row, "Download: " + i.Name); Kit.Pressable(row, () => { if (i.State == DownloadState.Done) _ = OpenFile(i); }, () => DownloadMenu(i, row), Skin.Hover); _downloadRows[i] = (st, bar, i.State); l.Children.Add(row);
        }
        if (l.Children.Count == 0) { var t = Ui.Text(_downloadFind.Length > 0 ? "No downloads match." : "No downloads yet.", 14, Skin.SubText); t.Margin = new Thickness(6, 16); l.Children.Add(t); }
    }
    void Again(DownloadItem i) { if (_cur is null) return; Downloads.Drop(i); Need(_cur).StartDownload(i.Url); }
    void DownloadMenu(DownloadItem i, Control at) => ShowMenu([new(Glyph.Open, "Open", i.State == DownloadState.Done ? () => _ = OpenFile(i) : null), new(Glyph.Folder, "Show in Finder", i.State == DownloadState.Done ? () => Mac.Reveal(i.FilePath) : null), new(Glyph.Copy, "Copy download link", i.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? () => CopyLink(i.Url) : null), new(Glyph.Refresh, "Download again", i.Live is null && i.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? () => Again(i) : null), new("-", "-", null), new(Glyph.Close, "Remove from list", () => Downloads.Drop(i)), new(Glyph.Delete, "Move file to the Trash", i.State == DownloadState.Done ? () => { if (Mac.Trash(i.FilePath, out _)) { Downloads.Drop(i); Toast($"“{i.Name}” is in the Trash"); } else Toast("It couldn't be moved to the Trash."); } : null, Danger: true)], at);
}
