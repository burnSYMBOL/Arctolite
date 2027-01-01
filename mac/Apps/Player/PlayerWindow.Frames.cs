namespace Arctolite.UI.Player;

/// <summary>
/// One frame back, exactly. VLC can only go forward by single frames, and a jump lands a frame or two off. So the player
/// jumps to a moment before, steps forward until it sees the frame it came from, and then does the same up to the one
/// before that. The screen holds its picture meanwhile.
/// </summary>
public sealed partial class PlayerWindow
{
    /// <summary>How the shown frame was reached: a jump to At and so many frames forward. Looks: every frame since that jump.</summary>
    sealed class Steps { public long At; public List<ulong> Looks = new(); }
    Steps? _steps; int _stepping;
    void ForgetSteps() => _steps = null; internal bool IsStepping => Volatile.Read(ref _stepping) != 0;

    void FrameStepBy(int dir)
    {
        if (_mp is null || _isAudio || _mp.Length <= 0 || _screen is not { } screen) return; if (_mp.State is LibVLCSharp.Shared.VLCState.Ended or LibVLCSharp.Shared.VLCState.Stopped) return;
        var mp = _mp; if (Interlocked.CompareExchange(ref _stepping, 1, 0) != 0) return; // (a held key: the next one when this one is there)
        double frame = 1000.0 / Math.Clamp(CurrentFps(), 5, 240); long now = Math.Max(0, mp.Time);
        Vlc(() =>
        {
            bool first = false; try { if (mp.IsPlaying) { mp.SetPause(true); for (int i = 0; i < 25 && mp.IsPlaying; i++) Thread.Sleep(10); Thread.Sleep(60); _steps = null; } if (dir > 0) Ahead(); else first = !Back(); }
            finally { screen.Hold(false); Interlocked.Exchange(ref _stepping, 0); }
            Dispatcher.BeginInvoke(() => { if (_closed) return; Flash(first ? "This is the first frame" : dir > 0 ? "Next frame ›" : "‹ Previous frame"); ShowControls(); });
        });
        void Ahead() { bool came = Next(); if (_steps is { } s) { if (came) s.Looks.Add(screen.Look()); else _steps = null; } }
        bool Next() { long n = screen.Facts.Frames; mp.NextFrame(); return Wait(n, 500); }
        bool Wait(long from, int ms) { for (int i = 0; i < ms / 4; i++) { if (screen.Facts.Frames > from) return true; Thread.Sleep(4); } return false; }
        void Go(long at) { long n = screen.Facts.Frames; mp.Time = at; if (!Wait(n, 1200)) { mp.NextFrame(); Wait(n, 500); } else Thread.Sleep(12); }
        bool Back()
        {
            var shown = screen.Look(); screen.Hold(true);
            if (_steps is not { Looks.Count: > 1 } s || s.Looks[^1] != shown)
            {
                double guess = _steps is { } o && o.Looks.Count > 0 && o.Looks[^1] == shown ? o.At + (o.Looks.Count - 1) * frame : now; s = null!;
                for (double back = 320, tries = 0; tries < 7; tries++, back = back * 1.6 + 200)
                {
                    long at = (long)Math.Max(0, guess - back); Go(at); var t = new Steps { At = at }; t.Looks.Add(screen.Look()); int want = (int)Math.Round(back / frame), found = -1;
                    for (int k = 0; k < want + 12 + 400 / frame; k++)
                    {
                        if (t.Looks[^1] == shown) { found = k; if (k >= want) break; } else if (found >= 0) break; // (frames that look the same: the one nearest to where it should be)
                        if (!Next()) break; t.Looks.Add(screen.Look());
                    }
                    if (found > 0) { t.Looks.RemoveRange(found + 1, t.Looks.Count - found - 1); s = t; break; }
                    if (at == 0) { if (found == 0) { Go(0); _steps = t; return false; } break; }
                }
                if (s is null) { Go(now); _steps = null; return true; } // (not found again: better where it was than somewhere else)
            }
            // The same way again, one frame less.
            s.Looks.RemoveAt(s.Looks.Count - 1); var aim = s.Looks[^1]; int steps = s.Looks.Count - 1; Go(s.At); for (int i = 0; i < steps; i++) Next(); for (int i = 0; i < 4 && screen.Look() != aim; i++) Next();
            _steps = screen.Look() == aim ? s : null; return true;
        }
    }
}
