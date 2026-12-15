using System.Windows.Forms;
using Windows.Media.SpeechRecognition;

namespace Arctolite.Services;

/// <summary>Optional notification-area icon with the launcher's quick actions.</summary>
public sealed class TrayService : IDisposable
{
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _pause;
    readonly ToolStripMenuItem _startup;

    public event Action? OpenLauncher;
    public event Action? OpenSettings;
    public event Action? OpenGlassCenter;
    public event Action? OpenFiles;
    public event Action? OpenPlayer;
    public event Action? OpenPhotos;
    public event Action? OpenBrowser;
    public event Action? Refresh;
    public event Action<bool>? PauseChanged;
    public event Action<bool>? StartupChanged;
    public event Action? Restart;
    public event Action? Exit;

    public TrayService()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false, Font = new System.Drawing.Font("Segoe UI", 10f) };
        menu.Items.Add($"Open {Brand.Name}", null, (_, _) => OpenLauncher?.Invoke()).Font = new System.Drawing.Font("Segoe UI", 10f, System.Drawing.FontStyle.Bold);
        menu.Items.Add("Arctolite Center", null, (_, _) => OpenGlassCenter?.Invoke());
        if (Brand.HasCompanions)
        {
            menu.Items.Add("Arctolite Files", null, (_, _) => OpenFiles?.Invoke());
            menu.Items.Add("Arctolite Player", null, (_, _) => OpenPlayer?.Invoke());
            menu.Items.Add("Arctolite Photos", null, (_, _) => OpenPhotos?.Invoke());
            menu.Items.Add("Arctolite Browser", null, (_, _) => OpenBrowser?.Invoke());
        }
        menu.Items.Add("Settings", null, (_, _) => OpenSettings?.Invoke());
        menu.Items.Add("Refresh app library", null, (_, _) => Refresh?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        _pause = new ToolStripMenuItem("Pause shortcuts and gestures") { CheckOnClick = true };
        _pause.CheckedChanged += (_, _) => PauseChanged?.Invoke(_pause.Checked);
        menu.Items.Add(_pause);
        _startup = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
        _startup.CheckedChanged += (_, _) => StartupChanged?.Invoke(_startup.Checked);
        menu.Items.Add(_startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Restart {Brand.Name}", null, (_, _) => Restart?.Invoke());
        menu.Items.Add("Exit", null, (_, _) => Exit?.Invoke());

        System.Drawing.Icon? appIcon = null;
        try { appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Storage.ExePath); } catch { }
        _icon = new NotifyIcon
        {
            Icon = appIcon ?? System.Drawing.SystemIcons.Application,
            Text = $"{Brand.Name}",
            ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenLauncher?.Invoke(); };
    }

    public bool Visible { get => _icon.Visible; set => _icon.Visible = value; }

    /// <summary>Updates check marks without raising the change events.</summary>
    public void Sync(bool paused, bool startup)
    {
        SetSilently(_pause, paused, () => PauseChanged);
        SetSilently(_startup, startup, () => StartupChanged);
    }

    void SetSilently(ToolStripMenuItem item, bool value, Func<Action<bool>?> _)
    {
        if (item.Checked == value) return;
        var p = PauseChanged; var s = StartupChanged;
        PauseChanged = null; StartupChanged = null;
        item.Checked = value;
        PauseChanged = p; StartupChanged = s;
    }

    public void ShowBalloon(string title, string text)
    {
        if (!_icon.Visible) return;
        _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}

/// <summary>Optional voice search using Windows speech recognition (needs a microphone and "Online speech recognition" enabled).</summary>
public static class VoiceSearch
{
    public static async Task<(string? text, string? error)> ListenAsync()
    {
        if (!Arctolite.Core.Settings.MicrophoneGate.Enabled) return (null, Arctolite.Core.Settings.MicrophoneGate.OffDetail);
        try
        {
            using var rec = new SpeechRecognizer();
            rec.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.WebSearch, "apps"));
            rec.Timeouts.InitialSilenceTimeout = TimeSpan.FromSeconds(5);
            rec.Timeouts.EndSilenceTimeout = TimeSpan.FromSeconds(1);
            var compiled = await rec.CompileConstraintsAsync();
            if (compiled.Status != SpeechRecognitionResultStatus.Success)
                return (null, "Voice search isn't available. Turn on Online speech recognition in Windows Settings › Privacy & security › Speech.");
            var result = await rec.RecognizeAsync();
            if (result.Status != SpeechRecognitionResultStatus.Success || string.IsNullOrWhiteSpace(result.Text))
                return (null, "I didn't catch that. Try again.");
            return (result.Text.Trim().TrimEnd('.'), null);
        }
        catch (Exception ex) when ((uint)ex.HResult == 0x80045509)
        {
            return (null, "Voice search needs Online speech recognition. Turn it on in Windows Settings › Privacy & security › Speech.");
        }
        catch (UnauthorizedAccessException)
        {
            return (null, "Microphone access is turned off for desktop apps in Windows Settings › Privacy & security › Microphone.");
        }
        catch (Exception ex)
        {
            return (null, "Voice search failed: " + ex.Message);
        }
    }
}
