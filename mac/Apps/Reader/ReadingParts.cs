using System.Diagnostics;

namespace Arctolite.UI.Apps.Reader;

/// <summary>A place to go in a book, and the contents entry or search hit it came from.</summary>
public sealed record BookLink(string Title, int Depth, BookPlace Place, string? Anchor = null);

/// <summary>A search hit: where it is and a few words around it.</summary>
public sealed record BookHit(string Snippet, string Where, BookPlace Place, string Query, int Nth);

/// <summary>What the reading screen needs from a book view (PDF, ePub/text or comic).</summary>
public interface IBookView
{
    Control Element { get; }
    Task OpenAsync(BookEntry book, ReaderSettings s);
    void Next();
    void Prev();
    /// <summary>Where you are now (saved as the resume position and for bookmarks).</summary>
    BookPlace Place { get; }
    /// <summary>0 – 1 through the whole book.</summary>
    double Progress { get; }
    /// <summary>"Page 3 of 12" or "Chapter 4 · 2 pages left".</summary>
    string Status { get; }
    void GoTo(BookPlace place);
    void GoToProgress(double f);
    IReadOnlyList<BookLink> Contents { get; }
    /// <summary>Null when this kind of book can't be searched.</summary>
    Task<List<BookHit>>? Search(string query, CancellationToken stop);
    void GoToHit(BookHit hit);
    void Apply(ReaderSettings s);
    /// <summary>The place moved (page turned, chapter changed).</summary>
    event Action? Moved;
    /// <summary>A tap in the middle of the page: show or hide the bars.</summary>
    event Action? CenterTapped;
    event Action<string>? Failed;
    void Close();
}

/// <summary>What a book view that can be highlighted offers (ePub/text pages and PDFs).</summary>
public interface IAnnotatable
{
    event Action<string?>? SelectionChanged;
    event Action<string>? HighlightTapped;
    bool HasSelection { get; }
    /// <summary>The selected words ("" when nothing is selected).</summary>
    string SelectedText { get; }
    BookAnnotation? HighlightSelection(string color);
    void ClearSelection();
    void RefreshMarks();
    void GoToAnnotation(BookAnnotation a);
}

/// <summary>A book view that can scroll by itself (ePub/text in the scroll layout, PDFs in the scrolling column).</summary>
public interface IAutoScroll
{
    event Action? AutoChanged;
    bool AutoScrolling { get; }
    bool AutoPaused { get; }
    double AutoSpeed { get; }
    void SetAuto(bool on, double speed, bool paused);
}

/// <summary>A movement on screen: calls back every frame until it's done. Nothing runs before or after it.</summary>
public sealed class Mover
{
    DispatcherTimer? _t; Action? _done;
    public bool Running => _t is not null; /// <summary>For the checks: this many times slower.</summary>
    internal static double Slow = 1;
    /// <summary><paramref name="frame"/> gets 0 – 1 (not eased). A movement still going is finished first.</summary>
    public void Run(double ms, Action<double> frame, Action? done = null)
    {
        ms *= Slow; Finish(); if (ms <= 0 || !Anim.Enabled) { frame(1); done?.Invoke(); return; }
        var watch = Stopwatch.StartNew(); _done = () => { frame(1); done?.Invoke(); }; frame(0); _t = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
        _t.Tick += (_, _) => { double t = watch.Elapsed.TotalMilliseconds / ms; if (t >= 1) Finish(); else frame(t); }; _t.Start();
    }
    /// <summary>Jumps to the end of the movement.</summary>
    public void Finish() { var d = _done; Stop(); d?.Invoke(); }
    /// <summary>Stops where it is.</summary>
    public void Stop() { _t?.Stop(); _t = null; _done = null; }
}

