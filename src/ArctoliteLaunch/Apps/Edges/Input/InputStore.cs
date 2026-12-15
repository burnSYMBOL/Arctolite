using Arctolite.Core.Apps.Input;
using Arctolite.Core.Persistence;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges.Input;

/// <summary>The input settings (input.json in the data folder), loaded once and saved on every change.</summary>
internal static class InputStore
{
    static readonly JsonStore<InputSettings> Store = new(Path.Combine(Storage.DataDir, "input.json"));
    static InputSettings? _s;

    public static InputSettings S => _s ??= Load();

    /// <summary>Raised (UI thread) after a setting changed.</summary>
    public static event Action? Changed;

    static InputSettings Load()
    {
        try { return Store.Load().Value; }
        catch (Exception ex) { Log.Warn("Input settings: " + ex.Message); return new InputSettings(); }
    }

    public static void Save()
    {
        try { Store.Save(S); } catch (Exception ex) { Log.Warn("Input settings save: " + ex.Message); }
        Changed?.Invoke();
    }

    public static void Update(Action<InputSettings> change) { change(S); Save(); }

    /// <summary>Saves without telling anyone (remembered places and recents, which change nothing on screen).</summary>
    public static void SaveQuietly()
    {
        try { Store.Save(S); } catch (Exception ex) { Log.Warn("Input settings save: " + ex.Message); }
    }

    public static bool HelperOn => InputDefaults.HelperOn(S.Helper.Enabled, InputNative.IsTouchPc);
    /// <summary>"Open the keyboard when I tap a text field": on unless turned off (it only reacts to touch and pen).</summary>
    public static bool AutoKeyboardOn => S.Keyboard.UseArctoliteKeyboard && (S.Keyboard.AutoShow ?? true);

    /// <summary>3.21.1: Arctolite's keyboard is in use (otherwise Windows' touch keyboard is).</summary>
    public static bool OwnKeyboard => S.Keyboard.UseArctoliteKeyboard;
}
