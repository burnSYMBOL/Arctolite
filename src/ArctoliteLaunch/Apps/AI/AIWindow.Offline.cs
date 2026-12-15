using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Offline;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// Settings › Offline features: what works with no internet out of the box (sunrise and sunset, the moon, eclipses,
/// dates and holidays, unit conversion, the periodic table, maths…) and the downloads that add more — the places list
/// and an offline Wikipedia in several sizes — with download, pause, cancel and remove.
/// </summary>
internal sealed partial class AIWindow
{
    /// <summary>Offline pack downloads going on (they carry on while the sheet is closed).</summary>
    readonly Dictionary<string, ModelDownload> _packDownloads = new();
    Action? _redrawOffline;

    void BuildOfflineSection(StackPanel body, SettingsSession ss)
    {
        var host = new StackPanel();
        body.Children.Add(host);
        void Redraw()
        {
            host.Children.Clear();
            try { RenderOffline(host, ss, Redraw); }
            catch (Exception ex) { Log.Warn("AI offline section: " + ex); host.Children.Add(SettingsNote("This couldn't be shown: " + ex.Message, warn: true)); }
        }
        _redrawOffline = Redraw;
        host.Unloaded += (_, _) => { if (_redrawOffline == Redraw) _redrawOffline = null; };
        Redraw();
    }

    void RenderOffline(StackPanel body, SettingsSession ss, Action redraw)
    {
        bool offlineNow = SafeIsOffline();
        var now = SettingsSection(body, "Without the internet",
            "When there's no Wi-Fi (or “Never use the internet” is on in Web search), Arctolite AI answers from this PC and says so.");
        SettingsLine(now, offlineNow ? "Offline right now" : "Online right now",
            offlineNow ? "Questions are answered with the offline features below and the model's own knowledge." : "Web search is used as usual; the offline features take over by themselves when the connection goes.", null);
        SettingsLine(now, "Built in, nothing to download",
            "Sunrise, sunset and day length · moon phases · solar and lunar eclipses for a place · days until a date, holidays and time zones · unit conversion · the periodic table · calculator, percentages, loans and more. " +
            "US states, countries and about 250 big cities are known without the places pack.", null);
        string? wiki = null;
        try { wiki = _engine.OfflineEncyclopedia; } catch (Exception ex) { Log.Warn("AI offline encyclopedia: " + ex.Message); }
        SettingsLine(now, "General questions", wiki is not null
            ? $"Looked up in {wiki} and cited as “Offline Wikipedia”."
            : "Download an offline Wikipedia below so questions like “what is a crocodile?” are answered from an encyclopedia, not only from the model's memory.", null);

        var packs = SettingsSection(body, "Downloads", ss.S.Offline ? "“Never use the internet” is on, so nothing can be downloaded. Turn it off in Web search to download." : "Each one is checked after downloading and can be removed at any time.");
        foreach (var p in SafePacks())
        {
            if (packs.Children.Count > 0) packs.Children.Add(new Border { Height = 1, Background = Theme.GlassStroke });
            packs.Children.Add(PackCard(p, ss, redraw));
        }
    }

    bool SafeIsOffline()
    {
        try { return _engine.IsOffline; } catch (Exception) { return AIApp.Settings.Offline; }
    }

    IReadOnlyList<OfflinePackInfo> SafePacks()
    {
        try { return _engine.OfflinePacksAvailable; } catch (Exception ex) { Log.Warn("AI offline packs: " + ex.Message); return OfflinePacks.All; }
    }