/// <summary>
/// Two fingers on the trackpad (or one on the screen) turning pages. macOS lets a scroll roll on after the fingers are
/// off; that roll must not turn more pages, so after a turn everything is swallowed until it's quiet or pushed again.
/// </summary>
public sealed class Swiper
{
    enum State { Quiet, Sideways, UpDown, Done }
    State _s; Vector _sum; double _speed, _peak, _low; long _last;
    readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromMilliseconds(140) };
    /// <summary>The page follows the fingers: points sideways since they began.</summary>
    public Action<double>? Follow { get; set; }
    /// <summary>It's over: 1 next, -1 previous, 0 back to where it was. (A push to the left, or up, goes on.)</summary>
    public required Action<int, bool> End { get; init; }
    /// <summary>How far sideways it goes before it counts as over by itself (a page that really follows the fingers wants most of its width).</summary>
    public double Reach { get; set; } = 120;
    /// <summary>Whether pushing up and down turns pages too.</summary>
    public bool Vertical { get; set; } = true;
    public Swiper() => _quiet.Tick += (_, _) => { _quiet.Stop(); if (_s is State.Sideways or State.UpDown) Finish(); };

    /// <param name="at">When macOS saw it (ms). A page turn can hold the app up for a moment, and what waited meanwhile then comes all at once: that's no faster push.</param>
    public void Wheel(Vector points, ulong at = 0)
    {
        long now = at > 0 ? (long)at : Environment.TickCount64; bool first = at > 0 && _last > 0 ? now - _last > 140 : !_quiet.IsEnabled; /* (by macOS' clock: a hiccup of the app in the middle of a push doesn't make two of it) */ _quiet.Stop(); _quiet.Start(); double dt = Math.Max(8, first ? 16 : now - _last); _last = now;
        if (first) { _s = State.Quiet; _sum = default; _speed = _peak = 0; }
        double v = Math.Max(Math.Abs(points.X), Math.Abs(points.Y)) / dt;
        if (_s == State.Done) { _speed = _speed * 0.7 + v * 0.3; v = _speed; if (v > _low * 2 + 0.8) { _s = State.Quiet; _sum = default; _speed = _peak = 0; } else { _low = Math.Min(_low, Math.Max(v, 0.05)); return; } }
        _sum += points; _speed = _speed * 0.6 + v * 0.4; _peak = Math.Max(_peak, _speed);
        if (_s == State.Quiet) { if (_sum.Length < 8) return; _s = Math.Abs(_sum.X) > Math.Abs(_sum.Y) ? State.Sideways : State.UpDown; }
        if (_s == State.Sideways) { Follow?.Invoke(_sum.X); if (Math.Abs(_sum.X) > Reach || _peak > 0.8 && _speed < _peak * 0.25) Finish(); }
        else if (Math.Abs(_sum.Y) > 45) Finish();
    }
    void Finish()
    {
        bool side = _s == State.Sideways; double by = side ? _sum.X : Vertical ? _sum.Y : 0; bool far = side ? Math.Abs(by) > 60 || Math.Abs(by) > 20 && _peak > 0.6 : Math.Abs(by) > 45;
        _s = State.Done; _low = Math.Max(_speed, 0.3); End(far ? by < 0 ? 1 : -1 : 0, side);
    }
    public void Stop() { _quiet.Stop(); _last = 0; _s = State.Quiet; _sum = default; }
}

/// <summary>How fast a drag was going when it ended: a flick turns the page, a slow drag only when it went far enough.</summary>
public sealed class Flick
{
    readonly List<(long At, Point P)> _last = new();
    public void Start(Point p) { _last.Clear(); Move(p); }
    public void Move(Point p) { long now = Environment.TickCount64; _last.Add((now, p)); _last.RemoveAll(l => now - l.At > 110 && _last.Count > 2); }
    /// <summary>Points a millisecond over the last moment; nothing when it had come to rest.</summary>
    public Vector Speed { get { if (_last.Count < 2) return default; var (a, b) = (_last[0], _last[^1]); return Environment.TickCount64 - b.At > 90 ? default : (Vector)(b.P - a.P) / Math.Max(8, b.At - a.At); } }
    /// <summary>1 the page to the right, -1 the one to the left, 0 stay: by how far it went, and by how fast it was going at the end (a push back takes it back).</summary>
    public int Turns(double by, double width) { double v = Speed.X; int dir = by < 0 ? 1 : -1; if (Math.Abs(v) > 0.45) return v * by > 0 && Math.Abs(by) > 12 ? dir : 0; return Math.Abs(by) > Math.Min(width * 0.3, 260) ? dir : 0; }
}
