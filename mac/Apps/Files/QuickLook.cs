using Arctolite.Files;
using Arctolite.Services;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>
/// Space: a big look at the selected file without opening it (films and sound play, PDFs and office documents can be read to the
/// end, pictures, text, what's in an archive, and whatever else macOS' Quick Look knows). The arrow keys go on to the next file, Space or Esc closes.
/// </summary>
public sealed class QuickLookLayer : Grid
{
    readonly AppWindow _w; readonly Border _card = new() { CornerRadius = new(16), ClipToBounds = true, Margin = new(40, 56, 40, 32) }; readonly TextBlock _name = Ui.Text("", 14, null, FontWeight.SemiBold), _facts = Ui.Text("", 12, Skin.SubText); readonly Looker _body; Entry? _now;
    public bool IsOpen => IsVisible; public Entry? Now => _now; public event Action<int>? Stepped; public event Action<Entry>? OpenWanted; public event Action<Entry, Control>? ShareWanted;
    public QuickLookLayer(AppWindow w)
    {
        _w = w; _body = new Looker(w, live: true); IsVisible = false; Background = Skin.Dim; PointerPressed += (_, e) => { if (e.Source == this) { e.Handled = true; Close(); } }; var bar = new DockPanel { Height = 48, Margin = new(8, 0) }; void Side(Control c, Dock d) { DockPanel.SetDock(c, d); bar.Children.Add(c); }
        Side(_w.IconButton("sf:xmark", "Close", Close, 36), Dock.Left); var open = new GlassButton(null, "Open") { VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 0, 0) }; open.Click += () => { if (_now is { } n) { Close(); OpenWanted?.Invoke(n); } }; Side(open, Dock.Right); GlassButton share = null!; share = _w.IconButton("sf:square.and.arrow.up", "Share", () => { if (_now is { } n) ShareWanted?.Invoke(n, share); }, 36); Side(share, Dock.Right); Side(_w.IconButton("sf:chevron.right", "Next", () => Stepped?.Invoke(1), 36), Dock.Right); Side(_w.IconButton("sf:chevron.left", "Previous", () => Stepped?.Invoke(-1), 36), Dock.Right);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0) }; _name.TextTrimming = _facts.TextTrimming = TextTrimming.CharacterEllipsis; t.Children.Add(_name); t.Children.Add(_facts); bar.Children.Add(t); var all = new DockPanel(); DockPanel.SetDock(bar, Dock.Top); all.Children.Add(bar); all.Children.Add(_body); _card.Child = all; Children.Add(_card);
    }
    public void Close() { IsVisible = false; _body.Clear(); _now = null; }
    public async void Show(Entry e)
    {
        _now = e; IsVisible = true; _card.Background = Skin.Surface; _name.Text = e.Shown; var facts = string.Join(" · ", new[] { e.Type, e.Size >= 0 ? Words.Size(e.Size) : "", Words.Date(e.Modified) }.Where(x => x.Length > 0)); _facts.Text = facts; var more = await _body.Show(e, false); if (_now == e && more is not null) _facts.Text = e.IsFolder ? $"{e.Type} · {more} · {Words.Date(e.Modified)}" : facts + " · " + more;
    }
}

