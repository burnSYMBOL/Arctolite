using Arctolite.Core.Apps.Memos;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// Recording from the menu bar and with keys that work in every app. While it records, the time stands beside the icon
/// (set once a second); otherwise the item costs nothing. Closing the window then leaves the app in the menu bar.
/// </summary>
static class MenuRecord
{
    static MemosWindow? _w; static DispatcherTimer? _tick; internal static string? Trouble; static MemoSettings S => _w!.Settings; static KeyCombo Keys => new(S.RecordKey, S.RecordMods); internal static string? KeyLabel => S.RecordMods == 0 ? null : QuickKeys.Label(Keys, S.RecordKeyName); internal static bool Ticks => _tick?.IsEnabled == true;
    public static void Apply(MemosWindow w)
    {
        _w = w; Trouble = null; if (!S.MenuBar) { QuickKeys.Release(); StatusItem.Remove(); _tick?.Stop(); return; }
        if (KeyLabel is not { } k) QuickKeys.Release(); else if (!QuickKeys.Take(Keys, w.RecordOrStop)) Trouble = $"{k} is taken by another app. Choose other keys."; Status();
    }
    public static void Status()
    {
        if (_w is not { } w || !S.MenuBar) return; var r = w.Recorder; bool on = r.IsRecording; if (_tick is null) { _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _tick.Tick += (_, _) => Status(); } if (on && !r.IsPaused) { if (!_tick.IsEnabled) _tick.Start(); } else _tick.Stop();
        var keys = KeyLabel is { } k && Trouble is null ? "   " + k : ""; StatusItem.Set(on ? r.IsPaused ? "pause.circle" : "record.circle.fill" : "waveform", on ? MemoTime.Clock(r.Elapsed) : null, on ? [new("Stop and Keep" + keys, w.RecordOrStop), new(r.IsPaused ? "Carry On" : "Pause", w.PauseResume), new("Add a Marker", w.AddMarker), new("-", null), new("Open Voice Memos", Linger.Show)] : [new("Record" + keys, w.RecordOrStop), new("Open Voice Memos", Linger.Show)]);
    }
    public static void End() { _tick?.Stop(); _tick = null; QuickKeys.Release(); _w = null; }
}

public sealed partial class MemosWindow
{
    void MenuBarSettings(StackPanel s)
    {
        s.Children.Add(SettingsCaption("Menu bar")); var keys = new GlassButton(null, "") { IsVisible = _settings.MenuBar, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; var trouble = Ui.Text("", 13, Skin.SubText, wrap: true);
        void Name() { keys.IsVisible = _settings.MenuBar; keys.Text = MenuRecord.KeyLabel is { } k ? "Shortcut: " + k : "Choose a Shortcut…"; AutomationProperties.SetName(keys, "Shortcut for recording"); trouble.Text = MenuRecord.Trouble ?? ""; trouble.IsVisible = MenuRecord.Trouble is not null; }
        s.Children.Add(SwitchRow("Record from the menu bar", "Starts and stops a recording from any app, also when this window is closed. The time stands in the menu bar while it records", _settings.MenuBar, on => { _settings.MenuBar = on; SaveSettings(); MenuRecord.Apply(this); Name(); }));
        keys.Click += async () => { if (await ShortcutPick.Ask(Sheets, MenuRecord.KeyLabel ?? "") is { } k) { _settings.RecordKey = k.Keys.Code; _settings.RecordMods = k.Keys.Mods; _settings.RecordKeyName = k.Name; SaveSettings(); } MenuRecord.Apply(this); Name(); }; Name(); s.Children.Add(keys); s.Children.Add(trouble);
    }
}
