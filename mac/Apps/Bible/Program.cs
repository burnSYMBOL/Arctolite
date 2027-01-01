using Arctolite.Core.Apps.Bible;
using Arctolite.UI.Apps.Bible;
using Avalonia.Controls;

namespace Arctolite;

static class Program
{
    static BibleWindow? _w; static string? _passage;
    internal static Window Window()
    {
        _w = new BibleWindow(BibleApp.Settings.Tab); if (BibleReference.Parse(_passage) is { } r) _w.GoTo(r); return _w;
    }
    static void Menus(NativeMenu bar)
    {
        var go = new NativeMenu(); void Add(string text, Key key, KeyModifiers mods, Action<BibleWindow> act) { var i = new NativeMenuItem(text) { Gesture = new KeyGesture(key, mods) }; i.Click += (_, _) => { if (_w is not null) act(_w); }; go.Items.Add(i); }
        Add("Go to Passage…", Key.G, KeyModifiers.Meta, w => w.AskPassage()); Add("Search", Key.F, KeyModifiers.Meta, w => w.SelectTab(3)); go.Items.Add(new NativeMenuItemSeparator());
        Add("Back", Key.OemOpenBrackets, KeyModifiers.Meta, w => w.History(-1)); Add("Forward", Key.OemCloseBrackets, KeyModifiers.Meta, w => w.History(1)); go.Items.Add(new NativeMenuItemSeparator()); Add("Print…", Key.P, KeyModifiers.Meta, w => w.AskPrint()); bar.Items.Add(new NativeMenuItem("Go") { Menu = go });
    }
    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, _ => SelfTest.Run()) is { } code) return code;
        _passage = args.FirstOrDefault(a => !a.StartsWith('-') && !File.Exists(a)); MacApp.Settings = () => _w?.ShowSettings(); MacApp.Menus = Menus; return MacApp.Run("bible", args, Window, f => _w?.OpenFiles(f));
    }
}

/// <summary>Checks the packaged (trimmed) program without a window: settings and library survive writing and reading, a text can be made, read and searched. Needs an empty folder.</summary>
static class SelfTest
{
    public static int Run()
    {
        BibleApp.Settings.Voices["en"] = "a voice"; BibleApp.Settings.DailyVerse = new TimeOnly(7, 30); BibleApp.Save(); BibleApp.Library.SetHighlight([(43, 3, 16)], "#FFD60A"); BibleApp.Library.Plans.Add(new PlanProgress { PlanId = "nt-90", Start = new DateOnly(2026, 1, 1), Done = [1, 2], Reminder = new TimeOnly(8, 0) }); BibleApp.SaveLibrary();
        var s = Arctolite.Services.AppHost.Load<BibleSettings>(BibleApp.Info); var l = Arctolite.Services.AppHost.Load<BibleLibrary>(BibleApp.Info, "library.json"); bool files = s.Voices["en"] == "a voice" && s.DailyVerse == new TimeOnly(7, 30) && l.Highlights.Count == 1 && l.Plans[0] is { Done.Count: 2, Reminder.Hour: 8 };
        Directory.CreateDirectory(BibleApp.TextsDir); var p = Path.Combine(BibleApp.TextsDir, "kjv.bible.db"); BibleText.Create(p, [new ImportedVerse(43, 11, 35, "Jesus wept.", "", true)], new Dictionary<string, string> { ["id"] = "kjv" }); using var t = BibleText.Open(p); bool text = t.Chapter(43, 11).Count == 1 && t.Search("wept").Total == 1;
        BibleApp.Extras.Prayers.Add(new Prayer { Text = "x" }); BibleApp.SaveExtras(true); var ex = Arctolite.Services.AppHost.Load<BibleExtras>(BibleApp.Info, "extras.json"); BuiltIn.Write(BibleApp.TextsDir); using var inside = BibleText.Open(Path.Combine(BibleApp.TextsDir, "web.bible.db")); text &= inside.VerseCount == 31098 && inside.HasFootnotes && CrossReferences.For(43, 3, 16).Count > 5 && ex.Prayers.Count == 1;
        bool voices = Speech.Voices.Count > 0, system = EsvKey.Ready; Console.WriteLine($"files {files}, text {text}, voices {Speech.Voices.Count} (English: {Speech.VoiceFor("en")?.Name}), system {system}"); return files && text && voices && system ? 0 : 1;
    }
}
