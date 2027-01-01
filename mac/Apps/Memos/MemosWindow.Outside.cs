using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.Podcasts;

namespace Arctolite.UI.Apps.Memos;

// Beyond the window: recordings dragged to Finder or Mail, and Control Center with the media keys.
public sealed partial class MemosWindow
{
    // ───────── dragging a recording out ─────────

    PointerPressedEventArgs? _grab; Point _grabAt; Memo? _grabbed; bool _dragsOut;
    /// <summary>What hands files to macOS; the checks look at them instead.</summary>
    internal static Action<IReadOnlyList<string>>? DragStandIn { get; set; }

    /// <summary>Pulled up or down with the mouse, a recording goes along to Finder, Mail or a chat (sideways is the swipe). Several selected ones go together.</summary>
    Control CanDrag(Control c, Memo m, bool anyWay = false)
    {
        c.AddHandler(PointerPressedEvent, (_, e) => { _grab = e.Pointer.Type == PointerType.Mouse && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && (e.Source as Visual)?.FindAncestorOfType<GlassButton>(true) is null ? e : null; _grabAt = e.GetPosition(this); _grabbed = m; }, RoutingStrategies.Tunnel);
        c.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_grab is not { } from || _grabbed != m || _dragsOut) return; var p = e.GetPosition(this); var by = p - _grabAt; bool outside = !new Rect(Bounds.Size).Contains(p);
            if (!outside && (Math.Abs(by.X) * Math.Abs(by.X) + by.Y * by.Y < 196 || !anyWay && Math.Abs(by.Y) < Math.Abs(by.X) * 1.3)) return; e.Handled = true; _ = DragOut(_picked is { } s && s.Contains(m.Id) ? _data.Memos.Where(x => s.Contains(x.Id)).ToList() : [m], from, e.Pointer);
        }, RoutingStrategies.Tunnel);
        c.AddHandler(PointerReleasedEvent, (_, _) => _grab = null, RoutingStrategies.Tunnel, true); return c;
    }
    async Task DragOut(IReadOnlyList<Memo> memos, PointerPressedEventArgs from, IPointer pointer)
    {
        _dragsOut = true;
        try
        {
            var dir = await Task.Run(MemoShare.NewFolder); var files = new List<string>(); foreach (var m in memos) { var to = Path.Combine(dir, UniqueIn(dir, MemoNames.SafeFileName(m.Title) + (m.Enhance ? Ext(Own(m)) : Path.GetExtension(m.File)))); await MakeCopy(m, to, Own(m), m.Enhance, new Progress<double>(), default); files.Add(to); }
            if (_grab != from) { Toast("It wasn't ready yet. Try again, or choose “Share…” in its menu."); return; }   // (the button was let go meanwhile)
            _grab = null; pointer.Capture(null); if (DragStandIn is { } see) { see(files); return; }
            var data = new DataTransfer(); foreach (var f in files) if (await StorageProvider.TryGetFileFromPathAsync(new Uri("file://" + Uri.EscapeDataString(f).Replace("%2F", "/"))) is { } file) data.Add(DataTransferItem.CreateFile(file)); await DragDrop.DoDragDropAsync(from, data, DragDropEffects.Copy);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException) { Log.Note("Memo drag: " + e.GetType().Name); Toast("It couldn't be dragged out. Choose “Save a Copy…” in its menu."); }
        finally { _dragsOut = false; _grab = null; }
    }

    // ───────── Control Center and the media keys ─────────

    readonly NowPlaying _now = new(); internal NowPlaying Now => _now; internal void Collapse() => Expand(null);
    void InitNow()
    {
        _now.Pressed += (what, at) =>
        {
            if (_rec.IsRecording || _player.Path is null) return; switch (what) { case 0: _player.Play(); break; case 1: _player.Pause(); break; case 2: _player.Toggle(); break; case 3: _player.Seek(Math.Min(Math.Max(0, _player.Duration - 0.1), _player.Position + 15)); break; case 4: _player.Seek(_player.Position - 15); break; case 5: _player.Seek(at); break; }
        };
        void Tell() { if (_player.Path is null || Find(_expanded) is not { } m) _now.Clear(); else if (_player.IsPlaying || _now.Said.Length > 0) _now.Show(m.Title, m.Created.LocalDateTime.ToString("D"), _player.IsPlaying, _player.Position, _player.Duration > 0 ? _player.Duration : m.Duration, _player.Speed); }
        _player.StateChanged += Tell; _player.PositionChanged += Tell;
    }
}

/// <summary>What Control Center and the lock screen show while a recording plays. macOS counts on by itself, so it's only told when something changed.</summary>
sealed class NowPlaying
{
    static NowPlaying? _me; bool _keys, _playing; long _told; double _at, _length, _rate;
    /// <summary>0 play, 1 pause, 2 either, 3 on, 4 back, 5 to a place.</summary>
    public event Action<int, double>? Pressed;
    /// <summary>What macOS was told last, and how often (the checks).</summary>
    internal string Said { get; private set; } = ""; internal int Times { get; private set; }
    [System.Runtime.InteropServices.UnmanagedCallersOnly] static void OnKey(int what, double v) => Dispatcher.UIThread.Post(() => _me?.Press(what, v));
    internal void Press(int what, double v = 0) => Pressed?.Invoke(what, v);

    public void Show(string title, string line, bool playing, double at, double length, double rate)
    {
        var now = title + " | " + line; bool other = now != Said; double here = _at + (_playing ? (Environment.TickCount64 - _told) / 1000.0 * _rate : 0); if (!other && playing == _playing && length == _length && rate == _rate && Math.Abs(here - at) < 1) return;
        Said = now; Times++; _playing = playing; _at = at; _length = length; _rate = rate; _told = Environment.TickCount64; if (Mac.Quiet) return; _me = this; if (!_keys) { _keys = true; unsafe { Pod.pod_keys(&OnKey); } Pod.pod_skips(15, 15); }
        if (other) unsafe { Pod.pod_now(title, line, "", null, 0); } Pod.pod_now_at(playing ? 1 : 2, at, length, rate);
    }
    public void Clear() { if (Said.Length == 0) return; Said = ""; _playing = false; if (!Mac.Quiet) Pod.pod_now_at(0, 0, 0, 0); }
}
