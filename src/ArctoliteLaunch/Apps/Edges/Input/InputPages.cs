using Arctolite.Core.Speech;
using System.Windows;
using System.Windows.Controls;
using Arctolite.Core.Apps.Input;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>A simple settings page: sections, rows with a title, a description and a control.</summary>
internal sealed class SettingsPageBuilder
{
    public readonly StackPanel Root = new() { Margin = new Thickness(4, 0, 4, 24) };

    public void Section(string title)
    {
        var t = Ui.Text(title, 13, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(2, Root.Children.Count == 0 ? 0 : 18, 0, 6);
        Root.Children.Add(t);
    }

    public void Info(string text)
    {
        var t = Ui.Text(text, 13, Theme.SubText, wrap: true);
        t.Margin = new Thickness(2, 2, 0, 8);
        Root.Children.Add(t);
    }

    FrameworkElement Row(string title, string? desc, FrameworkElement control, bool stacked = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0) };
        texts.Children.Add(Ui.Text(title, 15, Theme.Text, FontWeights.SemiBold));
        if (desc is not null) texts.Children.Add(Ui.Text(desc, 13, Theme.SubText, wrap: true));
        if (stacked)
        {
            var sp = new StackPanel();
            sp.Children.Add(texts);
            control.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(control);
            Root.Children.Add(sp);
            return sp;
        }
        DockPanel.SetDock(control, Dock.Right);
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(control);
        row.Children.Add(texts);
        Root.Children.Add(row);
        return row;
    }

    public void Toggle(string title, string? desc, bool value, Action<bool> set)
    {
        var t = new ToggleSwitch(value);
        System.Windows.Automation.AutomationProperties.SetName(t, title);
        t.Toggled += set;
        Row(title, desc, t);
    }

    public void Choice<T>(string title, string? desc, (T Value, string Text)[] options, T value, Action<T> set)
    {
        int sel = Math.Max(0, Array.FindIndex(options, o => EqualityComparer<T>.Default.Equals(o.Value, value)));
        var chips = new ChoiceChips(options.Select(o => o.Text).ToList(), sel);
        chips.SelectionChanged += i => set(options[i].Value);
        Row(title, desc, chips, stacked: true);
    }

    public void Slider(string title, string? desc, double min, double max, double value, double step, Func<double, string> label, Action<double> set)
    {
        var sp = new DockPanel();
        var l = Ui.Text(label(value), 13, Theme.SubText);
        l.Width = 70;
        l.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(l, Dock.Right);
        sp.Children.Add(l);
        var s = new GlassSlider(min, max, value, step);
        s.ValueChanged += v => l.Text = label(v);
        s.Committed += set;
        sp.Children.Add(s);
        Row(title, desc, sp, stacked: true);
    }

    public void Button(string title, string? desc, string button, Action act)
    {
        var b = new GlassButton(null, button);
        b.Click += act;
        Row(title, desc, b);
    }
}

/// <summary>The input features' pages in the Arctolite Edges hub.</summary>
internal static class InputPages
{
    static void Set(Action<InputSettings> a) => InputStore.Update(a);

