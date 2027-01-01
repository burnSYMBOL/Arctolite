using Arctolite.Core.Notifications;

namespace Arctolite.UI.Notifications;

/// <summary>
/// "Now playing" as a Live Activity for a media session (Player, Music, Podcasts): title, artist or show, playing or
/// paused, with Play/Pause and Next buttons that act like the media keys. Call from the UI thread.
/// </summary>
internal sealed class NowPlayingLive
{
    readonly string _app;
    readonly Action _play, _pause, _next;
    string _title = "", _sub = "";
    bool? _playing;

    public NowPlayingLive(string app, Action play, Action pause, Action next)
    {
        _app = app;
        _play = play;
        _pause = pause;
        _next = next;
    }

    string Id => "nowplaying." + _app;

    public void SetTrack(string title, string subtitle) { _title = title ?? ""; _sub = subtitle ?? ""; Update(); }

    /// <summary>true playing, false paused, null stopped (the activity ends).</summary>
    public void SetPlaying(bool? playing) { _playing = playing; Update(); }

    public void End() { _playing = null; LiveActivities.End(Id); }

    void Update()
    {
        if (_playing is null || _title.Length == 0) { LiveActivities.End(Id); return; }
        bool on = _playing == true;
        string sub = (on ? "Playing" : "Paused") + (_sub.Length > 0 ? " · " + _sub : "");
        var actions = new List<LiveAction> { new("toggle", on ? "Pause" : "Play"), new("next", "Next") };
        if (LiveActivities.Running(Id))
            LiveActivities.Update(Id, a => { a.Title = _title; a.Subtitle = sub; a.Actions = actions; });
        else
            LiveActivities.Start(Id, _app, _title, sub, actions: actions, onAction: a =>
            {
                if (a == "next") _next();
                else if (_playing == true) _pause();
                else _play();
            });
    }
}
