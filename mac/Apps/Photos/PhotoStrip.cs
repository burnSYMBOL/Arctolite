using System.Globalization;
using Arctolite.Services;

namespace Arctolite.UI.Photos;

/// <summary>
/// Small pictures of the photos around the open one, in a row under it. A click goes there; scrolling over it looks further
/// along without changing the photo. Only what's in sight exists, however many photos there are.
/// </summary>
public sealed class PhotoStrip : Control
{
    const double Side = 46, Gap = 3, Big = 56, Room = 9;
    static readonly IBrush Empty = new SolidColorBrush(Color.FromArgb(0x38, 0xA0, 0xA0, 0xA0)).ToImmutable(), Glow = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)).ToImmutable(); static readonly IPen Ring = new Pen(Brushes.White, 2.5).ToImmutable();
    readonly Dictionary<string, Thumbs.Small?> _held = new(StringComparer.Ordinal); readonly HashSet<string> _asked = new(StringComparer.Ordinal); IReadOnlyList<PhotoItem> _items = []; int _index, _hover = -1; double _along;
    /// <summary>A small picture was clicked: its number in the list.</summary>
    public event Action<int>? Picked;
    internal int Live => _held.Count; internal double Along => _along;

    public PhotoStrip()
    {
        Height = Big + 4; ClipToBounds = true; Cursor = Cursors.Hand; RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.MediumQuality); AutomationProperties.SetName(this, "Photos before and after this one");
        PointerPressed += (_, e) => { e.Handled = true; if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && At(e.GetPosition(this).X) is var i and >= 0 && i != _index) Picked?.Invoke(i); };
        PointerMoved += (_, e) => { int i = At(e.GetPosition(this).X); if (i == _hover) return; _hover = i; ToolTip.SetTip(this, i >= 0 ? _items[i].Date.ToString("D", CultureInfo.CurrentCulture) : null); InvalidateVisual(); }; PointerExited += (_, _) => { _hover = -1; InvalidateVisual(); };
        PointerWheelChanged += (_, e) => { e.Handled = true; double by = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y, step = Side + Gap; _along = Math.Clamp(_along + by * 60, -(_items.Count - 1 - _index) * step, _index * step); Look(); };
        SizeChanged += (_, _) => Look(); DetachedFromVisualTree += (_, _) => Clear();
    }
    /// <summary>The photos and which one is open.</summary>
    public void Show(IReadOnlyList<PhotoItem> items, int index) { if (ReferenceEquals(items, _items) && index == _index && _held.Count > 0) return; _items = items; _index = index; _along = 0; _hover = -1; Look(); }
    public void Clear() { foreach (var s in _held.Values) Thumbs.Release(s); _held.Clear(); _asked.Clear(); _items = []; InvalidateVisual(); }
    /// <summary>A small picture changed (turned, edited).</summary>
    public void Forget(string path) { if (_held.Remove(path, out var s)) Thumbs.Release(s); _asked.Remove(path); Look(); }

    /// <summary>Where a small picture's middle is; the open one has more room around it.</summary>
    double Middle(int i) => Bounds.Width / 2 + _along + (i - _index) * (Side + Gap) + Math.Sign(i - _index) * ((Big - Side) / 2 + Room);
    internal Rect Box(int i) { double s = i == _index ? Big : Side; return new(Middle(i) - s / 2, (Bounds.Height - s) / 2, s, s); }
    int At(double x) { double step = Side + Gap; int near = _index + (int)Math.Round((x - Bounds.Width / 2 - _along) / step); for (int i = Math.Max(0, near - 1); i <= Math.Min(_items.Count - 1, near + 1); i++) if (Math.Abs(x - Middle(i)) <= (i == _index ? Big : Side) / 2 + Gap / 2) return i; return -1; }
    (int First, int Last) Seen() { double step = Side + Gap, half = Bounds.Width / 2; return (Math.Max(0, _index - (int)((half + _along) / step) - 1), Math.Min(_items.Count - 1, _index + (int)((half - _along) / step) + 1)); }

    void Look()
    {
        InvalidateVisual(); if (Bounds.Width < 1 || _items.Count == 0 || !IsEffectivelyVisible) return; var (a, b) = Seen(); var now = new HashSet<string>(StringComparer.Ordinal); for (int i = a; i <= b; i++) now.Add(_items[i].Path);
        foreach (var p in _held.Keys.Where(p => !now.Contains(p)).ToList()) { Thumbs.Release(_held[p]); _held.Remove(p); } _asked.RemoveWhere(p => !now.Contains(p));
        foreach (int i in Enumerable.Range(a, Math.Max(0, b - a + 1)).OrderByDescending(i => Math.Abs(i - _index))) // (the last one asked for is made first)
        {
            var item = _items[i]; var p = item.Path; if (_held.ContainsKey(p) || !_asked.Add(p)) continue; if (Thumbs.Take(item) is { } had) { _held[p] = had; continue; }
            Thumbs.Get(item, 200, () => _asked.Contains(p), s => { if (!_asked.Contains(p) || _held.ContainsKey(p)) { Thumbs.Release(s); return; } _held[p] = s; InvalidateVisual(); });
        }
    }
    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); if (_items.Count == 0) return; var (a, b) = Seen();
        for (int i = a; i <= b; i++)
        {
            var r = Box(i); using (dc.PushClip(new RoundedRect(r, 5))) { dc.FillRectangle(Empty, r); if (_held.GetValueOrDefault(_items[i].Path)?.Picture is { } pic) { double w = pic.Size.Width, h = pic.Size.Height, s = Math.Min(w, h); dc.DrawImage(pic, new Rect((w - s) / 2, (h - s) / 2, s, s), r); } if (i == _hover && i != _index) dc.FillRectangle(Glow, r); } if (i == _index) dc.DrawRectangle(null, Ring, r.Deflate(1.2), 5, 5);
        }
    }
}
