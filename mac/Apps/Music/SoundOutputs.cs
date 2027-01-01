using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Music;

/// <summary>One of the Mac's sound outputs. <paramref name="Uid"/> stays the same when it's unplugged and plugged in again, <paramref name="Id"/> doesn't.</summary>
public sealed record SoundOutput(string Uid, string Name, uint Id, bool AirPlay = false);

/// <summary>The Mac's sound outputs, as macOS lists them. It tells when they change; nothing is asked over and over.</summary>
static unsafe partial class SoundOutputs
{
    const string Lib = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio", Box = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox"; const uint System_ = 1, Devices = 0x64657623 /* dev# */, Default = 0x644F7574 /* dOut */, Global = 0x676C6F62, Output = 0x6F757470;
    [StructLayout(LayoutKind.Sequential)] struct Address(uint what, uint scope) { public uint What = what, Scope = scope, Element = 0; }
    [LibraryImport(Lib)] private static partial int AudioObjectGetPropertyDataSize(uint o, Address* a, uint n, void* q, uint* size);
    [LibraryImport(Lib)] private static partial int AudioObjectGetPropertyData(uint o, Address* a, uint n, void* q, uint* size, void* to);
    [LibraryImport(Lib)] private static partial int AudioObjectAddPropertyListener(uint o, Address* a, delegate* unmanaged<uint, uint, Address*, void*, int> f, void* mine);
    [LibraryImport(Box)] private static partial int AudioUnitSetProperty(nint unit, uint what, uint scope, uint element, void* value, uint size);
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static partial void CFRelease(nint o);

    /// <summary>The checks: other outputs than this Mac's.</summary>
    internal static Func<List<SoundOutput>>? StandIn { get; set; }
    static event Action? Heard; static bool _listening;
    /// <summary>Outputs came or went, or the Mac uses another one. On any thread.</summary>
    public static event Action? Changed
    {
        add { Heard += value; if (_listening || StandIn is not null) return; _listening = true; foreach (var what in new[] { Devices, Default }) { var a = new Address(what, Global); _ = AudioObjectAddPropertyListener(System_, &a, &OnChange, null); } }
        remove => Heard -= value;
    }
    [UnmanagedCallersOnly] static int OnChange(uint o, uint n, Address* a, void* mine) { Tell(); return 0; }
    internal static void Tell() { try { Heard?.Invoke(); } catch (Exception e) { Log.Error("Sound outputs", e); } }

    static string Text(uint o, uint what) { var a = new Address(what, Global); nint s = 0; uint n = (uint)sizeof(nint); if (AudioObjectGetPropertyData(o, &a, 0, null, &n, &s) != 0 || s == 0) return ""; var t = Mac.Text(s); CFRelease(s); return t; }
    static uint Number(uint o, uint what) { var a = new Address(what, Global); uint v = 0, n = 4; return AudioObjectGetPropertyData(o, &a, 0, null, &n, &v) == 0 ? v : 0; }
    public static List<SoundOutput> All() => StandIn is { } s ? s() : Mac.Pool(() =>
    {
        var all = new List<SoundOutput>(); var a = new Address(Devices, Global); uint size = 0; if (AudioObjectGetPropertyDataSize(System_, &a, 0, null, &size) != 0 || size == 0) return all; var ids = new uint[size / 4]; fixed (uint* p = ids) if (AudioObjectGetPropertyData(System_, &a, 0, null, &size, p) != 0) return all;
        foreach (var id in ids.Take((int)(size / 4)))
        {
            var streams = new Address(0x73746D23 /* stm# */, Output); uint n = 0; if (AudioObjectGetPropertyDataSize(id, &streams, 0, null, &n) != 0 || n == 0 || Number(id, 0x6869646E /* hidn */) != 0) continue; string uid = Text(id, 0x75696420 /* uid  */), name = Text(id, 0x6C6E616D /* lnam */);
            if (uid.Length > 0 && name.Length > 0 && !uid.StartsWith("CADefaultDevice", StringComparison.Ordinal)) all.Add(new(uid, name, id, Number(id, 0x7472616E /* tran */) == 0x61697270 /* airp */)); // (that one is made by macOS for this app itself)
        }
        return all.OrderBy(o => o.Name, StringComparer.CurrentCulture).ToList();
    });
    /// <summary>The device with this lasting name; 0 when it isn't there (or none is wanted).</summary>
    public static uint Find(string uid) => uid.Length == 0 ? 0 : All().FirstOrDefault(o => o.Uid == uid)?.Id ?? 0;
    /// <summary>The name of the output the Mac uses now.</summary>
    public static string MacsOwn() => StandIn is { } s ? s().FirstOrDefault()?.Name ?? "" : Number(System_, Default) is > 0 and var id ? Mac.Pool(() => Text(id, 0x6C6E616D)) : "";
    /// <summary>Has an engine's output play on this device.</summary>
    public static bool Use(nint unit, uint id) { if (StandIn is not null) return true; if (unit == 0) return false; int e = AudioUnitSetProperty(unit, 2000 /* kAudioOutputUnitProperty_CurrentDevice */, 0, 0, &id, 4); if (e != 0) Log.Note("The sound output couldn't be chosen: " + e); return e == 0; }
}