/// <summary>
/// Shows what's in a file. With <c>live</c>, films and sound play and documents can be read whole: macOS' own Quick Look view
/// does that inside the window (not in the off-screen checks, where a picture stands for it).
/// </summary>
public sealed class Looker(AppWindow w, bool live) : Grid
{
    readonly AppWindow _w = w; int _turn;
    public void Clear() { _turn++; Children.Clear(); }
    /// <summary>For the checks: the live view would be used for this one.</summary>
    internal bool WouldPlay { get; private set; }
    /// <summary>Shows a file; gives something to say about it (null: nothing, or it was too late).</summary>
    public async Task<string?> Show(Entry e, bool inArchive)
    {
        int turn = ++_turn; Children.Clear(); WouldPlay = false; void Put(Control c) { if (turn != _turn) return; Children.Clear(); Children.Add(c); }
        if (await Pictures.Icon(e, 256) is { } icon && turn == _turn) Put(new Image { Source = icon, MaxWidth = 160, MaxHeight = 160 }); if (turn != _turn || inArchive) return null; if (e.To.InCloud) return "only in iCloud (open it to download it)";
        try
        {
            if (e.IsFolder) { var c = await Task.Run(() => Disk.In(e.Path).Count(p => !Disk.Name(p).StartsWith('.'))); return Words.Count(c); }
            if (e.To.Kind != Kind.File && !e.IsPackage) return null; int px = (int)Math.Clamp(Math.Max(_w.Bounds.Width, _w.Bounds.Height) * _w.RenderScaling, 800, 4000); int n = e.Ext == ".pdf" ? await Task.Run(() => Native.PdfPages(e.Path)) : 0; var pages = n == 0 ? null : n == 1 ? "1 page" : $"{n:N0} pages";
            if (live && LiveLook.Fits(e.Ext)) { WouldPlay = true; if (LiveLook.Possible) { Put(new LiveLook(e.Path)); return pages; } }
            if (n > 0) { Put(Pages(e.Path, n)); return pages; }
            if (Archives.Is(e.Path)) { var z = await Archives.List(e.Path); Put(Lines(string.Join('\n', z.Entries.Where(x => !x.IsFolder && !x.Path.StartsWith("__MACOSX")).Take(2000).Select(x => x.Path)))); return $"{z.Files:N0} files, {Words.Size(z.TotalSize)} unpacked" + (z.Encrypted ? ", with a password" : ""); }
            if (Kinds.Text(e.Ext) || e.Ext == "" && e.To.Size < 1_000_000) { var s = await Task.Run(() => Start(e.Path)); if (s is not null) { Put(Lines(s)); return null; } }
            var pic = await Task.Run(() => Kinds.Picture(e.Ext) ? Ui.Decode(e.Path, px) ?? Native.Look(e.Path, px) : Native.Look(e.Path, px)); if (pic is null) return null; Put(new Image { Source = pic, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new(12) }); return Kinds.Picture(e.Ext) && await Task.Run(() => Mac.PictureFacts(e.Path)) is { } f && f.TryGetValue("PixelWidth", out var pw) && f.TryGetValue("PixelHeight", out var ph) ? $"{pw} × {ph}" : null;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return "can't be read"; }
    }
    static Control Lines(string text) => new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = Skin.MonoFont, FontSize = 12.5, Padding = new(20, 8), Classes = { "plain" }, Foreground = Skin.Text };
    /// <summary>The beginning of a text; null when it isn't text.</summary>
    static string? Start(string path)
    {
        using var f = File.OpenRead(path); var b = new byte[(int)Math.Min(f.Length, 300_000)]; int n = f.ReadAtLeast(b, b.Length, false); var s = b.AsSpan(0, n); if (n > 1 && (s[0] == 0xFF && s[1] == 0xFE || s[0] == 0xFE && s[1] == 0xFF)) return (s[0] == 0xFF ? System.Text.Encoding.Unicode : System.Text.Encoding.BigEndianUnicode).GetString(s[2..]); if (s.Contains((byte)0)) return null;
        string t; try { t = new System.Text.UTF8Encoding(false, true).GetString(s); } catch (System.Text.DecoderFallbackException) { t = System.Text.Encoding.Latin1.GetString(s); if (n == 300_000) t = System.Text.Encoding.UTF8.GetString(s); } return f.Length > n ? t + "\n\n… (only the beginning is shown)" : t;
    }
    /// <summary>All pages below each other. Only those near the screen are drawn and kept.</summary>
    Control Pages(string path, int n)
    {
        var s = new StackPanel { Spacing = 12, Margin = new(20, 4, 20, 20) }; var sv = new ScrollViewer { Content = s }; int turn = _turn; bool busy = false; var all = new Image[n]; double guess = 1100; for (int i = 0; i < n; i++) s.Children.Add(all[i] = new Image { MaxWidth = 900, MinHeight = guess, Stretch = Stretch.Uniform });
        async void More()
        {
            if (busy || turn != _turn) return; busy = true;
            try { while (turn == _turn) { double top = sv.Offset.Y - 1200, end = sv.Offset.Y + sv.Viewport.Height + 1200; int next = -1; for (int i = 0; i < n; i++) { var b = all[i].Bounds; bool near = b.Bottom > top && b.Top < end || b.Height == 0 && i < 2; if (near && all[i].Source is null) { if (next < 0) next = i; } else if (!near && all[i].Source is not null) { all[i].MinHeight = b.Height; all[i].Source = null; } } if (next < 0) return; var pic = await Task.Run(() => Native.PdfPage(path, next + 1, 1400)); if (turn != _turn) return; if (pic is null) { all[next].Source = Blank; continue; } all[next].MinHeight = 0; all[next].Source = pic; await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); } } finally { busy = false; }
        }
        sv.ScrollChanged += (_, _) => More(); sv.SizeChanged += (_, _) => More(); More(); return sv;
    }
    static readonly Bitmap Blank = new RenderTargetBitmap(new PixelSize(8, 10));
}
