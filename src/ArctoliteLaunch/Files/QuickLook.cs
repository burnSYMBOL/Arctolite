using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Arctolite.Core.Files;
using Arctolite.Platform;
using Arctolite.Services;
using Arctolite.UI.Apps.Notes;
using ICSharpCode.AvalonEdit;

namespace Arctolite.UI;

/// <summary>
/// Quick Look for Arctolite Files: Space (or the Preview button) shows the selected file over the folder without
/// opening an app. Pictures, PDFs (Windows' PDF engine, page by page), video and music (Windows' media player),
/// text and code (with Notes' syntax colours), archives (their contents), and Office and other documents through the
/// preview handlers Windows already has (the same ones File Explorer's preview pane uses). Anything else gets a big
/// thumbnail and its details. Left/Right (or the ‹ › buttons) move between files; Space or Esc closes.
/// Everything slow is read in the background; a newer file replaces an older one still loading.
/// </summary>
public sealed class QuickLook : Grid
{
    /// <summary>Shell thumbnails need a single-threaded (STA) thread.</summary>
    static readonly StaWorker Sta = new("Arctolite Files Quick Look");
    readonly Func<int, FileItem?> _step;
    readonly Action<FileItem> _open;
    readonly Func<Brush> _cardBrush;
    readonly Border _card;
    readonly Grid _content = new() { ClipToBounds = true };
    readonly TextBlock _name = Ui.Text("", 17, Theme.Text, FontWeights.SemiBold);
    readonly TextBlock _detail = Ui.Text("", 13, Theme.SubText);
    readonly StackPanel _extra = new() { Orientation = Orientation.Horizontal };
    int _gen;
    FileItem? _item;
    MediaElement? _media;
    PreviewHandlerHost? _handler;
    Windows.Data.Pdf.PdfDocument? _pdf;

    public bool IsOpen => Visibility == Visibility.Visible;
    public FileItem? Item => _item;
    public event Action? Closed;

