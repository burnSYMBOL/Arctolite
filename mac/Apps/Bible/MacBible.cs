using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Avalonia.Platform;

namespace Arctolite.UI.Apps.Bible;

/// <summary>macOS' own share menu for text or a picture.</summary>
static partial class MacShare
{
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial void SendShow(nint o, nint s, Box r, nint view, nint edge);
    struct Box { public double X, Y, W, H; }
    static nint _picker;
    /// <summary>Opens the share menu under a control; false when it can't (the caller copies instead).</summary>
    public static bool Show(Control at, string text, byte[]? png = null)
    {
        if (Mac.Quiet || TopLevel.GetTopLevel(at) is not { } top || top.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSView: not 0 } h) return false; var p = at.TranslatePoint(default, top) ?? default;
        return Mac.Pool(() =>
        {
            Mac.Load("AppKit"); nint item = png is null ? Mac.Str(text) : Mac.Send(Mac.Send(Mac.C("NSImage"), Mac.S("alloc")), Mac.S("initWithData:"), Mac.Data(png)); if (item == 0) return false; var items = Mac.Send(Mac.C("NSArray"), Mac.S("arrayWithObject:"), item); if (png is not null) Mac.Send(item, Mac.S("release"));
            if (_picker != 0) Mac.Send(_picker, Mac.S("release")); _picker = Mac.Send(Mac.Send(Mac.C("NSSharingServicePicker"), Mac.S("alloc")), Mac.S("initWithItems:"), items); if (_picker == 0) return false;
            // AppKit counts from the bottom unless the view is flipped.
            bool flipped = (byte)Mac.Send(h.NSView, Mac.S("isFlipped")) != 0; double y = flipped ? p.Y : top.Bounds.Height - p.Y - at.Bounds.Height; SendShow(_picker, Mac.S("showRelativeToRect:ofView:preferredEdge:"), new Box { X = p.X, Y = y, W = at.Bounds.Width, H = at.Bounds.Height }, h.NSView, flipped ? 1 : 3); return true;
        });
    }
}

/// <summary>
/// The reader's own ESV API key, in the Mac's Keychain: never in settings.json, never shared (Crossway's terms: "You may
/// not sell, share, or publish your access key").
/// </summary>
static partial class EsvKey
{
    const string Sec = "/System/Library/Frameworks/Security.framework/Security";
    [LibraryImport(Sec)] private static partial int SecItemCopyMatching(nint q, out nint r);
    [LibraryImport(Sec)] private static partial int SecItemAdd(nint q, nint r);
    [LibraryImport(Sec)] private static partial int SecItemDelete(nint q);
    static nint K(string name) => NativeLibrary.TryLoad(Sec, out var l) && NativeLibrary.TryGetExport(l, name, out var p) ? Marshal.ReadIntPtr(p) : 0;
    static string? _cached;
    /// <summary>The names this uses are there in this macOS (the self-test; touches no Keychain item).</summary>
    internal static bool Ready => new[] { "kSecClass", "kSecClassGenericPassword", "kSecAttrService", "kSecAttrAccount", "kSecValueData", "kSecReturnData" }.All(n => K(n) != 0) && NativeLibrary.TryGetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock", out _);
    static nint Query() { var d = Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionary")); Put(d, "kSecClass", K("kSecClassGenericPassword")); Put(d, "kSecAttrService", Mac.Str("com.burnsymbol.arctolite.bible.esv")); Put(d, "kSecAttrAccount", Mac.Str("ESV API key")); return d; }
    static void Put(nint d, string key, nint v) => Mac.Send(d, Mac.S("setObject:forKey:"), v, K(key));
    static nint Yes => Mac.Send(Mac.C("NSNumber"), Mac.S("numberWithBool:"), 1);
    /// <summary>Known without asking the Keychain: a marker in the settings says that there is a key.</summary>
    public static bool Has => _cached is { Length: > 0 } || BibleApp.Settings.EsvKeySaved;
    public static string? Get()
    {
        if (_cached is { Length: > 0 }) return _cached; if (Mac.Quiet || !BibleApp.Settings.EsvKeySaved) return null;
        try { _cached = Mac.Pool(() => { var q = Query(); Put(q, "kSecReturnData", Yes); int e = SecItemCopyMatching(q, out var r); if (e != 0 || r == 0) { Log.Note("ESV key: the Keychain said " + e); return ""; } var b = Mac.Bytes(r); Mac.Send(r, Mac.S("release")); return Encoding.UTF8.GetString(b); }); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("ESV key: " + ex.Message); }
        return string.IsNullOrEmpty(_cached) ? null : _cached;
    }
    /// <summary>Saves (or with nothing, removes) the key. False when the Keychain refused; the key then lasts until the app closes.</summary>
    public static bool Set(string? key)
    {
        key = key?.Trim() ?? ""; _cached = key; if (Mac.Quiet) return true;
        bool ok = Mac.Pool(() => { SecItemDelete(Query()); if (key.Length == 0) return true; var q = Query(); Put(q, "kSecValueData", Mac.Data(Encoding.UTF8.GetBytes(key))); int e = SecItemAdd(q, 0); if (e != 0) Log.Warn("ESV key: the Keychain said " + e); return e == 0; });
        BibleApp.Settings.EsvKeySaved = ok && key.Length > 0; BibleApp.Save(); return ok;
    }
}

/// <summary>
/// Reading-plan reminders and the daily verse, handed to macOS two weeks ahead (its own notification centre keeps and
/// shows them), so they come with the app closed and nothing of Arctolite runs for them. Opening the app tops them up.
/// </summary>
static unsafe class Reminders
{
    public sealed record Item(string Id, DateTime At, string Title, string Text);
    /// <summary>For the off-screen checks: what would be handed to macOS.</summary>
    internal static IReadOnlyList<Item> Last { get; private set; } = [];