    public static FrameworkElement Keyboard()
    {
        var p = new SettingsPageBuilder();
        var k = InputStore.S.Keyboard;
        p.Section("Keyboard");
        // 3.21.1: off by default; every keyboard action opens Windows' touch keyboard until this is on.
        p.Toggle("Use Arctolite's keyboard", "Off: the keyboard buttons and gestures (Edges' handles, Orbit, Assist, handwriting) open the Windows touch keyboard, and Windows decides when it opens by itself. On: Arctolite's keyboard opens instead, comes before Windows' own (which is closed when ours opens), and Windows' own stops opening by itself.",
            k.UseArctoliteKeyboard, v =>
            {
                Set(s => s.Keyboard.UseArctoliteKeyboard = v);
                WindowsTouchKeyboard.Replace(v); // ours on: Windows' own stops opening by itself; off: its setting comes back
                if (!v) KeyboardWindow.HideOwn();
            });
        p.Button("Try it", "Shows the keyboard now. It types into whatever app you were using and never takes focus from it.", "Show keyboard", () => KeyboardWindow.ShowKeyboard(FocusTracker.Instance.Current));
        p.Choice("Position", "Docked across the bottom, floating anywhere (drag its top bar, resize from the corner), or split in two halves for typing with your thumbs.",
            new[] { (KeyboardMode.Docked, "Docked"), (KeyboardMode.Floating, "Floating"), (KeyboardMode.Split, "Split") }, k.Mode, v => Set(s => s.Keyboard.Mode = v));
        p.Slider("Docked height", null, 0.25, 0.5, k.DockedHeight, 0.01, v => $"{v * 100:0}%", v => Set(s => s.Keyboard.DockedHeight = v));
        var layouts = new List<(string, string)> { ("", "Windows input language") };
        layouts.AddRange(KeyboardLayouts.LetterLayouts.Select(l => (l.Id, l.Name)));
        p.Choice("Letters", "Keys type characters directly, so any layout works in any app.", layouts.ToArray(), k.Layout, v => Set(s => s.Keyboard.Layout = v));

        p.Section("Typing");
        p.Toggle("Open the keyboard when I tap a text field", "Opens when you tap a text field with your finger or a pen, never when an app puts the cursor in a field by itself, or when you click or press Tab. If it opened by itself, it closes again when you leave the field, press Enter in a search or one-line box, or type on a hardware keyboard. A keyboard you opened yourself stays until you close it."
            + (InputNative.HasTouchOrPen ? "" : " (This PC has no touchscreen or pen, so it won't open by itself here.)"),
            InputStore.AutoKeyboardOn, v => Set(s => s.Keyboard.AutoShow = v));
        p.Toggle("Capitalize sentences", null, k.AutoCapitalize, v => Set(s => s.Keyboard.AutoCapitalize = v));
        p.Toggle("Double-space for a period", "Two quick spaces after a word type \". \".", k.DoubleSpacePeriod, v => Set(s => s.Keyboard.DoubleSpacePeriod = v));
        p.Toggle("Key sounds", null, k.Sounds, v => Set(s => s.Keyboard.Sounds = v));
        p.Toggle("Clipboard row", "Shows what you copied recently above the keys; tap to paste. Kept in memory only, and copies that password managers mark as private are skipped.",
            k.ClipboardRow, v => Set(s => s.Keyboard.ClipboardRow = v));
        p.Info("Tips: tap ⇧ for one capital and double-tap it for caps lock. Hold a letter for accents and slide to one. Swipe down on a key for the small character on it. Drag on the space bar to move the cursor (hold ⇧ too to select). Ctrl, Alt and ⊞ work like Shift: tap, then the key.");
        return p.Root;
    }

    public static FrameworkElement Dictation()
    {
        var p = new SettingsPageBuilder();
        var d = InputStore.S.Dictation;
        p.Section("Dictation");
        p.Button("Try it", "Starts listening; what you say is typed into the field you're in. Tap the pill to stop.", "Dictate", () => _ = DictationController.Toggle());
        var engines = new List<(DictationEngine, string)> { (DictationEngine.Auto, "Automatic (" + SpeechPlanner.Label(SpeechRecognition.Effective) + ", shared with every app)") };
        if (SpeechAssets.AccurateSupported) engines.Add((DictationEngine.Accurate, "Accurate (" + SpeechRecognition.Model.Name + ")"));
        if (SpeechAssets.VoskSupported) engines.Add((DictationEngine.Vosk, "Fast (Vosk)"));
        engines.Add((DictationEngine.Windows, "Windows speech"));
        p.Choice("Speech recognition", SpeechRecognition.Explain + " Automatic uses the choice in Arctolite AI's speech settings.",
            engines.ToArray(), d.Engine, v => Set(s => s.Dictation.Engine = v));
        p.Choice("Stop after silence", null, new[] { (2, "2 s"), (4, "4 s"), (8, "8 s"), (0, "Only when I tap") }, d.StopAfterSilenceSeconds, v => Set(s => s.Dictation.StopAfterSilenceSeconds = v));
        p.Toggle("Voice commands", "Say “comma”, “period”, “question mark”, “new line”, “new paragraph”, “open quote” / “close quote”, “delete that”, “backspace”, “press enter” or “stop listening”. Say “literal” first to type the word itself.",
            d.VoiceCommands, v => Set(s => s.Dictation.VoiceCommands = v));
        p.Toggle("Capitalize sentences", null, d.CapitalizeSentences, v => Set(s => s.Dictation.CapitalizeSentences = v));
        p.Info("Dictation never types into password boxes.");
        return p.Root;
    }

