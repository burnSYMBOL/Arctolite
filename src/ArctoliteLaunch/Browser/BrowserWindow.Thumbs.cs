using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Microsoft.Web.WebView2.Core;

namespace Arctolite.UI.Browser;

/// <summary>
/// 3.20: live tab pictures (the tab grid's cards and the strip's hover card). Before, a tab's picture was taken only when
/// the grid opened and kept whatever page it showed, so cards showed old websites. Now each tab's picture belongs to
/// that tab and that page (<see cref="TabThumbPolicy"/>): dropped as soon as the tab goes elsewhere (the favicon shows
/// until the new page is taken), retaken a moment after a page loads or changes in place, as you switch away, and fresh
/// when the grid or the hover card opens. Throttled (at most one a second per tab), never of a hidden, frozen or
/// unloaded tab (it keeps its last one), decoded small off the UI thread, and gone when the tab closes.
/// </summary>
public sealed partial class BrowserWindow
{
    sealed partial class Tab
    {
        /// <summary>The page <see cref="Shot"/> shows (null: no picture).</summary>
        public string? ShotUrl;
        public DateTime ShotAt = DateTime.MinValue;
        public DispatcherTimer? ThumbTimer;
        public ThumbReason ThumbPending;
        public bool ThumbBusy;
    }

