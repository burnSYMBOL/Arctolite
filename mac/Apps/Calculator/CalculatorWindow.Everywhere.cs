using System.Globalization;
using Arctolite.Core.Apps.Calculator;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calculator;

/// <summary>1.2: the constants of nature, and the calculator from any other app: a shortcut, an icon in the menu bar.</summary>
public sealed partial class CalculatorWindow
{
    // ───────── constants ─────────

    /// <summary>All of them with a search; a click puts one where you are (and copies it where a number can't be put).</summary>
    void ShowConstants() => _ = Sheets.Show<bool?>(done =>
    {
        var s = new StackPanel(); bool puts = _s.Page is CalcPage.Keys or CalcPage.Rpn or CalcPage.Notepad; s.Children.Add(SheetHost.Header("Constants", (puts ? "Click one to use it in your sum." : "Click one to copy it.") + " In SI units, from CODATA 2022."));
        var find = new GlassTextBox("Search by name or sign") { Margin = new Thickness(0, 0, 0, 8) }; AutomationProperties.SetName(find.Box, "Search the constants"); s.Children.Add(find); var list = new StackPanel(); IReadOnlyList<PhysicalConstant> found = [];
        void Take(PhysicalConstant c) { done(true); PutConstant(c); }
        void Fill()
        {
            list.Children.Clear(); found = PhysicalConstants.Find(find.Text); string group = ""; if (found.Count == 0) list.Children.Add(Ui.Text("No constant is called that.", 14, Skin.SubText));
            foreach (var c in found)
            {
                if (c.Group != group && find.Text.Trim().Length == 0) { group = c.Group; list.Children.Add(SettingsCaption(group)); }
                var row = new DockPanel(); var sign = Ui.Text(c.Symbol, 16, Skin.AccentInk, FontWeight.SemiBold); sign.Width = 48; sign.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(sign, Dock.Left); row.Children.Add(sign);
                var two = new StackPanel(); two.Children.Add(Ui.Text(c.Name, 14, Skin.Text)); two.Children.Add(Ui.Text((c.Written.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator) + " " + c.Unit).TrimEnd() + (c.Exact ? "" : "   (measured)"), 12.5, Skin.SubText)); row.Children.Add(two);
                var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6, 6, 6, 6), MinHeight = 46, CornerRadius = new CornerRadius(10) }; AutomationProperties.SetName(b, c.Name); b.Click += (_, _) => Take(c); list.Children.Add(b);
            }
        }
        find.Box.TextChanged += (_, _) => Fill(); find.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && found.Count > 0 && find.Text.Trim().Length > 0) { e.Handled = true; Take(found[0]); } }; Fill();
        s.Children.Add(new ScrollViewer { Content = list, Height = 380 }); var ok = new GlassButton(null, "Done"); ok.Click += () => done(null); s.Children.Add(SheetHost.Buttons(ok)); find.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => find.Box.Focus(), DispatcherPriority.Input); return s;
    }, 480);

    void PutConstant(PhysicalConstant c)
    {
        var text = CalcFormat.Format(c.Number, 16, false);
        if (_s.Page == CalcPage.Notepad && _view is NotepadView n) n.Put(text); else if (_s.Page == CalcPage.Rpn && _view is not null) _view.Paste(text);
        else if (_s.Page != CalcPage.Keys) { CopyText(text, $"{c.Name} copied"); return; } else if (_editing is { } b) { b.SelectedText = text; b.Focus(); return; } else ToKeys(c.Number);
        Toast(c.Name + (c.Unit.Length > 0 ? ", in " + c.Unit : ""));
    }

    // ───────── from any app ─────────

    string? _keysNow;
    /// <summary>Why the shortcut doesn't work now; null: it does, or it's off.</summary>
    string? _keysTrouble;
    KeyCombo QuickCombo => new(_s.QuickKey, _s.QuickMods); string QuickLabel => QuickKeys.Label(QuickCombo, _s.QuickKeyName);

    void WireEverywhere() { Linger.Wire(this, () => _s.MenuBar, ShowStatus, () => { _view?.Leave(); Save(); }); TakeKeys(); ShowStatus(); }
    void TakeKeys(bool again = false)
    {
        var want = _s.QuickSum ? QuickLabel : null; if (want == _keysNow && !again) return; _keysNow = want; _keysTrouble = null;
        if (want is null) QuickKeys.Release(); else if (!QuickKeys.Take(QuickCombo, () => { if (!QuickBar.Dismiss()) QuickSum(); })) _keysTrouble = $"{want} is taken by another app. Choose other keys.";
    }
    /// <summary>The icon in the menu bar: a quick sum, and the last answers to copy.</summary>
    void ShowStatus()
    {
        if (!_s.MenuBar) { if (StatusItem.Shown) StatusItem.Remove(); return; } var items = new List<BarItem> { new("Quick Sum…" + (_s.QuickSum && _keysTrouble is null ? "   " + QuickLabel : ""), QuickSum) };
        if (_history.Count > 0) { items.Add(new("-")); items.Add(new("Click an answer to copy it")); foreach (var h in _history.Take(6)) { var a = h.Shown ?? (CalcValue.TryParseInvariant(h.Result) is { } v ? CalcFormat.Format(v, 16, false) : h.Result); var sum = h.Expression.TrimEnd('=', ' '); items.Add(new((sum.Length > 32 ? sum[..31] + "…" : sum) + " = " + a, () => _ = Ui.Copy(this, a))); } }
        items.Add(new("-")); items.Add(new("Open Calculator", Linger.Show)); StatusItem.Set("plus.forwardslash.minus", null, items);
    }
    /// <summary>What a line comes to, as it's shown and as it's copied; or why not.</summary>
    (string Shown, string Copied, CalcValue? N)? Answer(string line, out string? why)
    {
        var t = line.Trim().TrimEnd('=', ' '); var c = new NoteContext { Rates = _rates, Radians = _brain.Radians }; var v = NoteMath.Calculate(t, c, out why); if (v is null && SpokenSum.ToSum(t) is { Length: > 0 } said && said != t) v = NoteMath.Calculate(said, c, out why);
        if (v is null) return null; if (v.IsPlain) return (Show(v.N), CalcFormat.Format(v.N, 16, false), v.N); var s = NoteFormat.Text(v, _s.Places, _s.Separators); return (s, s, null);
    }
    /// <summary>A bar over whatever is in front: the answer shows while you type, Return copies it.</summary>
    void QuickSum() => QuickBar.Open(_s.Look, "plus.forwardslash.minus", "12 × 3, 20% off $80, 5 miles in km", t => Answer(t, out var why) is { } a ? "= " + a.Shown : why, t =>
    {
        if (Answer(t, out _) is not { } a) return null; _ = Ui.Copy(QuickBar.Now ?? (Window)this, a.Copied); Remember(Pretty(t.TrimEnd('=', ' ')), a.N, a.N is null ? a.Shown : null); return a.Shown + " copied";
    }, "Copy the answer", "That isn't a sum yet.");

    void EverywhereSettings(StackPanel s)
    {
        s.Children.Add(SettingsCaption("From any app")); var keys = new GlassButton(null, QuickLabel) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; var trouble = Ui.Text("", 12, Skin.Danger, wrap: true); AutomationProperties.SetName(keys, "Change the shortcut");
        void Told() { keys.Text = QuickLabel; AutomationProperties.SetName(keys, "Change the shortcut"); keys.IsVisible = _s.QuickSum; trouble.Text = _keysTrouble ?? ""; trouble.IsVisible = _keysTrouble is not null; ShowStatus(); }
        s.Children.Add(SwitchRow("Stay in the menu bar", "A quick sum and the last answers behind a small icon. Closing the window then leaves the app running.", _s.MenuBar, v => { _s.MenuBar = v; Save(); ShowStatus(); }));
        s.Children.Add(SwitchRow("Shortcut for a quick sum", "Opens a small bar over whatever you're doing. Return copies the answer. Works while the app runs.", _s.QuickSum, v => { _s.QuickSum = v; Save(); TakeKeys(); Told(); })); s.Children.Add(keys); s.Children.Add(trouble);
        keys.Click += async () => { QuickKeys.Release(); if (await ShortcutSheet.Ask(Sheets, QuickCombo, _s.QuickKeyName, CalculatorSettings.UsualKeys, "C") is { } k) { _s.QuickKey = k.Keys.Code; _s.QuickMods = k.Keys.Mods; _s.QuickKeyName = k.Name; Save(); } TakeKeys(true); Told(); }; Told();
        s.Children.Add(SwitchRow("Open at login", "So the icon and the shortcut are there from the start.", AtLogin.On, v => { if (!AtLogin.Set(v)) Toast("macOS didn't allow it. You can add the app in System Settings › General › Login Items.", "Open", AtLogin.OpenSettings); }));
    }
}
