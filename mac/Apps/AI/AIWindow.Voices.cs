using Arctolite.Core.Speech;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

// The list of voices: the Mac's own, and the natural and HD ones to download (NaturalVoices).
internal sealed partial class AIWindow
{
    /// <summary>The voices of one language, the Mac's first. True when one was chosen.</summary>
    async Task<bool> PickVoice()
    {
        var all = await SpeechIO.System.ReadVoicesAsync(); var lang = SpeechNames.Mine.Split('-')[0]; bool every = false; Action? moved = null; string shape = ""; Action rebuild = () => { };
        void Moved() => moved?.Invoke(); NaturalVoices.Changed += Moved;
        try
        {
            await Sheets.Show<bool?>(done =>
            {
                var s = new DockPanel(); var head = SheetHost.Header("Voice", "Used for answers in its language. Answers in another language are read with the best voice here for that one."); DockPanel.SetDock(head, Dock.Top); s.Children.Add(head);
                var which = new GlassButton("sf:globe", SpeechNames.Tongue(lang)) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) }; AutomationProperties.SetName(which, "Language of the voices"); DockPanel.SetDock(which, Dock.Top); s.Children.Add(which);
                var more = new GlassButton("sf:gearshape", "Voices in System Settings…"); more.Click += () => Mac.OpenUrl(SpeechTrouble.Voices);
                var close = new GlassButton(null, "Done"); close.Click += () => done(null);
                var buttons = SheetHost.Buttons(more, close); DockPanel.SetDock(buttons, Dock.Bottom); s.Children.Add(buttons);
                var list = new StackPanel { Margin = new Thickness(2, 0, 12, 0) }; s.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(160, ActualHeight - 350), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
                var progress = new Dictionary<string, TextBlock>();

                void Title(string text, string note, GlassButton[] right, out TextBlock line)
                {
                    var t = Ui.Text(text, 13, Skin.SubText, FontWeights.SemiBold); t.Margin = new Thickness(4, 14, 0, 2); list.Children.Add(t);
                    var d = new DockPanel { Margin = new Thickness(4, 0, 0, 6) }; foreach (var b in right) { b.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); } line = Ui.Text(note, 12.5, Skin.SubText, wrap: true); line.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(line); list.Children.Add(d);
                }
                void Row(string name, string detail, string badge, bool on, Action pick, params GlassButton[] right)
                {
                    var g = new DockPanel { Margin = new Thickness(0, 0, 0, 4) }; foreach (var x in right) { x.Margin = new Thickness(6, 0, 0, 0); x.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(x, Dock.Right); g.Children.Add(x); }
                    var b = new GlassButton(null) { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 36, Padding = new Thickness(10, 5, 12, 5) }; b.SetRest(on ? Skin.AccentSoft : Brushes.Transparent);
                    var c = new DockPanel(); var tick = Ui.Icon(on ? Glyph.Check : "", 13, Skin.AccentText); tick.Width = 22; DockPanel.SetDock(tick, Dock.Left); c.Children.Add(tick);
                    if (badge.Length > 0) { var q = Ui.Text(badge, 12.5, Skin.AccentText, FontWeights.SemiBold); q.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(q, Dock.Right); c.Children.Add(q); }
                    var t = new StackPanel(); t.Children.Add(Ui.Text(name, 14, Skin.Text)); if (detail.Length > 0) t.Children.Add(Ui.Text(detail, 12, Skin.SubText, wrap: true)); c.Children.Add(t); b.Child = c;
                    AutomationProperties.SetName(b, name + (detail.Length > 0 ? ". " + detail : "") + (on ? ". Chosen" : "")); b.Click += pick; g.Children.Add(b); list.Children.Add(g);
                }
                GlassButton Hear(string name, Action play) { var b = SmallButton("sf:play.fill", null, "Hear " + name); b.Click += play; return b; }
                void Choose(string id) { Prefs.Voice = id; AIApp.SavePrefs(); done(true); }
                void Mine(MacVoice v) => Row(v.Name.Split(" (Premium")[0].Split(" (Enhanced")[0], v.Id == MacVoice.Own ? "The voice chosen in System Settings. That's where Siri's voices are." : SpeechNames.Language(v.Language), SpeechNames.Quality(v), v.Id == Prefs.Voice, () => Choose(v.Id), Hear(v.Name, () => _ = Sample(v)));
                async Task Get(string key, string name, string id, Func<Task<bool>> get)
                {
                    try { if (!await get()) return; all = await SpeechIO.System.ReadVoicesAsync(); if (id.Length > 0) { Prefs.Voice = id; AIApp.SavePrefs(); } Toast(name + (name.EndsWith('s') ? " are ready." : " is ready.")); rebuild(); }
                    catch (Exception e) when (e is System.Net.Http.HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException) { Log.Warn("Voice download: " + e.Message); Toast($"{name} couldn't be downloaded: {e.Message}"); }
                }
                async Task Remove(Func<Task> delete, string id)
                {
                    if (SpeechIO.Speaks && Voice.IsSpeaking) Voice.Stop(); try { await delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be deleted: " + e.Message); return; }
                    if (Prefs.Voice.StartsWith(id, StringComparison.Ordinal)) { Prefs.Voice = ""; AIApp.SavePrefs(); } all = await SpeechIO.System.ReadVoicesAsync(); rebuild();
                }
                async Task Recording(string url) { try { await ReadyToSpeak(); var b = await NaturalVoices.Sample(url); Voice.Play(b, "sample"); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or IOException) { Toast("The sample couldn't be fetched. Is this Mac online?"); } }
                GlassButton Small(string? glyph, string? text, string name, Action act, bool danger = false) { var b = SmallButton(glyph, text, name, danger); b.Click += act; return b; }
                string State() => lang + every + Prefs.Voice + NaturalVoices.HdHere + (NaturalVoices.Loading(NaturalVoices.HdKey) is not null) + string.Join(',', VoiceCatalog.ForLanguage(lang).Select(v => NaturalVoices.Has(v) ? "1" : NaturalVoices.Loading(v.Key) is not null ? "2" : "0"));

                void Fill()
                {
                    shape = State(); list.Children.Clear(); progress.Clear();
                    bool Speaks(MacVoice v) => v.Language.Split('-')[0].Equals(lang, StringComparison.OrdinalIgnoreCase); bool Good(MacVoice v) => !v.Id.Contains(".eloquence.", StringComparison.Ordinal) && !v.Id.Contains("speech.synthesis.voice", StringComparison.Ordinal);
                    Row("Automatic", "The best voice for each answer's language" + (Speaker.VoiceFor(SpeechIO.System, "") is { } best ? $". Now: {VoiceLabel(best)}" : ""), "", Prefs.Voice.Length == 0 || all.All(x => x.Id != Prefs.Voice), () => Choose(""), Hear("the automatic voice", () => _ = Sample(null)));

                    var mac = all.Where(v => !v.Natural && Speaks(v)).ToList(); Title("ON THIS MAC", mac.Count == 0 ? "macOS has no voice for this language yet." : "Apple's voices. More to download under Voices in System Settings.", [], out _);
                    foreach (var v in mac.Where(v => every || Good(v) || v.Id == Prefs.Voice).OrderByDescending(v => v.Id == MacVoice.Own).ThenByDescending(v => v.Quality).ThenByDescending(Good).ThenByDescending(v => v.Language == SpeechNames.Mine).ThenBy(v => v.Name, StringComparer.CurrentCulture)) Mine(v);
                    if (!every && mac.Count(v => !Good(v)) is > 0 and var old) { var rest = new GlassButton(null, $"Show {old} older voices") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) }; rest.Click += () => { every = true; Fill(); }; list.Children.Add(rest); }

                    if (KokoroCatalog.ForLanguage(lang).ToList() is { Count: > 0 } hd)
                    {
                        var heart = KokoroCatalog.Find("af_heart")!;
                        if (NaturalVoices.Loading(NaturalVoices.HdKey) is { } l) { Title("HD VOICES", Loaded(l), [Small(null, "Cancel", "Cancel the download", () => NaturalVoices.Cancel(NaturalVoices.HdKey))], out var line); progress[NaturalVoices.HdKey] = line; }
                        else if (!NaturalVoices.HdHere) Title("HD VOICES", $"The most human-sounding: {hd.Count} voices in one {Bytes(NaturalVoices.HdSize)} download. They need about 0.5 GB of memory while they speak. Kokoro, Apache 2.0.", [Small("sf:arrow.down.circle", "Get", "Download the HD voices", () => _ = Get(NaturalVoices.HdKey, "The HD voices", heart.Id, NaturalVoices.GetHd)), Hear("a sample of " + heart.Name, () => _ = Recording(KokoroCatalog.SampleUrl(heart)!))], out _);
                        else { Title("HD VOICES", "Kokoro, Apache 2.0. The grades are Kokoro's own; A is best.", [Small("sf:trash", null, "Delete the HD voices", () => _ = Remove(NaturalVoices.DeleteHd, VoiceOption.KokoroPrefix), danger: true)], out _); foreach (var k in hd) Row(k.Name + (KokoroCatalog.IsRecommended(k) ? " · Recommended" : ""), $"{k.Accent}, {k.Gender} · grade {k.Grade}", "HD", k.Id == Prefs.Voice, () => Choose(k.Id), Hear(k.Name, () => _ = Sample(new MacVoice(k.Id, k.Name, k.Tag, 4)))); }
                    }

                    var natural = VoiceCatalog.ForLanguage(lang).ToList(); Title("NATURAL VOICES", natural.Count == 0 ? "None for this language yet." : "Small and quick. The same ones as on Windows; some are for personal use only.", [], out _);
                    foreach (var v in natural.OrderByDescending(NaturalVoices.Has).ThenByDescending(VoiceCatalog.IsRecommended))
                    {
                        var id = VoiceOption.PiperId(v.Key); var name = v.Name + (VoiceCatalog.IsRecommended(v) ? " · Recommended" : "");
                        if (NaturalVoices.Loading(v.Key) is { } l) { Row(name, Loaded(l), "", false, () => { }, Small(null, "Cancel", "Cancel the download", () => NaturalVoices.Cancel(v.Key))); progress[v.Key] = (TextBlock)((StackPanel)((DockPanel)((GlassButton)((DockPanel)list.Children[^1]).Children[^1]).Child!).Children[^1]).Children[1]; }
                        else if (NaturalVoices.Has(v)) Row(name, v.Describe() + " · " + v.License, "Natural", id == Prefs.Voice, () => Choose(id), Small("sf:trash", null, "Delete " + v.Name, () => _ = Remove(() => NaturalVoices.Delete(v), id), danger: true), Hear(v.Name, () => _ = Sample(new MacVoice(id, v.Name, v.Tag, 3))));
                        else { void Load() => _ = Get(v.Key, v.Name, id, () => NaturalVoices.Get(v)); Row(name, v.Describe() + " · " + v.License, Bytes(NaturalVoices.SizeOf(v)), false, Load, Small("sf:arrow.down.circle", "Get", "Download " + v.Name, Load), Hear("a sample of " + v.Name, () => _ = Recording(VoiceCatalog.SampleUrl(v)))); }
                    }
                    var thanks = Ui.Text("The HD voices are Kokoro-82M (Apache 2.0), the natural ones are Piper's, each with the licence shown. sherpa-onnx (Apache 2.0) speaks them, with eSpeak NG (GPL 3) for the pronunciation. All of it is downloaded with the first voice and stays on this Mac.", 11.5, Skin.SubText, wrap: true); thanks.Margin = new Thickness(4, 16, 4, 4); list.Children.Add(thanks);
                }
                static string Loaded(NaturalVoices.Download d) => $"Downloading… {d.Part * 100:0} %. You can close this and go on working.";
                rebuild = Fill; moved = () => { if (State() != shape) { Fill(); return; } foreach (var (k, line) in progress) if (NaturalVoices.Loading(k) is { } d) line.Text = Loaded(d); };
                which.Click += async () =>
                {
                    var tongues = VoiceCatalog.LanguageCodes.Concat(all.Select(v => v.Language.Split('-')[0])).Distinct().OrderBy(SpeechNames.Tongue, StringComparer.CurrentCulture).ToList();
                    int i = await Sheets.Pick("Language of the voices", tongues.Select(t => (t == lang ? Glyph.Check : "", SpeechNames.Tongue(t))).ToList()); if (i < 0) return; lang = tongues[i]; every = false; which.Text = SpeechNames.Tongue(lang); AutomationProperties.SetName(which, "Language of the voices"); Fill();
                };
                Fill(); return s;
            }, 620);
            if (SpeechIO.Speaks && Voice.Owner is "sample") Voice.Stop();
            return true;
        }
        finally { NaturalVoices.Changed -= Moved; }
    }
}