    /// <summary>Takes this tab's picture after the reason's settle time (one pending capture per tab).</summary>
    void ThumbSoon(Tab t, ThumbReason reason, TimeSpan? wait = null)
    {
        if (t.Closed) return;
        if (t.ThumbTimer is null)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background);
            timer.Tick += (_, _) => { timer.Stop(); _ = RefreshThumb(t, t.ThumbPending); };
            t.ThumbTimer = timer;
        }
        if (t.ThumbTimer.IsEnabled) return; // one is coming already (keeps busy pages from pushing it back forever)
        t.ThumbPending = reason;
        var d = wait ?? TabThumbPolicy.Delay(reason);
        t.ThumbTimer.Interval = d > TimeSpan.Zero ? d : TimeSpan.FromMilliseconds(1);
        t.ThumbTimer.Start();
    }

    /// <summary>Whether the tab's page is on screen now (only then is a capture of it right).</summary>
    bool ThumbVisible(Tab t) => !_frozenNow && t.View.Visibility == Visibility.Visible && t.View.IsVisible && t.Url.Length > 0;

    async Task RefreshThumb(Tab t, ThumbReason reason)
    {
        if (t.Closed || t.ThumbBusy) return;
        try
        {
            var (decision, wait) = TabThumbPolicy.When(reason, DateTime.UtcNow, t.ShotAt, ThumbVisible(t), t.Suspended, t.Sleeping, WindowState == WindowState.Minimized);
            if (decision == TabThumbPolicy.Decision.Skip) return;
            if (decision == TabThumbPolicy.Decision.Later) { ThumbSoon(t, reason, wait); return; }
            if (t.Core is not { } core) return;
            var url = t.Url;
            t.ThumbBusy = true;
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                // Asked for before anything else happens (switching tabs hides this view right after).
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, ms);
                bytes = ms.ToArray();
            }
            var (bmp, blank) = await Task.Run(() => DecodeThumb(bytes));
            if (t.Closed || bmp is null) return;
            if (!TabThumbPolicy.Matches(url, t.Url)) return; // it went elsewhere meanwhile
            if (!TabThumbPolicy.Keep(reason, blank)) return;
            t.Shot = bmp;
            t.ShotUrl = url;
            t.ShotAt = DateTime.UtcNow;
            if (_previewTab == t) PaintPreview();
        }
        catch (Exception ex) { Log.Info("Tab picture: " + ex.Message); }
        finally { t.ThumbBusy = false; }
    }

    /// <summary>The top of the page in the cards' shape, scaled to <see cref="TabThumbPolicy.Width"/>, frozen; and whether it's blank.</summary>
    static (BitmapSource? Bmp, bool Blank) DecodeThumb(byte[] data)
    {
        try
        {
            if (data.Length == 0) return (null, false);
            var frame = BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var (x, y, w, h) = TabThumbPolicy.Crop(frame.PixelWidth, frame.PixelHeight);
            if (w <= 0 || h <= 0) return (null, false);
            BitmapSource src = new CroppedBitmap(frame, new Int32Rect(x, y, w, h));
            double scale = Math.Min(1.0, TabThumbPolicy.Width / (double)w);
            if (scale < 1) src = new TransformedBitmap(src, new ScaleTransform(scale, scale));
            // A copy of just the small picture (the full capture is let go).
            var small = new WriteableBitmap(new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0));
            int pw = small.PixelWidth, ph = small.PixelHeight, stride = pw * 4;
            var px = new byte[stride * ph];
            small.CopyPixels(px, stride, 0);
            small.Freeze();
            return (small, TabThumbPolicy.LooksBlank(px, stride, pw, ph));
        }
        catch { return (null, false); }
    }

    void DropThumb(Tab t)
    {
        if (t.Shot is null && t.ShotUrl is null) return;
        t.Shot = null;
        t.ShotUrl = null;
        if (_previewTab == t) PaintPreview();
    }

    /// <summary>Switching away from a tab: its last look (asked for before its view is hidden).</summary>
    void OnTabDeactivating(Tab before)
    {
        HidePreview();
        if (!before.Closed && before.Core is not null) _ = RefreshThumb(before, ThumbReason.Deactivated);
    }

    /// <summary>No picture (yet): the site's icon on the card, or a globe.</summary>
    FrameworkElement ThumbPlaceholder(Tab t, double size)
    {
        if (t.Favicon is { } icon)
            return new Image { Source = icon, Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.9 };
        return new TextBlock { Text = Glyph.Globe, FontFamily = Theme.IconFont, FontSize = size, Foreground = _sub, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    // ───────── the hover card: title, site and live picture ─────────

    Popup? _preview;
    Border? _previewCard;
    Border? _previewShot;
    TextBlock? _previewTitle, _previewHost;
    Tab? _previewTab;
    readonly SolidColorBrush _previewFill = new(Color.FromRgb(0x2C, 0x2C, 0x2E));
    readonly SolidColorBrush _previewStroke = new(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

    void ShowPreview(Tab t, FrameworkElement anchor)
    {
        if (!IsActive || Sheets.IsOpen || _menu.IsOpen || !_tabs.Contains(t)) return;
        if (_preview is null)
        {
            _previewTitle = Ui.Text("", 13, _fg, FontWeights.SemiBold);
            _previewTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _previewHost = Ui.Text("", 12, _sub);
            _previewHost.TextTrimming = TextTrimming.CharacterEllipsis;
            _previewHost.Margin = new Thickness(0, 2, 0, 8);
            _previewShot = new Border { Height = 150, CornerRadius = new CornerRadius(8), ClipToBounds = true };
            var sp = new StackPanel();
            sp.Children.Add(_previewTitle);
            sp.Children.Add(_previewHost);
            sp.Children.Add(_previewShot);
            _previewCard = new Border { Width = 260, Padding = new Thickness(12, 10, 12, 12), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Child = sp, Margin = new Thickness(0, 6, 0, 0) };
            _preview = new Popup { AllowsTransparency = true, Placement = PlacementMode.Bottom, StaysOpen = true, Child = _previewCard, IsHitTestVisible = false, Focusable = false };
        }
        _previewTab = t;
        _preview.PlacementTarget = anchor;
        PaintPreview();
        _preview.IsOpen = true;
        // The tab showing: a fresh picture (others keep the one taken as you left them).
        if (t == _cur) _ = RefreshThumb(t, ThumbReason.Preview);
    }

    void HidePreview()
    {
        _previewTab = null;
        if (_preview is not null) _preview.IsOpen = false;
    }

    void PaintPreview()
    {
        if (_previewCard is null || _previewTitle is null || _previewHost is null || _previewShot is null) return;
        bool dark = LookDark;
        _previewFill.Color = ShownLook == BrowserLook.Oled ? Color.FromRgb(0x1C, 0x1C, 0x1E) : _pillFill.Color;
        var f = _fg.Color;
        _previewStroke.Color = Color.FromArgb(dark ? (byte)0x30 : (byte)0x26, f.R, f.G, f.B);
        _previewCard.Background = _previewFill;
        _previewCard.BorderBrush = _previewStroke;
        _previewTitle.Foreground = _fg;
        _previewHost.Foreground = _sub;
        if (_previewTab is not { } t) return;
        _previewTitle.Text = t.Title.Length > 0 ? t.Title : HostOf(t.Url) is { Length: > 0 } h ? h : "New tab";
        var notes = new List<string>();
        if (t.Private) notes.Add("Private");
        var host = HostOf(t.Url);
        if (host.Length > 0) notes.Add(host);
        if (t.Sleeping || t.Suspended) notes.Add("asleep");
        _previewHost.Text = string.Join("  ·  ", notes);
        _previewShot.Background = _overview.Background;
        _previewShot.Child = t.Shot is { } shot
            ? new Image { Source = shot, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top }
            : ThumbPlaceholder(t, 32);
        _previewShot.Visibility = t.Url.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