    public static FrameworkElement Helper()
    {
        var p = new SettingsPageBuilder();
        var h = InputStore.S.Helper;
        p.Section("Text-field helper");
        p.Toggle("Show beside text fields", $"A small chip next to the text field you're in, in any app or web page (YouTube's search box too): 🎤 dictates into it, ✍ opens handwriting. {(InputNative.IsTouchPc ? "On by default because this PC has a touchscreen." : "Off by default on PCs without a touchscreen, where you'd usually type.")}",
            InputStore.HelperOn, v => Set(s => s.Helper.Enabled = v));
        p.Toggle("Microphone button", null, h.ShowMic, v => Set(s => s.Helper.ShowMic = v));
        p.Toggle("Handwriting button", null, h.ShowHandwriting, v => Set(s => s.Helper.ShowHandwriting = v));
        p.Toggle("Hide while typing on a keyboard", "Comes back when you go to another field.", h.HideWhileTyping, v => Set(s => s.Helper.HideWhileTyping = v));
        p.Toggle("In password boxes too", "Handwriting only; dictation never types passwords.", h.InPasswordFields, v => Set(s => s.Helper.InPasswordFields = v));
        p.Info("It finds text fields with Windows' accessibility interface (UI Automation). Apps that don't report their text fields there won't get the chip; the keyboard and the dictation action still work in them.");
        return p.Root;
    }

    public static FrameworkElement Handwriting()
    {
        var p = new SettingsPageBuilder();
        var h = InputStore.S.Handwriting;
        p.Section("Handwriting");
        p.Button("Try it", "Opens the writing pad. What you write is typed into the field you're in.", "Open pad", () => HandwritingWindow.ShowPad(FocusTracker.Instance.Current));
        var names = HandwritingWindow.RecognizerNames();
        var opts = new List<(string, string)> { ("", "Windows default") };
        opts.AddRange(names.Select(n => (n, n)));
        p.Choice("Language", names.Count == 0 ? "No handwriting languages found. Add one in Windows Settings › Time & language › Language › your language › Language options › Handwriting." : "Recognised on this PC by Windows; nothing is sent anywhere.",
            opts.ToArray(), h.Recognizer, v => Set(s => s.Handwriting.Recognizer = v));
        p.Choice("Insert", null, new[] { (700, "Quickly"), (1100, "After a pause"), (2000, "After a long pause"), (0, "When I tap a word") }, h.AutoInsertMs, v => Set(s => s.Handwriting.AutoInsertMs = v));
        p.Toggle("Add a space after each word", null, h.SpaceAfterWord, v => Set(s => s.Handwriting.SpaceAfterWord = v));
        p.Slider("Ink thickness", null, 1.5, 8, h.InkThickness, 0.5, v => $"{v:0.0}", v => Set(s => s.Handwriting.InkThickness = v));
        p.Info("Gestures: scratch out written words to erase them (on an empty pad it deletes the last word typed); draw a line to the right for a space, to the left to delete; draw ↵ (down, then left) for Enter.");
        return p.Root;
    }
}
