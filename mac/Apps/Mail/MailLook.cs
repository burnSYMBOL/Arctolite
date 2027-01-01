using System.Text;
using Arctolite.Services;
using MimeKit;

namespace Arctolite.UI.Apps.Mail;

/// <summary>
/// Looking at attachments without saving or opening them, and dragging them out. What macOS has to see is a copy in Mail's own
/// folder, marked as downloaded and never runnable; it's deleted when the look ends (a dragged one a day later, as Finder takes its time).
/// Files that can run something are never shown or dragged: they're only saved, after a question.
/// </summary>
sealed partial class MessageView
{
    static string Handed => Path.Combine(AppHost.DataDir(MailApp.Info), "Attachments in use");
    /// <summary>For the checks: what Finder would have been given.</summary>
    internal static Action<string>? DragStandIn { get; set; }
    /// <summary>For the checks: how the file on show is shown ("picture", "text", "quicklook", "no").</summary>
    internal string Looks { get; private set; } = "";

    static async Task<string> HandOut(MimeEntity e, string name)
    {
        await Task.Run(() => { if (Directory.Exists(Handed)) foreach (var d in Directory.GetDirectories(Handed)) if (DateTime.UtcNow - Directory.GetCreationTimeUtc(d) > TimeSpan.FromDays(1)) PutAway(d); });
        var at = Path.Combine(Handed, Guid.NewGuid().ToString("N")[..12]); Directory.CreateDirectory(at); var p = Path.Combine(at, name); await MailSafe.Write(p, e); return p;
    }
    static void PutAway(string folder) { try { Directory.Delete(folder, true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log.Info("Mail attachment: " + x.GetType().Name); } }

    // ───────── looking ─────────

    static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".markdown", ".csv", ".tsv", ".log", ".json", ".xml", ".yaml", ".yml", ".ini", ".conf", ".ics", ".vcf", ".srt", ".diff", ".patch", ".c", ".h", ".cs", ".java", ".swift", ".css", ".sql", ".tex" };
    static readonly HashSet<string> PictureKinds = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".heic", ".heif", ".tif", ".tiff" };

    internal async Task LookAt(MimeEntity first)
    {
        if (_parts is not { } m || _w.Sheet.IsOpen) return; var all = m.Files.ToList(); int at = Math.Max(0, all.IndexOf(first)); var used = new List<string>(); int turn = 0; string? then = null;
        await _w.Sheet.Show<bool?>(done =>
        {
            var box = new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = Skin.Surface, Height = Math.Clamp(_w.Bounds.Height - 250, 180, 900), Margin = new Thickness(0, 10, 0, 0) }; var name = Ui.Text("", 17, Skin.Text, FontWeight.Bold); name.TextTrimming = TextTrimming.CharacterEllipsis; var facts = Ui.Text("", 13, Skin.SubText); var s = new StackPanel { Focusable = true, FocusAdorner = null }; s.Children.Add(name); s.Children.Add(facts); s.Children.Add(box);
            var back = new GlassButton(Glyph.ChevronLeft, null, circle: true); AutomationProperties.SetName(back, "Previous attachment"); var next = new GlassButton(Glyph.ChevronRight, null, circle: true); AutomationProperties.SetName(next, "Next attachment"); var save = new GlassButton("sf:square.and.arrow.down", "Save to Downloads"); var open = new GlassButton("sf:arrow.up.forward.app", "Save and open"); var close = new GlassButton(null, "Close", accent: true);
            void Put(string how, Control c) { Looks = how; box.Child = c; } Control Say(string glyph, string t) { var x = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 12, Margin = new Thickness(24) }; var i = Ui.Icon(glyph, 40, Skin.SubText); i.HorizontalAlignment = HorizontalAlignment.Center; x.Children.Add(i); var w = Ui.Text(t, 14, Skin.SubText, wrap: true); w.TextAlignment = TextAlignment.Center; w.MaxWidth = 420; x.Children.Add(w); return x; }
            Control Text(string t) => new ScrollViewer { Content = new SelectableTextBlock { Text = t, TextWrapping = TextWrapping.Wrap, FontFamily = Skin.UiFont, FontSize = Skin.Fs(14), Foreground = Skin.Text, Margin = new Thickness(18, 14) } };
            async Task Show()
            {
                int mine = ++turn; var e = all[at]; var n = MailSafe.FileName(e); name.Text = n; facts.Text = all.Count > 1 ? $"{at + 1} of {all.Count}" : "Attachment"; back.IsVisible = next.IsVisible = all.Count > 1; back.IsEnabled = at > 0; next.IsEnabled = at < all.Count - 1; bool risky = MailSafe.Risky(n); open.IsVisible = !risky && e is not MessagePart; Put("", new Panel());
                if (risky) { Put("no", Say("sf:exclamationmark.triangle", $"“{Short(n)}” can run something or change settings, so Mail doesn't open it. Save it only if you trust the sender and expected this file.")); return; }
                try
                {
                    if (e is MessagePart { Message: { } inner }) { var t = await Task.Run(() => MailBody.Plain(inner)); if (mine == turn) Put("text", Text($"{MailSafe.Sender(inner.From.Mailboxes.FirstOrDefault()?.Name, inner.From.Mailboxes.FirstOrDefault()?.Address)}\n{MailSafe.Line(inner.Subject)}\n\n{t}")); return; }
                    var p = await HandOut(e, n); used.Add(Path.GetDirectoryName(p)!); long size = new FileInfo(p).Length; if (mine != turn) return; facts.Text = MailSafe.Size(size) + (all.Count > 1 ? $" · {at + 1} of {all.Count}" : ""); var ext = Path.GetExtension(n); if (size == 0) { Put("no", Say("sf:doc", "This file is empty.")); return; }
                    if (Words.Contains(ext)) { var t = await Task.Run(() => { using var f = File.OpenRead(p); var b = new byte[(int)Math.Min(f.Length, 400_000)]; int got = f.ReadAtLeast(b, b.Length, false); string x; try { x = new UTF8Encoding(false, true).GetString(b, 0, got); } catch (DecoderFallbackException) { x = f.Length > got ? Encoding.UTF8.GetString(b, 0, got) : Encoding.Latin1.GetString(b, 0, got); } return f.Length > got ? x + "\n\n… (only the beginning is shown)" : x; }); if (mine == turn) Put("text", Text(t)); return; }
                    if (PictureKinds.Contains(ext)) { var pic = await Task.Run(() => Ui.Decode(p, 2400)); if (mine != turn) return; if (pic is not null) { Put("picture", new Image { Source = pic, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(8) }); return; } }
                    Put("quicklook", QuickLookView.Possible ? new QuickLookView(p) : Say("sf:doc.richtext", "Quick Look shows this file here."));
                }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException or FormatException) { if (mine == turn) Put("no", Say("sf:exclamationmark.triangle", "It can't be shown: " + x.Message)); }
            }
            void Step(int by) { if (at + by < 0 || at + by >= all.Count) return; at += by; _w.Go(Show()); s.Focus(); }
            back.Click += () => Step(-1); next.Click += () => Step(1); save.Click += () => { then = "save"; done(true); }; open.Click += () => { then = "open"; done(true); }; close.Click += () => done(null);
            s.KeyDown += (_, k) => { if (k.KeyModifiers != KeyModifiers.None) return; if (k.Key == Key.Left) Step(-1); else if (k.Key == Key.Right) Step(1); else if (k.Key == Key.Space && k.Source == s) done(null); else return; k.Handled = true; }; s.Loaded += (_, _) => s.Focus(); s.Children.Add(SheetHost.Buttons(back, next, save, open, close)); _w.Go(Show()); return s;
        }, Math.Clamp(_w.Bounds.Width - 120, 420, 900));
        turn++; Looks = ""; await Task.Run(() => used.ForEach(PutAway)); if (then is not null) await Save(all[at], MailSafe.FileName(all[at]), Storage.UserFolder("Downloads"), then == "open" ? 1 : 0);
    }

    // ───────── dragging out ─────────

    /// <summary>A file's button can be dragged into a folder or another app.</summary>
    void Draggable(GlassButton b, MimeEntity e, string name, Action click)
    {
        PointerPressedEventArgs? press = null; Point from = default; bool dragged = false; b.Click += () => { if (dragged) { dragged = false; return; } click(); };
        b.AddHandler(PointerPressedEvent, (_, x) => { dragged = false; press = x.GetCurrentPoint(b).Properties.IsLeftButtonPressed ? x : null; from = x.GetPosition(b); }, RoutingStrategies.Tunnel, true); b.AddHandler(PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel, true);
        b.AddHandler(PointerMovedEvent, (_, x) => { if (press is not { } p || (x.GetPosition(b) - from) is var d && Math.Sqrt(d.X * d.X + d.Y * d.Y) < 8) return; press = null; dragged = true; _w.Go(DragOut(p, e, name)); }, RoutingStrategies.Tunnel, true);
    }
    async Task DragOut(PointerPressedEventArgs press, MimeEntity e, string name)
    {
        if (MailSafe.Risky(name)) { _w.Toast($"“{Short(name)}” can run something, so it isn't dragged.", "Save…", () => _w.Go(SaveAs(e, name))); return; }
        var p = await HandOut(e, name); if (DragStandIn is { } see) { see(p); return; } if (MacApp.Headless || TopLevel.GetTopLevel(this) is not { } top) return;
        try { if (await Avalonia.Platform.Storage.StorageProviderExtensions.TryGetFileFromPathAsync(top.StorageProvider, p) is not { } f) return; var item = new DataTransferItem(); item.SetFile(f); var data = new DataTransfer(); data.Add(item); press.Pointer.Capture(null); await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy); } catch (Exception x) when (x is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException) { Log.Note("Mail drag: " + x.GetType().Name); }
    }
}