public sealed partial class MusicWindow
{
    /// <summary>Choosing where the music plays. The list follows what's plugged in while it's open.</summary>
    async void ShowOutputs()
    {
        Action? fill = null; void Changed() => Dispatcher.UIThread.Post(() => { if (!_closed) fill?.Invoke(); }); SoundOutputs.Changed += Changed;
        try
        {
            await Sheets.Show<bool?>(done =>
            {
                var root = new DockPanel(); var head = SheetHost.Header("Sound Output", "Where Music plays. Other apps aren't changed."); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); var foot = SheetHost.Buttons(ok); DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot); var rows = new StackPanel { Margin = new Thickness(0, 0, 12, 0) }; root.Children.Add(Kit.Scroller(rows)); int asked = 0;
                fill = async () =>
                {
                    int n = ++asked; var (all, own) = await Task.Run(() => (SoundOutputs.All(), SoundOutputs.MacsOwn())); if (n != asked || _closed) return; rows.Children.Clear(); bool there = Settings.Output.Length == 0 || all.Any(o => o.Uid == Settings.Output);
                    void Add(string uid, string name, string detail, bool on, bool can = true)
                    {
                        var g = Columns(34, 0); if (on) { var c = Ui.Icon(Glyph.Check, 14, Skin.Text); c.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(c); } var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; t.Children.Add(Ui.Text(name, 15, can ? Skin.Text : Skin.SubText)); if (detail.Length > 0) t.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true)); Grid.SetColumn(t, 1); g.Children.Add(t); var b = new Border { Child = g, MinHeight = 46, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 5), Background = Brushes.Transparent }; AutomationProperties.SetName(b, name); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); rows.Children.Add(b);
                        if (can) Kit.Pressable(b, () => { Settings.Output = uid; Settings.OutputName = uid.Length == 0 ? "" : name; _player.SetOutput(uid); SaveSoon(); fill?.Invoke(); }, null, P.CardHover);
                    }
                    Add("", "Same as the Mac", own.Length > 0 ? "Now " + own : "", Settings.Output.Length == 0); foreach (var o in all) Add(o.Uid, o.Name, o.AirPlay ? "AirPlay" : "", o.Uid == Settings.Output); if (!there) Add(Settings.Output, Settings.OutputName.Length > 0 ? Settings.OutputName : "The chosen output", "Not connected. Until it's back, Music plays where the Mac does.", true, false);
                    var note = Ui.Text("An AirPlay speaker or TV that isn't in the list: click Sound in Control Center (top right of the screen), choose it there, and leave “Same as the Mac” on here.", 12, Skin.SubText, wrap: true); note.Margin = new Thickness(10, 12, 0, 0); rows.Children.Add(note);
                };
                fill(); return root;
            }, 480);
        }
        finally { fill = null; SoundOutputs.Changed -= Changed; }
    }
    string OutputLabel => Settings.Output.Length == 0 ? "Sound Output…" : "Sound Output: " + (Settings.OutputName.Length > 0 ? Settings.OutputName : "chosen");
}
