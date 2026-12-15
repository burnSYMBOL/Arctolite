using System.Windows;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Settings › Privacy: the app-lock PIN, Windows Hello, locked apps and hidden apps.</summary>
public sealed partial class SettingsPanel
{
    void Privacy()
    {
        var p = S.Privacy;
        var lk = _host.Lock;
        Section("Microphone");
        Toggle("Microphone", $"Off: no {Brand.Name} app uses the microphone — Arctolite AI's voice chat and dictation, the AI island, Arctolite Center, Translate's conversations, Voice Memos, Edges' dictation and video sound in Camera. Each says \u201cMicrophone is off in Settings\u201d instead.",
            () => S.General.MicrophoneEnabled, v => S.General.MicrophoneEnabled = v);
        Section("App lock");
        Info("Lock an app (touch and hold it › Lock app…) and it asks for Windows Hello — your face, fingerprint or Windows PIN — or your app-lock PIN before it opens. Hidden apps stay off Home and out of search.");
        if (lk.HasPin)
        {
            Button("App-lock PIN", "Set. Only a salted hash is kept, never the PIN itself.", Glyph.Edit, "Change…", async () => { if (await lk.SetPinAsync()) Refresh(); });
            Button("Remove the PIN", "Locked apps then need Windows Hello.", Glyph.Delete, "Remove…", async () => { if (await lk.RemovePinAsync()) { _host.Toast("PIN removed"); Refresh(); } }, danger: true);
        }
        else Button("App-lock PIN", "4 to 8 digits. Used when Windows Hello isn't available, or when you cancel it.", Glyph.Lock, "Set PIN…", async () => { if (await lk.SetPinAsync()) Refresh(); });
        var helloRow = new ToggleSwitch(p.UseWindowsHello);
        helloRow.Toggled += v => { p.UseWindowsHello = v; Changed(); };
        var hello = Row("Use Windows Hello", "Checking whether this PC has Windows Hello…", helloRow);
        _ = DescribeHello(hello);
        Toggle("Hidden apps need unlocking", "Seeing the list of hidden apps (here and in the App Library) asks for Windows Hello or your PIN.", () => p.HiddenNeedsUnlock, v => p.HiddenNeedsUnlock = v);

        var lib = _host.Vm.Library;
        var locked = p.LockedApps.Where(id => lib.Get(id) is not null).ToList();
        Section($"Locked apps ({locked.Count})");
        if (locked.Count == 0) Info("No locked apps.");
        foreach (var id in locked)
        {
            var b = new GlassButton(Glyph.Lock, "Remove lock", glyphSize: 14);
            var appId = id;
            b.Click += async () =>
            {
                if (!await lk.UnlockAsync("Remove the lock from " + lib.DisplayName(appId))) return;
                p.LockedApps.RemoveAll(x => string.Equals(x, appId, StringComparison.OrdinalIgnoreCase));
                Changed();
                Refresh();
            };
            Row(lib.DisplayName(appId), null, b);
        }
        HiddenApps();
    }

    /// <summary>The second line of the Windows Hello row says whether this PC has it.</summary>
    async Task DescribeHello(FrameworkElement row)
    {
        bool has = await _host.Lock.HelloAvailableAsync();
        var texts = TextsIn(row).ToList();
        if (texts.Count >= 2) texts[1].Text = has
            ? "Face, fingerprint or the Windows PIN, asked first. Cancel it to use your app-lock PIN instead."
            : "Not set up on this PC (Windows Settings › Accounts › Sign-in options). Your app-lock PIN is used.";
    }

    static IEnumerable<System.Windows.Controls.TextBlock> TextsIn(DependencyObject d)
    {
        foreach (var c in LogicalTreeHelper.GetChildren(d).OfType<DependencyObject>())
        {
            if (c is System.Windows.Controls.TextBlock t) yield return t;
            foreach (var x in TextsIn(c)) yield return x;
        }
    }

    /// <summary>Hidden apps, behind Windows Hello or the PIN when that's switched on.</summary>
    void HiddenApps()
    {
        var lib = _host.Vm.Library;
        var hidden = _host.Vm.Data.User.Apps.Where(kv => kv.Value.Hidden && lib.Get(kv.Key) is not null).Select(kv => kv.Key).ToList();
        Section($"Hidden apps ({hidden.Count})");
        if (hidden.Count == 0) { Info("Apps you hide from the home screen and search appear here."); return; }
        if (S.Privacy.HiddenNeedsUnlock && !_host.Lock.HiddenUnlocked)
        {
            Button("Hidden apps are locked", "Unlock with Windows Hello or your PIN to see them.", Glyph.Lock, "Show…", async () => { if (await _host.Lock.UnlockHiddenAsync()) Refresh(); });
            return;
        }
        foreach (var id in hidden)
        {
            var b = new GlassButton(Glyph.View, "Unhide", glyphSize: 14);
            var appId = id;
            b.Click += () => { _host.Vm.Unhide(appId); Refresh(); };
            Row(lib.DisplayName(appId), null, b);
        }
    }
}
