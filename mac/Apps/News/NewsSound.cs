using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>The bar at the bottom of the window that plays a story's episode, also while you read something else.</summary>
public sealed partial class NewsWindow
{
    readonly Border _soundBar = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(14, 8, 10, 8), BorderThickness = new Thickness(0, 1, 0, 0) };
    readonly StorySound _sound = new();
    readonly DispatcherTimer _soundClock = new() { Interval = TimeSpan.FromMilliseconds(500) }; // only while it plays
    Article? _heard; GlassButton? _soundPlay, _soundSpeed; GlassSlider? _soundAt; TextBlock? _soundTime; double _soundLength = -1;
    const double SoundHeight = 62;
    static readonly double[] Speeds = [0.8, 1, 1.2, 1.5, 1.75, 2];

    static bool IsSound(Article a) => IsWeb(a.EnclosureUrl) && (a.EnclosureType?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true || a.EnclosureType is null or "" && SoundFile(a.EnclosureUrl!));
    static bool SoundFile(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && Path.GetExtension(u.AbsolutePath).ToLowerInvariant() is ".mp3" or ".m4a" or ".m4b" or ".aac" or ".wav" or ".aif" or ".aiff" or ".flac";

    internal StorySound Sound => _sound;
    internal Article? Heard => _heard;

    /// <summary>Plays a story's episode, from where you stopped last time.</summary>
    internal void PlaySound(Article a, string? address = null)
    {
        address ??= a.EnclosureUrl; if (!IsWeb(address)) return;
        if (_heard == a && _sound.Open) { if (!_sound.Playing) ToggleSound(); return; }
        KeepPlace(); StopReading(); _heard = a; _soundLength = -1;
        _sound.Load(address!, Cfg.HeardTo.GetValueOrDefault(a.Id)); _sound.Speed((float)Cfg.SoundSpeed); _sound.Play();
        _soundBar.IsVisible = true; RoomForSound(); _soundClock.Start(); BuildSoundBar(); // may already know that it can't be played
        if (Cfg.MarkReadOnOpen && !a.Read) { a.Read = true; Changed(a); }
    }

    void RoomForSound() { var m = new Thickness(0, 0, 0, _soundBar.IsVisible ? SoundHeight : 0); _layout.Margin = m; _reader.Margin = m; }

    void SetupSound()
    {
        _soundBar.Height = SoundHeight; Body.Children.Add(_soundBar);
        _soundClock.Tick += (_, _) => SoundTick();
        Closed += (_, _) => { KeepPlace(); _soundClock.Stop(); _sound.Dispose(); };
    }

    void BuildSoundBar()
    {
        if (_heard is not { } a) return;
        _soundBar.Background = P.Bar; _soundBar.BorderBrush = P.Line;
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto") };
        GlassButton B(string glyph, string name, Action act, int column) { var b = IconButton(glyph, name, act); Grid.SetColumn(b, column); g.Children.Add(b); return b; }
        B("sf:gobackward.15", "Back 15 seconds", () => Skip(-15), 0);
        _soundPlay = B(_sound.Playing ? "sf:pause.fill" : "sf:play.fill", _sound.Playing ? "Pause the episode" : "Play the episode", ToggleSound, 1);
        B("sf:goforward.30", "Forward 30 seconds", () => Skip(30), 2);
        var middle = new Grid { Margin = new Thickness(12, 0, 8, 0), RowDefinitions = new RowDefinitions("Auto,*"), ColumnDefinitions = new ColumnDefinitions("*,Auto"), VerticalAlignment = VerticalAlignment.Center };
        var title = Ui.Text(a.Title, 13, P.Text, FontWeight.SemiBold); title.Cursor = Cursors.Hand; AutomationProperties.SetName(title, "Go to the story of this episode"); title.PointerReleased += (_, _) => { if (S.AllArticles.Contains(a)) OpenArticle(a); }; middle.Children.Add(title);
        _soundTime = Ui.Text("", 12, P.SubText); _soundTime.Margin = new Thickness(10, 0, 0, 0); Grid.SetColumn(_soundTime, 1); middle.Children.Add(_soundTime);
        _soundAt = new GlassSlider(0, Math.Max(1, _sound.Length), _sound.Position, 1) { Height = 24 }; AutomationProperties.SetName(_soundAt, "Place in the episode"); _soundAt.Committed += v => { _sound.Seek(v); SoundTick(); }; Grid.SetRow(_soundAt, 1); Grid.SetColumnSpan(_soundAt, 2); middle.Children.Add(_soundAt);
        Grid.SetColumn(middle, 3); g.Children.Add(middle);
        _soundSpeed = new GlassButton(null, Cfg.SoundSpeed.ToString("0.##") + "×") { MinWidth = 52, MinHeight = 36, VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(_soundSpeed, "Speed"); _soundSpeed.Click += () => ShowMenu(Speeds.Select(v => new MenuItemSpec(Math.Abs(v - Cfg.SoundSpeed) < 0.01 ? Glyph.Check : "", v.ToString("0.##") + "×", () => { Cfg.SoundSpeed = v; S.MarkDirty(settings: true); _sound.Speed((float)v); BuildSoundBar(); })).ToList(), _soundSpeed, "Speed");
        Grid.SetColumn(_soundSpeed, 4); g.Children.Add(_soundSpeed);
        B(Glyph.Close, "Stop and close the player", CloseSound, 5);
        _soundBar.Child = g; SoundTick();
    }

    void ToggleSound()
    {
        if (!_sound.Open) return;
        if (_sound.Playing) { _sound.Pause(); KeepPlace(); _soundClock.Stop(); } else { StopReading(); if (_sound.Ended) _sound.Seek(0); _sound.Play(); _soundClock.Start(); }
        ShowPlaying();
    }
    void Skip(double by) { _sound.Seek(_sound.Position + by); SoundTick(); }
    internal void CloseSound() { KeepPlace(); _soundClock.Stop(); _sound.Dispose(); _heard = null; _soundBar.IsVisible = false; _soundBar.Child = null; RoomForSound(); }

    void SoundTick()
    {
        _sound.Tick(); if (_soundAt is null || _soundTime is null || _heard is not { } a) return;
        if (_sound.Problem is { } bad) { Log.Info("Episode: " + bad); CloseSound(); Toast("This episode couldn't be played. " + (bad.EndsWith('.') ? bad : bad + "."), "Open in browser", () => Mac.OpenUrl(a.EnclosureUrl!)); return; }
        double n = _sound.Length, at = _sound.Position; if (n > 0 && Math.Abs(n - _soundLength) > 0.5) { _soundLength = n; BuildSoundBar(); return; }
        if (!_soundAt.IsDragging) _soundAt.Value = at; _soundTime.Text = n > 0 ? Clock(at) + " of " + Clock(n) : "Loading…";
        if (_sound.Playing && _sound.Ended) { _sound.Pause(); _soundClock.Stop(); Cfg.HeardTo.Remove(a.Id); S.MarkDirty(settings: true); ShowPlaying(); }
    }
    void ShowPlaying() { if (_soundPlay is null) return; var name = _sound.Playing ? "Pause the episode" : "Play the episode"; _soundPlay.GlyphText = _sound.Playing ? "sf:pause.fill" : "sf:play.fill"; _soundPlay.ToolTip = name; AutomationProperties.SetName(_soundPlay, name); }
    static string Clock(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}"; }

    /// <summary>Remembers how far you've listened (the last 200 episodes).</summary>
    void KeepPlace()
    {
        if (_heard is not { } a || !_sound.Open) return; double at = _sound.Position; Cfg.HeardTo.Remove(a.Id);
        if (at > 10 && !_sound.Ended) { while (Cfg.HeardTo.Count >= 200) Cfg.HeardTo.Remove(Cfg.HeardTo.Keys.First()); Cfg.HeardTo[a.Id] = Math.Floor(at); }
        S.MarkDirty(settings: true);
    }
}
