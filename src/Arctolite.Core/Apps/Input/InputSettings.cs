namespace Arctolite.Core.Apps.Input;

public enum KeyboardMode { Docked, Floating, Split }

/// <summary>Auto follows the shared Speech recognition choice (Accurate by default); numbers are saved: only append.</summary>
public enum DictationEngine { Auto, Vosk, Windows, Accurate }

/// <summary>Arctolite Edges' input settings (input.json): keyboard, dictation, text-field helper and handwriting.</summary>
public sealed class InputSettings
{
    public KeyboardSettings Keyboard { get; set; } = new();
    public DictationSettings Dictation { get; set; } = new();
    public TextFieldHelperSettings Helper { get; set; } = new();
    public HandwritingSettings Handwriting { get; set; } = new();
}

public sealed class KeyboardSettings
{
    public KeyboardMode Mode { get; set; } = KeyboardMode.Docked;
    /// <summary>Floating size, 0.6–1.5 of the normal size.</summary>
    public double FloatScale { get; set; } = 0.85;
    /// <summary>Where the floating keyboard was (physical pixels; NaN: centred at the bottom).</summary>
    public double FloatX { get; set; } = double.NaN;
    public double FloatY { get; set; } = double.NaN;
    /// <summary>Docked height as a share of the screen height.</summary>
    public double DockedHeight { get; set; } = 0.36;
    public bool Sounds { get; set; }
    /// <summary>"Open the keyboard when I tap a text field" (touch/pen taps only; see KeyboardAutoShow). Null: on.</summary>
    public bool? AutoShow { get; set; }
    /// <summary>
    /// 3.21.1: Arctolite's own keyboard is used (off by default). Off: every keyboard action (Edges' handles, Orbit,
    /// Assist, handwriting's Keyboard button) opens the Windows touch keyboard instead, and Windows decides when it
    /// opens by itself. On: ours, and Windows' own is kept from opening by itself and is closed when ours opens.
    /// </summary>
    public bool UseArctoliteKeyboard { get; set; }
    /// <summary>Stop Windows' own touch keyboard from opening by itself (we show ours instead).</summary>
    public bool ReplaceWindowsKeyboard { get; set; }
    /// <summary>What "EnableDesktopModeAutoInvoke" was before we changed it (to put it back).</summary>
    public int? SavedWindowsAutoInvoke { get; set; }
    public bool DoubleSpacePeriod { get; set; } = true;
    public bool AutoCapitalize { get; set; } = true;
    /// <summary>The letter layout ("" = the Windows input language).</summary>
    public string Layout { get; set; } = "";
    public List<string> RecentEmoji { get; set; } = new();
    public bool ClipboardRow { get; set; } = true;
}

public sealed class DictationSettings
{
    public DictationEngine Engine { get; set; } = DictationEngine.Auto;
    /// <summary>Stop after this many seconds without speech (0 = only when tapped).</summary>
    public int StopAfterSilenceSeconds { get; set; } = 4;
    public bool VoiceCommands { get; set; } = true;
    public bool CapitalizeSentences { get; set; } = true;
}

public sealed class TextFieldHelperSettings
{
    /// <summary>Null: on for touch PCs (see <see cref="InputDefaults.HelperOn"/>).</summary>
    public bool? Enabled { get; set; }
    public bool ShowMic { get; set; } = true;
    public bool ShowHandwriting { get; set; } = true;
    public bool HideWhileTyping { get; set; } = true;
    /// <summary>Also for password boxes (handwriting only; dictation never types into one).</summary>
    public bool InPasswordFields { get; set; }
}

public sealed class HandwritingSettings
{
    /// <summary>The recogniser's language name ("" = Windows' default recogniser).</summary>
    public string Recognizer { get; set; } = "";
    /// <summary>Insert the best guess this long after the pen lifts (0 = only when a candidate is tapped).</summary>
    public int AutoInsertMs { get; set; } = 1100;
    public bool SpaceAfterWord { get; set; } = true;
    public double InkThickness { get; set; } = 3.5;
}

/// <summary>Defaults that depend on the PC.</summary>
public static class InputDefaults
{
    /// <summary>
    /// The text-field chip and the auto-showing keyboard default to on only for PCs with a touchscreen (where there's
    /// often no keyboard to type with); on a desktop they'd just be in the way, so they start off there.
    /// </summary>
    /// 3.22.2: off by default everywhere (it follows focus across every app on the PC, and polls the focused field
    /// while one has focus): switch it on in Edges › Text-field helper. A choice already made is kept.
    public static bool HelperOn(bool? setting, bool touchPc) => setting ?? false;
}