    [StructLayout(LayoutKind.Sequential)] struct Block { public nint Isa; public int Flags, Reserved; public nint Invoke; public nint Descriptor; }
    static Action<bool>? _answer; static nint _block;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void Answered(nint block, byte granted, nint error) { bool ok = granted != 0; Dispatcher.UIThread.Post(() => { var a = _answer; _answer = null; a?.Invoke(ok); }); }

    /// <summary>macOS' notification centre; 0 outside an app bundle (it would refuse with a crash).</summary>
    static nint Center() { if (Mac.Quiet || Mac.Send(Mac.Send(Mac.C("NSBundle"), Mac.S("mainBundle")), Mac.S("bundleIdentifier")) == 0) return 0; Mac.Load("UserNotifications"); var c = Mac.C("UNUserNotificationCenter"); return c == 0 ? 0 : Mac.Send(c, Mac.S("currentNotificationCenter")); }

    /// <summary>Asks macOS for permission to notify (it asks the reader once) and says how that went.</summary>
    public static void Ask(Action<bool> answer)
    {
        if (Mac.Quiet) { answer(true); return; }
        bool asked = Mac.Pool(() =>
        {
            var c = Center(); if (c == 0) return false; _answer = answer;
            if (_block == 0)
            {
                var d = (nint*)NativeMemory.AllocZeroed(2, (nuint)sizeof(nint)); d[1] = sizeof(Block); var b = (Block*)NativeMemory.AllocZeroed((nuint)sizeof(Block));
                b->Isa = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock"); b->Flags = 1 << 28; b->Invoke = (nint)(delegate* unmanaged[Cdecl]<nint, byte, nint, void>)&Answered; b->Descriptor = (nint)d; _block = (nint)b;
            }
            Mac.Send(c, Mac.S("requestAuthorizationWithOptions:completionHandler:"), 1 << 1 | 1 << 2, _block); return true;
        });
        if (!asked) answer(false);
    }