    /// <param name="step">Moves the selection one file back (−1) or on (+1) and returns the new item (null at the ends).</param>
    /// <param name="open">Opens the item for real.</param>
    public QuickLook(Func<int, FileItem?> step, Action<FileItem> open, Func<Brush> cardBrush)
    {
        _step = step;
        _open = open;
        _cardBrush = cardBrush;
        Visibility = Visibility.Collapsed;
        var dim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)) };
        dim.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(); };
        Children.Add(dim);

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 12) };
        GlassButton Btn(string glyph, string name, Action act)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 16) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48, Margin = new Thickness(6, 0, 0, 0) };
            AutomationProperties.SetName(b, name);
            b.ToolTip = name;
            b.Click += act;
            DockPanel.SetDock(b, Dock.Right);
            head.Children.Add(b);
            return b;
        }
        Btn(Glyph.Close, "Close (Space or Esc)", Close);
        Btn(Glyph.Open, "Open", () => { if (_item is { } i) { Close(); _open(i); } });
        Btn(Glyph.ChevronRight, "Next file (Right arrow)", () => Step(1));
        Btn(Glyph.ChevronLeft, "Previous file (Left arrow)", () => Step(-1));
        DockPanel.SetDock(_extra, Dock.Right);
        head.Children.Add(_extra);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _detail.TextTrimming = TextTrimming.CharacterEllipsis;
        titles.Children.Add(_name);
        titles.Children.Add(_detail);
        head.Children.Add(titles);
        layout.Children.Add(head);
        SetRow(_content, 1);
        layout.Children.Add(_content);
        _card = new Border
        {
            Child = layout, CornerRadius = new CornerRadius(24), Padding = new Thickness(18, 14, 18, 18), Margin = new Thickness(36, 28, 36, 28),
            // No shadow effect: an effect on an ancestor of a preview handler's window (an HwndHost) can stop it drawing.
            BorderBrush = Theme.GlassStroke, BorderThickness = new Thickness(1),
        };
        Children.Add(_card);
    }

    public void Show(FileItem item)
    {
        _card.Background = _cardBrush();
        Visibility = Visibility.Visible;
        Load(item);
        Focus();
    }

    public void Step(int dir)
    {
        if (_step(dir) is { } next) Load(next);
    }

    public void Close()
    {
        if (!IsOpen) return;
        Unload();
        _item = null;
        Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }

    /// <summary>Stops playback and lets go of a preview handler or PDF from the last file.</summary>
    void Unload()
    {
        _gen++;
        if (_media is not null) { try { _media.Stop(); _media.Close(); } catch { } _media = null; }
        if (_handler is not null) { _handler.Dispose(); _handler = null; }
        _pdf = null;
        _content.Children.Clear();
        _extra.Children.Clear();
    }

    /// <summary>A real file for an item inside an archive (extracted to a temporary folder), or null.</summary>
    public Func<FileItem, Task<string?>>? Materialize { get; set; }

    void Load(FileItem item)
    {
        Unload();
        _item = item;
        int gen = _gen;
        _name.Text = item.Name;
        _detail.Text = item.IsFolder ? $"Folder · {item.Modified:g}" : $"{FileOps.Size(item.Size)} · {item.Modified:g}";
        if (item.InArchive && !item.IsFolder) { _ = LoadFromArchive(item, gen); return; }
        Show(item, gen);
    }

    /// <summary>Something inside an archive is taken out first (up to 512 MB; bigger ones just get their details).</summary>
    async Task LoadFromArchive(FileItem item, int gen)
    {
        if (Materialize is null || item.Size > 512L * 1024 * 1024) { ShowInfo(item, gen, "Extract it to see it."); return; }
        Busy();
        var real = await Materialize(item);
        if (gen != _gen) return;
        if (real is null) { ShowInfo(item, gen, "Couldn't take this out of the archive."); return; }
        Show(new FileItem { Path = real, Name = item.Name, Size = item.Size, Modified = item.Modified }, gen);
    }

    void Show(FileItem item, int gen)
    {
        var path = item.Path;
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (item.IsFolder) ShowInfo(item, gen);
            else if (ArchiveFiles.IsArchive(path)) _ = ShowArchive(path, gen);
            else if (PhotoLibrary.IsImage(path)) _ = ShowImage(path, gen);
            else if (ext == ".pdf") _ = ShowPdf(path, 0, gen);
            else if (PlayerEngine.IsMedia(path)) ShowMedia(path);
            else if (PreviewHandlerHost.ClsidFor(ext) is { } clsid && !IsTextExt(ext)) ShowHandler(path, clsid, item, gen);
            else _ = ShowTextOrInfo(item, gen);
        }
        catch (Exception ex) { Log.Info("Quick Look: " + ex.Message); ShowInfo(item, gen); }
    }

    // ───────── pictures ─────────

    async Task ShowImage(string path, int gen)
    {
        Busy();
        int max = (int)Math.Clamp(Math.Max(ActualWidth, ActualHeight) * 1.5, 800, 3200);
        var bmp = await Task.Run(() => DecodeImage(path, max));
        if (gen != _gen) return;
        if (bmp is null) { ShowInfo(_item!, gen); return; }
        _content.Children.Clear();
        _content.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
        _detail.Text += $" · {bmp.PixelWidth} × {bmp.PixelHeight}";
    }

    static BitmapSource? DecodeImage(string path, int maxPx)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var f = dec.Frames[0];
            int w = f.PixelWidth, h = f.PixelHeight;
            fs.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = fs;
            if (Math.Max(w, h) > maxPx) { if (w >= h) bi.DecodePixelWidth = maxPx; else bi.DecodePixelHeight = maxPx; }
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { }
        // HEIC, AVIF, RAW… without Windows' codecs.
        return PhotoDecoders.Decode(path, maxPx);
    }

    // ───────── PDF ─────────

    async Task ShowPdf(string path, int page, int gen)
    {
        Busy();
        try
        {
            if (_pdf is null)
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
                if (gen != _gen) return;
                _pdf = doc;
            }
            int count = (int)_pdf.PageCount;
            if (count == 0) { ShowInfo(_item!, gen); return; }
            page = Math.Clamp(page, 0, count - 1);
            byte[] bytes;
            using (var p = _pdf.GetPage((uint)page))
            {
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                uint width = (uint)Math.Clamp(Math.Max(600, _content.ActualWidth * 1.5), 600, 2400);
                await p.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = width, BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255) });
                bytes = new byte[stream.Size];
                using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
            }
            var bmp = await Task.Run(() =>
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = new MemoryStream(bytes);
                bi.EndInit();
                bi.Freeze();
                return bi;
            });
            if (gen != _gen) return;
            _content.Children.Clear();
            _content.Children.Add(new ScrollViewer
            {
                Content = new Image { Source = bmp, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center },
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly,
            });
            _extra.Children.Clear();
            if (count > 1)
            {
                var prev = new GlassButton(Glyph.Back, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, IsEnabled = page > 0, Opacity = page > 0 ? 1 : 0.4 };
                AutomationProperties.SetName(prev, "Previous page");
                prev.Click += () => _ = ShowPdf(path, page - 1, _gen);
                var label = Ui.Text($"Page {page + 1} of {count}", 14, Theme.SubText);
                label.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new Thickness(10, 0, 10, 0);
                var next = new GlassButton(Glyph.Forward, null, circle: true, glyphSize: 14) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, IsEnabled = page < count - 1, Opacity = page < count - 1 ? 1 : 0.4 };
                AutomationProperties.SetName(next, "Next page");
                next.Click += () => _ = ShowPdf(path, page + 1, _gen);
                _extra.Children.Add(prev);
                _extra.Children.Add(label);
                _extra.Children.Add(next);
            }
        }
        catch (Exception ex)
        {
            Log.Info("Quick Look PDF: " + ex.Message);
            if (gen == _gen) ShowInfo(_item!, gen, "This PDF can't be shown here (it may need a password).");
        }
    }

    // ───────── video and music ─────────

    void ShowMedia(string path)
    {
        var media = _media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Volume = 0.8 };
        bool audio = PlayerEngine.IsAudio(path);
        var stage = new Grid();
        if (audio)
        {
            var icon = new Image { Width = 220, Height = 220, Stretch = Stretch.Uniform };
            stage.Children.Add(icon);
            int gen = _gen;
            _ = Sta.Run(() => { try { return Shell.GetImage(path, 256, iconOnly: false); } catch { return null; } })
                .ContinueWith(t => { if (gen == _gen && t.Status == TaskStatus.RanToCompletion) icon.Source = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        stage.Children.Add(media);
        _content.Children.Add(stage);
        bool playing = true;
        var play = new GlassButton("", null, circle: true, glyphSize: 15) { Width = 48, Height = 48, MinWidth = 48, MinHeight = 48 };
        AutomationProperties.SetName(play, "Play or pause");
        play.Click += () =>
        {
            if (playing) media.Pause(); else media.Play();
            playing = !playing;
            play.GlyphText = playing ? "" : "";
        };
        _extra.Children.Add(play);
        media.MediaFailed += (_, e) =>
        {
            if (_media != media) return;
            Log.Info("Quick Look media: " + e.ErrorException?.Message);
            _media = null;
            ShowInfo(_item!, _gen, "Windows can't play this here — tap Open to play it in Arctolite Player.");
        };
        media.MediaOpened += (_, _) => { if (media.NaturalDuration.HasTimeSpan) _detail.Text += " · " + media.NaturalDuration.TimeSpan.ToString(media.NaturalDuration.TimeSpan.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"); };
        media.Source = new Uri(path);
        media.Play();
    }

    // ───────── text and code ─────────

    static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".log", ".csv", ".tsv", ".nfo", ".srt", ".vtt", ".gitattributes", ".lst", ".text", ".rst", ".adoc" };
    static bool IsTextExt(string ext) => TextExts.Contains(ext) || NotesSyntax.Detect("x" + ext).XshdName.Length > 0;

    async Task ShowTextOrInfo(FileItem item, int gen)
    {
        const int Max = 512 * 1024;
        var path = item.Path;
        var text = await Task.Run(() =>
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var buf = new byte[(int)Math.Min(fs.Length, Max)];
                int n = fs.ReadAtLeast(buf, buf.Length, throwOnEndOfStream: false);
                var span = buf.AsSpan(0, n);
                bool utf16 = n >= 2 && (span[0] == 0xFF && span[1] == 0xFE || span[0] == 0xFE && span[1] == 0xFF);
                // Binary files (a NUL in the first 8 KB, outside UTF-16) aren't text.
                if (!utf16 && span[..Math.Min(n, 8192)].IndexOf((byte)0) >= 0) return null;
                using var reader = new StreamReader(new MemoryStream(buf, 0, n), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var s = reader.ReadToEnd();
                return fs.Length > Max ? s + "\n\n… (the rest isn't shown here — open the file to see all of it)" : s;
            }
            catch { return null; }
        });
        if (gen != _gen) return;
        if (text is null) { ShowInfo(item, gen); return; }
        var theme = Theme.IsDark ? EditorTheme.Dark : EditorTheme.Light;
        var firstLine = text.Length > 200 ? text[..200].Split('\n')[0] : text.Split('\n')[0];
        var editor = new TextEditor
        {
            IsReadOnly = true, ShowLineNumbers = true, WordWrap = false, Text = text,
            FontFamily = new FontFamily("Cascadia Mono, Cascadia Code, Consolas"), FontSize = Theme.Fs(14),
            Background = new SolidColorBrush(theme.Background), Foreground = new SolidColorBrush(theme.Foreground),
            LineNumbersForeground = new SolidColorBrush(theme.LineNumbers), Padding = new Thickness(8),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        try { editor.SyntaxHighlighting = NotesSyntax.Definition(NotesSyntax.Detect(path, firstLine), theme); } catch { }
        _content.Children.Clear();
        _content.Children.Add(new Border { Child = editor, CornerRadius = new CornerRadius(12), ClipToBounds = true, Background = new SolidColorBrush(theme.Background) });
        int lines = 1;
        foreach (var ch in text) if (ch == '\n') lines++;
        _detail.Text += $" · {lines:N0} lines";
    }

    // ───────── archives ─────────

    async Task ShowArchive(string path, int gen)
    {
        Busy();
        ArchiveListing? listing = null;
        string? error = null;
        try { listing = await Task.Run(() => ArchiveFiles.List(path)); }
        catch (Exception ex) { error = ex.Message; }
        if (gen != _gen) return;
        if (listing is null) { ShowInfo(_item!, gen, "Can't read this archive: " + error); return; }
        _detail.Text += $" · {listing.Files:N0} files · {FileOps.Size(listing.TotalSize)} unpacked";
        var rows = new StackPanel();
        foreach (var e in listing.Entries.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Take(2000))
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var size = Ui.Text(e.IsFolder ? "" : FileOps.Size(e.Size), 13, Theme.SubText);
            size.MinWidth = 80;
            size.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(size, Dock.Right);
            row.Children.Add(size);
            var icon = Ui.Icon(e.IsFolder ? Glyph.Folder : Glyph.Page, 14, Theme.SubText);
            icon.Margin = new Thickness(Math.Min(10, e.Path.Count(c => c == '/')) * 16, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var name = Ui.Text(e.Name, 14, Theme.Text);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(name);
            rows.Children.Add(row);
        }
        if (listing.Entries.Count > 2000) rows.Children.Add(Ui.Text($"…and {listing.Entries.Count - 2000:N0} more", 13, Theme.SubText));
        _content.Children.Clear();
        _content.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly, Padding = new Thickness(6) });
    }

    // ───────── Office and other documents: Windows' preview handlers ─────────

    void ShowHandler(string path, Guid clsid, FileItem item, int gen)
    {
        var host = _handler = new PreviewHandlerHost(path, clsid);
        host.Failed += () => { if (_handler == host && gen == _gen) { _handler = null; host.Dispose(); _ = ShowTextOrInfo(item, gen); } };
        _content.Children.Add(host);
    }

    // ───────── anything else ─────────

    void Busy()
    {
        _content.Children.Clear();
        var t = Ui.Text("Loading…", 15, Theme.SubText);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        _content.Children.Add(t);
    }

    void ShowInfo(FileItem item, int gen, string? note = null)
    {
        _content.Children.Clear();
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var img = new Image { Width = 256, Height = 256, Stretch = Stretch.Uniform };
        stack.Children.Add(img);
        var name = Ui.Text(item.Name, 20, Theme.Text, FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 14, 0, 4);
        stack.Children.Add(name);
        var lines = new List<string>();
        if (!item.IsFolder) lines.Add(FileOps.Size(item.Size) + " · " + (System.IO.Path.GetExtension(item.Path).TrimStart('.').ToUpperInvariant() is { Length: > 0 } x ? x + " file" : "File"));
        lines.Add("Modified " + item.Modified.ToString("f"));
        var info = Ui.Text(string.Join("\n", lines), 14, Theme.SubText, wrap: true);
        info.TextAlignment = TextAlignment.Center;
        stack.Children.Add(info);
        if (note is not null)
        {
            var n = Ui.Text(note, 14, Theme.SubText, wrap: true);
            n.TextAlignment = TextAlignment.Center;
            n.Margin = new Thickness(0, 10, 0, 0);
            n.MaxWidth = 460;
            stack.Children.Add(n);
        }
        _content.Children.Add(stack);
        var path = item.Path;
        bool folder = item.IsFolder;
        _ = Sta.Run(() =>
        {
            BitmapSource? b = null;
            try { b = Shell.GetImage(path, 256, iconOnly: false); } catch { }
            int count = -1;
            if (folder) try { count = Directory.EnumerateFileSystemEntries(path).Take(100_000).Count(); } catch { }
            return (b, count);
        }).ContinueWith(t =>
        {
            if (gen != _gen || t.Status != TaskStatus.RanToCompletion) return;
            img.Source = t.Result.b;
            if (t.Result.count >= 0) info.Text = $"{t.Result.count:N0} item{(t.Result.count == 1 ? "" : "s")}\n" + info.Text;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}

/// <summary>
/// Hosts a Windows preview handler (IPreviewHandler, the File Explorer preview pane's plug-ins: Word, Excel,
/// PowerPoint, Outlook, Visio, fonts…) in a child window. The handler is created out of process first (Windows'
/// prevhost.exe surrogate, as File Explorer does), so a crashing handler can't take Arctolite with it.
/// </summary>
public sealed class PreviewHandlerHost : HwndHost
{
    const string IID_IPreviewHandlerExt = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    readonly string _path;
    readonly Guid _clsid;
    IntPtr _hwnd;
    IPreviewHandler? _handler;
    bool _started;
    public event Action? Failed;

    public PreviewHandlerHost(string path, Guid clsid)
    {
        _path = path;
        _clsid = clsid;
        Loaded += (_, _) => Dispatcher.BeginInvoke(Start, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>The preview handler registered for an extension (".docx"), or null.</summary>
    public static Guid? ClsidFor(string ext)
    {
        if (ext.Length < 2) return null;
        try
        {
            uint size = 64;
            var sb = new System.Text.StringBuilder((int)size);
            const int ASSOCF_INIT_DEFAULTTOSTAR = 0x4, ASSOCSTR_SHELLEXTENSION = 16;
            if (AssocQueryString(ASSOCF_INIT_DEFAULTTOSTAR, ASSOCSTR_SHELLEXTENSION, ext, IID_IPreviewHandlerExt, sb, ref size) != 0) return null;
            return Guid.TryParse(sb.ToString(), out var g) ? g : null;
        }
        catch { return null; }
    }

    void Start()
    {
        if (_started || _hwnd == IntPtr.Zero) return;
        _started = true;
        try
        {
            var iid = typeof(IPreviewHandler).GUID;
            var clsid = _clsid;
            const uint CLSCTX_INPROC_SERVER = 1, CLSCTX_LOCAL_SERVER = 4;
            if (CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_LOCAL_SERVER, ref iid, out var obj) != 0
                && CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref iid, out obj) != 0) throw new COMException("No preview handler");
            _handler = (IPreviewHandler)obj;
            const uint STGM_READ = 0;
            if (obj is IInitializeWithStream ws && SHCreateStreamOnFileEx(_path, STGM_READ | 0x40 /* share deny none */, 0, false, IntPtr.Zero, out var stream) == 0)
                ws.Initialize(stream, STGM_READ);
            else if (obj is IInitializeWithItem wi && Shell.CreateItem(_path) is { } item)
                wi.Initialize(item, STGM_READ);
            else if (obj is IInitializeWithFile wf)
                wf.Initialize(_path, STGM_READ);
            else throw new COMException("The preview handler can't open files");
            var r = PixelRect();
            _handler.SetWindow(_hwnd, ref r);
            _handler.DoPreview();
        }
        catch (Exception ex)
        {
            Log.Info("Preview handler: " + ex.Message);
            Failed?.Invoke();
        }
    }

    RECT PixelRect()
    {
        var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        return new RECT { right = (int)Math.Ceiling(ActualWidth * m.M11), bottom = (int)Math.Ceiling(ActualHeight * m.M22) };
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
        _hwnd = CreateWindowEx(0, "static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN, 0, 0, 100, 100, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, _hwnd);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_handler is null) return;
        try { var r = PixelRect(); _handler.SetRect(ref r); } catch { }
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        ReleaseHandler();
        DestroyWindow(hwnd.Handle);
        _hwnd = IntPtr.Zero;
    }

    void ReleaseHandler()
    {
        if (_handler is null) return;
        try { _handler.Unload(); } catch { }
        try { Marshal.FinalReleaseComObject(_handler); } catch { }
        _handler = null;
    }

    protected override void Dispose(bool disposing)
    {
        ReleaseHandler();
        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }

    [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPreviewHandler
    {
        void SetWindow(IntPtr hwnd, ref RECT rect);
        void SetRect(ref RECT rect);
        void DoPreview();
        void Unload();
        void SetFocus();
        void QueryFocus(out IntPtr phwnd);
        [PreserveSig] int TranslateAccelerator(IntPtr pmsg);
    }

    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInitializeWithStream { void Initialize(System.Runtime.InteropServices.ComTypes.IStream pstream, uint grfMode); }

    [ComImport, Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInitializeWithItem { void Initialize([MarshalAs(UnmanagedType.Interface)] object psi, uint grfMode); }

    [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IInitializeWithFile { void Initialize([MarshalAs(UnmanagedType.LPWStr)] string pszFilePath, uint grfMode); }

    [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint ctx, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, bool create, IntPtr template, out System.Runtime.InteropServices.ComTypes.IStream stream);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int AssocQueryString(int flags, int str, string assoc, string? extra, System.Text.StringBuilder outBuf, ref uint outSize);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
}