    FrameworkElement PackCard(OfflinePackInfo p, SettingsSession ss, Action redraw)
    {
        bool installed = false;
        long onDisk = 0;
        try { installed = _engine.IsOfflinePackInstalled(p.Key); onDisk = _engine.OfflinePackBytesOnDisk(p.Key); }
        catch (Exception ex) { Log.Warn("AI offline pack state: " + ex.Message); }
        _packDownloads.TryGetValue(p.Key, out var dl);

        var card = new StackPanel { Margin = new Thickness(0, 12, 0, 12) };
        AutomationProperties.SetName(card, p.Name + (installed ? ", downloaded" : ""));
        var title = new WrapPanel();
        var name = Ui.Text(p.Name, 17, Theme.Text, FontWeights.SemiBold);
        name.Margin = new Thickness(0, 0, 10, 4);
        title.Children.Add(name);
        if (installed) title.Children.Add(Badge("Downloaded", GoodBrush));
        else if (p.Recommended) title.Children.Add(Badge("Recommended", GoodBrush, Glyph.StarFill));
        card.Children.Add(title);
        card.Children.Add(Line(p.Description, Theme.Text, 14));
        card.Children.Add(Line($"Download: {(p.Kind == OfflinePackKind.Places ? "about " : "")}{Bytes(p.Size)}" + (p.Articles is { } a ? $" · {a}" : "") + (installed && onDisk > 0 ? $" · on this PC: {Bytes(onDisk)}" : ""), Theme.SubText));

        var licence = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.UiFont, FontSize = Theme.Fs(12.5), Foreground = Theme.SubText, Margin = new Thickness(0, 4, 0, 0) };
        licence.Inlines.Add(new Run(p.Kind == OfflinePackKind.Places ? "From GeoNames · licence: " : "Wikipedia text via Kiwix · licence: "));
        var link = new Hyperlink(new Run(p.License)) { Foreground = P.AccentText };
        AutomationProperties.SetName(link, p.Name + " licence: " + p.License);
        link.Click += (_, e) => { e.Handled = true; OpenLink(p.LicenseUrl); };
        licence.Inlines.Add(link);
        card.Children.Add(licence);

        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        card.Children.Add(actions);
        if (dl is not null)
        {
            var meter = new DownloadMeter { Margin = new Thickness(0, 10, 0, 4) };
            if (dl.Last is { } last) meter.Report(last); else meter.SetText("Starting the download…", p.Kind == OfflinePackKind.Encyclopedia ? "Resumes where it stopped if it's interrupted." : "");
            dl.Listener = x => meter.Report(x);
            card.Children.Insert(card.Children.Count - 1, meter);
            var pause = new GlassButton("\uE769", "Pause");
            var cancel = new GlassButton(Glyph.Close, "Cancel") { Margin = new Thickness(8, 0, 0, 0) };
            pause.Click += () => dl.Cts.Cancel();
            cancel.Click += () => { dl.Cancelling = true; dl.Cts.Cancel(); };
            if (p.Kind == OfflinePackKind.Encyclopedia) actions.Children.Add(pause);
            actions.Children.Add(cancel);
            return card;
        }
        if (!installed)
        {
            var download = new GlassButton(Glyph.Download, $"Download ({Bytes(p.Size)})", accent: !ss.S.Offline);
            if (ss.S.Offline) { download.IsEnabled = false; download.Opacity = 0.5; download.ToolTip = "Offline is on (Settings › Web search)"; }
            AutomationProperties.SetName(download, "Download " + p.Name);
            download.Click += () => _ = DownloadPack(p, redraw);
            actions.Children.Add(download);
            if (onDisk > 0) card.Children.Insert(card.Children.Count - 1, Line($"A paused download ({Bytes(onDisk)}) continues from where it stopped.", Theme.SubText));
        }
        else
        {
            var remove = new GlassButton(Glyph.Delete, "Remove", danger: true);
            AutomationProperties.SetName(remove, "Remove " + p.Name);
            remove.Click += async () =>
            {
                if (!await Sheets.Confirm($"Remove {p.Name}?", $"Its files ({Bytes(onDisk)}) are deleted from this PC. You can download it again later.", "Remove", danger: true)) return;
                bool ok = false;
                try { ok = await Task.Run(() => _engine.DeleteOfflinePack(p.Key)); }
                catch (Exception ex) { Log.Warn("AI remove offline pack: " + ex.Message); }
                Toast(ok ? p.Name + " removed" : "It couldn't be removed (it may be in use).");
                (_redrawOffline ?? redraw)();
            };
            actions.Children.Add(remove);
        }
        return card;
    }

    async Task DownloadPack(OfflinePackInfo p, Action redraw)
    {
        if (_packDownloads.ContainsKey(p.Key)) return;
        if (p.Size > 2_000_000_000 && !await Sheets.Confirm($"Download {p.Name}?", $"It's a {Bytes(p.Size)} download and needs that much free space on this PC.", "Download")) return;
        var dl = new ModelDownload();
        _packDownloads[p.Key] = dl;
        redraw();
        using var live = Arctolite.UI.Notifications.LiveActivities.Job("ai.pack." + p.Key, "ai", "Downloading", p.Name);
        var progress = new Progress<DownloadProgress>(x => { dl.Last = x; dl.Listener?.Invoke(x); if (x.Total > 0) live.Report((double)x.Done / x.Total); });
        try
        {
            await _engine.DownloadOfflinePackAsync(p.Key, progress, dl.Cts.Token);
            _packDownloads.Remove(p.Key);
            if (!IsActive) Arctolite.UI.Notifications.AppAlerts.Finished("ai", p.Name + " is downloaded", "Ready to use offline in Arctolite AI.", "pack-" + p.Key);
            if (p.Kind == OfflinePackKind.Encyclopedia) { try { _engine.WarmUpOffline(); } catch (Exception ex) { Log.Warn("AI offline warm-up: " + ex.Message); } }
            Toast(p.Name + " is ready to use offline.");
        }
        catch (OperationCanceledException)
        {
            _packDownloads.Remove(p.Key);
            if (dl.Cancelling)
            {
                try { await Task.Run(() => _engine.DeleteOfflinePack(p.Key)); } catch (Exception ex) { Log.Warn("AI cancel offline download: " + ex.Message); }
                Toast("Download cancelled");
            }
            else Toast("Download paused. Download again to continue where it stopped.");
        }
        catch (NotSupportedException)
        {
            _packDownloads.Remove(p.Key);
            Toast("This version can't download offline features.");
        }
        catch (Exception ex)
        {
            _packDownloads.Remove(p.Key);
            Log.Warn("AI offline download: " + ex);
            Toast("The download didn't finish: " + ex.Message);
        }
        finally { dl.Cts.Dispose(); }
        (_redrawOffline ?? redraw)();
    }
}