    /// <summary>The next two weeks: one a day for each plan with a reminder time, and the daily verse when it's on.</summary>
    public static List<Item> Wanted(DateTime now)
    {
        var all = new List<Item>(); var s = BibleApp.Settings;
        foreach (var p in BibleApp.Library.Plans)
        {
            if (BiblePlans.Get(p.PlanId) is not { } plan || p.Finished(plan.Length)) continue;
            foreach (var (when, day) in p.Reminders(now, plan.Length, 14)) all.Add(new($"plan/{p.PlanId}/{day}", when, plan.Name, $"Day {day}: {plan.Days[day - 1].Title}"));
        }
        if (s.DailyVerse is { } at)
        {
            var text = BibleApp.Text(BibleApp.Current?.Id); var day = DateOnly.FromDateTime(now);
            for (int i = 0, n = 0; n < 14; i++) { var d = day.AddDays(i); var when = d.ToDateTime(at); if (when <= now) continue; n++; var r = VerseOfTheDay.For(d); var words = text is null ? "" : string.Join(" ", text.Passage(r).Select(v => v.Text)); all.Add(new($"verse/{d:yyyy-MM-dd}", when, "Verse of the Day · " + r, words.Length > 0 ? words : "Open Arctolite Bible to read it.")); }
        }
        return all.OrderBy(i => i.At).Take(60).ToList(); // macOS keeps 64 for an app
    }

    /// <summary>Replaces what macOS has with what's wanted now.</summary>
    public static void Sync()
    {
        var wanted = Wanted(DateTime.Now); Last = wanted; if (Mac.Quiet) return; bool ever = BibleApp.Settings.RemindersUsed; if (wanted.Count == 0 && !ever) return;
        try
        {
            Mac.Pool(() =>
            {
                var c = Center(); if (c == 0) return 0; Mac.Send(c, Mac.S("removeAllPendingNotificationRequests"));
                foreach (var w in wanted)
                {
                    var content = Mac.Send(Mac.Send(Mac.C("UNMutableNotificationContent"), Mac.S("alloc")), Mac.S("init")); Mac.Send(content, Mac.S("setTitle:"), Mac.Str(w.Title)); Mac.Send(content, Mac.S("setBody:"), Mac.Str(w.Text)); Mac.Send(content, Mac.S("setSound:"), Mac.Send(Mac.C("UNNotificationSound"), Mac.S("defaultSound")));
                    var when = Mac.Send(Mac.Send(Mac.C("NSDateComponents"), Mac.S("alloc")), Mac.S("init")); foreach (var (set, v) in new[] { ("setYear:", w.At.Year), ("setMonth:", w.At.Month), ("setDay:", w.At.Day), ("setHour:", w.At.Hour), ("setMinute:", w.At.Minute) }) Mac.Send(when, Mac.S(set), v);
                    var trigger = Mac.Send(Mac.C("UNCalendarNotificationTrigger"), Mac.S("triggerWithDateMatchingComponents:repeats:"), when, 0); Mac.Send(c, Mac.S("addNotificationRequest:withCompletionHandler:"), Mac.Send(Mac.C("UNNotificationRequest"), Mac.S("requestWithIdentifier:content:trigger:"), Mac.Str(w.Id), content, trigger), 0); Mac.Send(content, Mac.S("release")); Mac.Send(when, Mac.S("release"));
                }
                return 0;
            });
            if (ever != wanted.Count > 0) { BibleApp.Settings.RemindersUsed = wanted.Count > 0; BibleApp.Save(); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Bible reminders: " + ex.Message); }
    }
}

/// <summary>What reads aloud: the Mac's voices, or a stand-in in the off-screen checks.</summary>
interface ISpeaker { void Say(string text, string voice, double rate); bool Speaking { get; } void Stop(); }
sealed class MacSpeaker : ISpeaker { public void Say(string text, string voice, double rate) => Mac.Speak(text, voice, rate); public bool Speaking => Mac.Speaking; public void Stop() => Mac.Hush(); }

sealed record BibleVoice(string Id, string Name, string Language, int Quality)
{
    public string Kind => Quality switch { 4 => "Premium", 3 => "Enhanced", 2 => "Standard", _ => "Simple" };
}

/// <summary>
/// Reading aloud with the voices installed on this Mac, a verse at a time, so the window can follow along. A small timer
/// asks whether the verse is finished; it runs only while something is being read.
/// </summary>
static class Speech
{
    internal static ISpeaker Engine { get; set; } = new MacSpeaker();
    static BibleWindow? _owner; static IReadOnlyList<(int Verse, string Text)> _parts = []; static int _at; static bool _paused, _heard; static long _said; static string _voice = ""; static Action<int?>? _progress; static Action<bool>? _finished; static DispatcherTimer? _timer;
    // Voices made for fun: they can't be listened to for a chapter.
    static readonly HashSet<string> Playful = ["Albert", "Bad News", "Bahh", "Bells", "Boing", "Bubbles", "Cellos", "Good News", "Jester", "Organ", "Superstar", "Trinoids", "Whisper", "Wobble", "Zarvox"];
    static List<BibleVoice>? _voices;
    public static IReadOnlyList<BibleVoice> Voices { get => _voices ??= Mac.Voices().Where(v => !Playful.Contains(v.Name)).Select(v => new BibleVoice(v.Id, v.Name, v.Language, v.Id.Contains(".premium.") ? 4 : v.Id.Contains(".enhanced.") ? 3 : v.Id.Contains(".compact.") || v.Id.Contains(".super-compact.") ? 2 : v.Id.Contains("eloquence") ? 0 : 1)).OrderByDescending(v => v.Quality).ThenBy(v => v.Name).ToList(); internal set { _voices = value.ToList(); _given = true; } }
    static bool _given; // by the checks
    public static void ForgetVoices() { if (!_given) _voices = null; }
    public static string Key(string language) => language.Split('-', '_')[0].ToLowerInvariant();
    public static List<BibleVoice> For(string language) { var k = Key(language); return Voices.Where(v => Key(v.Language) == k || k == "no" && Key(v.Language) == "nb" || k == "tl" && Key(v.Language) == "fil").ToList(); }
    /// <summary>The voice to read a language with: the chosen one, else the best this Mac has (its region first). Null: there's none.</summary>
    public static BibleVoice? VoiceFor(string language)
    {
        var all = For(language); if (BibleApp.Settings.Voices.TryGetValue(Key(language), out var id) && all.FirstOrDefault(v => v.Id == id) is { } chosen) return chosen;
        var here = System.Globalization.CultureInfo.CurrentCulture.Name; return all.OrderByDescending(v => v.Quality).ThenByDescending(v => v.Language.Equals(here, StringComparison.OrdinalIgnoreCase)).ThenByDescending(v => v.Name is "Samantha" or "Daniel").FirstOrDefault();
    }

    public static bool IsSpeaking(BibleWindow w) => _owner == w; public static bool Paused => _paused; public static int Now => _owner is null || _at >= _parts.Count ? 0 : _parts[_at].Verse;
    public static bool Start(BibleWindow w, string language, IReadOnlyList<(int Verse, string Text)> parts, Action<int?> progress, Action<bool> finished)
    {
        if (parts.Count == 0 || VoiceFor(language) is not { } v) return false; StopIf(_owner); _owner = w; _parts = parts; _voice = v.Id; _progress = progress; _finished = finished; _at = 0; _paused = false; Say(); return true;
    }
    static void Say()
    {
        _heard = false; _said = Environment.TickCount64; _progress?.Invoke(_parts[_at].Verse); Engine.Say(_parts[_at].Text, _voice, BibleApp.Settings.VoiceRate);
        if (_timer is null) { _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; _timer.Tick += (_, _) => Tick(); } _timer.Start();
    }
    static void Tick()
    {
        if (_owner is null || _paused) { _timer!.Stop(); return; } if (Engine.Speaking) { _heard = true; return; } if (!_heard && Environment.TickCount64 - _said < 1500) return;
        if (++_at < _parts.Count) { Say(); return; } _timer!.Stop(); var f = _finished; _owner = null; f?.Invoke(true);
    }
    /// <summary>Pauses, or goes on from the start of the verse it was at.</summary>
    public static void TogglePause() { if (_owner is null) return; _paused = !_paused; if (_paused) { _timer?.Stop(); Engine.Stop(); } else Say(); }
    /// <summary>A verse on or back while reading.</summary>
    public static void Skip(int by) { if (_owner is null) return; Engine.Stop(); _at = Math.Clamp(_at + by, 0, _parts.Count - 1); _paused = false; Say(); }
    public static void StopIf(BibleWindow? w) { if (w is null || _owner != w) return; _timer?.Stop(); Engine.Stop(); var f = _finished; _owner = null; _paused = false; f?.Invoke(false); }
    internal static bool Ticking => _timer?.IsEnabled == true;
}
