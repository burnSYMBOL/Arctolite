using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Install;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// The default-apps checklist shared by the intro's Default apps page and Settings › Default apps: "Set all
/// defaults…" (Windows' Default apps page for Arctolite), why it can't be fully automatic, then each app with every
/// file type and link it opens (so you know what to pick on Windows' page), a "Make default…" for that app's own page,
/// and what opens each type now. Checked again whenever you come back to Arctolite (and with "Check again"); the
/// types still to set are highlighted. Registry reads run off the UI thread.
/// </summary>
internal sealed class DefaultAppsChecklist : StackPanel
{
    readonly ILauncherHost _host;
    readonly IReadOnlyList<DefaultAppType> _types;
    readonly IReadOnlyList<AppGroup> _groups;
    readonly TextBlock _overall;
    readonly Dictionary<string, TextBlock> _appStatus = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TextBlock> _typeStatus = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (Border chip, TextBlock text)> _chips = new(StringComparer.OrdinalIgnoreCase);
    Window? _hooked;
    bool _checking, _again, _guided;

    public DefaultAppsChecklist(ILauncherHost host)
    {
        _host = host;
        try { _types = DefaultAppRegistration.Types(); }
        catch (Exception ex) { Log.Warn("Default apps types: " + ex.Message); _types = Array.Empty<DefaultAppType>(); }
        _groups = DefaultAppStatus.Groups(_types);

        var all = new GlassButton(Glyph.Check, "Set all defaults…", accent: true, glyphSize: 18)
        {
            MinHeight = 60, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 4), Padding = new Thickness(20, 0, 20, 0),
        };
        AutomationProperties.SetName(all, "Set all defaults: opens Windows' Default apps page for Arctolite");
        all.Click += async () =>
        {
            all.IsEnabled = false;
            try
            {
                await Task.Run(() => DefaultAppRegistration.Ensure(PinService.PinTarget));
                _guided = true;
                DefaultAppRegistration.OpenWindowsPage();
                _host.Toast("On Windows' page, choose Arctolite for each type (or Set default), then come back: the list shows what's left.");
            }
            catch (Exception ex) { Log.Warn("Default apps: " + ex.Message); }
            finally { all.IsEnabled = true; }
        };
        Children.Add(all);
        Children.Add(Para(DefaultAppStatus.WhyNotAutomatic, 13, Theme.SubText));
        Children.Add(Para(DefaultAppStatus.SetDefaultTip, 13, Theme.SubText));
        _overall = Ui.Text("Checking what opens your files…", 14, Theme.Text, FontWeights.SemiBold, wrap: true);
        _overall.Margin = new Thickness(0, 12, 0, 0);
        Children.Add(_overall);

        foreach (var g in _groups) Children.Add(AppSection(g));

        var again = new GlassButton(Glyph.Refresh, "Check again", glyphSize: 16) { MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 4), Padding = new Thickness(18, 0, 18, 0) };
        again.Click += Check;
        Children.Add(again);

        // Back from Windows' page (the window is activated again): check again.
        Loaded += (_, _) =>
        {
            _hooked = Window.GetWindow(this) ?? _host.OwnerWindow;
            if (_hooked is not null) _hooked.Activated += OnBack;
            Check();
        };
        Unloaded += (_, _) => { if (_hooked is not null) _hooked.Activated -= OnBack; _hooked = null; };
    }

    static TextBlock Para(string text, double size, Brush fg)
    {
        var t = Ui.Text(text, size, fg, wrap: true);
        t.Margin = new Thickness(0, 6, 0, 0);
        return t;
    }

    FrameworkElement AppSection(AppGroup g)
    {
        var box = new Border
        {
            BorderBrush = Theme.GlassStroke, // local values only (never in a style or frozen)
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 8, 14, 10),
            Margin = new Thickness(0, 12, 0, 0),
        };
        var sp = new StackPanel();
        box.Child = sp;

        var head = new DockPanel { MinHeight = 52 };
        var make = new GlassButton(null, "Make default…", glyphSize: 14) { MinHeight = 48, Padding = new Thickness(16, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        AutomationProperties.SetName(make, $"Make {g.AppName} the default: opens its page in Windows' Default apps");
        make.Click += async () =>
        {
            make.IsEnabled = false;
            try
            {
                await Task.Run(() => DefaultAppRegistration.Ensure(PinService.PinTarget));
                _guided = true;
                DefaultAppRegistration.OpenWindowsPage(g.SettingsUri);
            }
            catch (Exception ex) { Log.Warn("Default apps: " + ex.Message); }
            finally { make.IsEnabled = true; }
        };
        DockPanel.SetDock(make, Dock.Right);
        head.Children.Add(make);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Ui.Text(g.AppName, 16, Theme.Text, FontWeights.SemiBold));
        var appStatus = Ui.Text("Checking…", 13, Theme.SubText, wrap: true);
        words.Children.Add(appStatus);
        _appStatus[g.AppKey] = appStatus;
        head.Children.Add(words);
        sp.Children.Add(head);

        foreach (var t in g.Types)
        {
            var label = new DockPanel { Margin = new Thickness(0, 8, 0, 2) };
            var st = Ui.Text("", 12.5, Theme.SubText, wrap: true);
            st.Margin = new Thickness(12, 0, 0, 0);
            st.MaxWidth = 320;
            st.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(st, Dock.Right);
            label.Children.Add(st);
            label.Children.Add(Ui.Text(t.Label, 14, Theme.Text, FontWeights.SemiBold, wrap: true));
            _typeStatus[t.ProgId] = st;
            sp.Children.Add(label);

            var wrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            foreach (var key in DefaultAppStatus.KeysOf(t))
            {
                var text = Ui.Text(DefaultAppStatus.KeyText(key), 13, Theme.Text);
                var chip = new Border
                {
                    BorderBrush = Theme.GlassStroke,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(8, 3, 8, 3),
                    Margin = new Thickness(0, 4, 6, 0),
                    Child = text,
                };
                AutomationProperties.SetName(chip, DefaultAppStatus.KeyText(key));
                _chips[t.ProgId + "|" + key] = (chip, text);
                wrap.Children.Add(chip);
            }
            sp.Children.Add(wrap);
        }
        return box;
    }

    void OnBack(object? sender, EventArgs e) => Check();

    /// <summary>What opens each type now: registry reads off the UI thread, then the labels and chips.</summary>
    void Check()
    {
        if (_types.Count == 0) return;
        if (_checking) { _again = true; return; }
        _checking = true;
        _ = Task.Run(DefaultAppRegistration.DetailedStatuses).ContinueWith(task =>
        {
            _checking = false;
            if (!task.IsFaulted && task.Result is { } results) Show(results);
            else if (task.Exception is { } ex) Log.Warn("Default apps status: " + ex.GetBaseException().Message);
            if (_again) { _again = false; Check(); }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void Show(List<TypeStatus> results)
    {
        _overall.Text = DefaultAppStatus.Overall(results);
        foreach (var r in results)
        {
            if (_typeStatus.TryGetValue(r.Type.ProgId, out var st))
            {
                st.Text = DefaultAppStatus.Describe(r);
                st.Foreground = r.AllOurs ? Theme.AccentInk : Theme.SubText;
            }
            foreach (var k in r.Keys)
            {
                if (!_chips.TryGetValue(r.Type.ProgId + "|" + k.Key, out var c)) continue;
                var tip = $"{k.Display}: {DefaultAppStatus.Label(k.Handler)}";
                c.chip.ToolTip = tip;
                AutomationProperties.SetName(c.chip, tip);
                if (k.IsOurs)
                {
                    c.text.Text = "✓ " + k.Display + (k.Handler == DefaultHandler.ArctoliteAutomatic ? " (auto)" : "");
                    c.text.Foreground = Theme.AccentInk;
                    c.text.FontWeight = FontWeights.Normal;
                    c.chip.BorderBrush = Theme.GlassStroke;
                    c.chip.BorderThickness = new Thickness(1);
                    c.chip.Background = null;
                }
                else
                {
                    // Still to set: highlighted (more so once you've been to Windows' page).
                    c.text.Text = k.Display;
                    c.text.Foreground = Theme.Text;
                    c.text.FontWeight = FontWeights.SemiBold;
                    c.chip.BorderBrush = _guided ? Theme.AccentBrush : Theme.GlassStroke;
                    c.chip.BorderThickness = new Thickness(_guided ? 2 : 1);
                    c.chip.Background = Theme.Hover;
                }
            }
        }
        foreach (var g in _groups)
        {
            if (!_appStatus.TryGetValue(g.AppKey, out var st)) continue;
            var mine = results.Where(r => g.Types.Any(t => t.ProgId == r.Type.ProgId)).ToList();
            st.Text = DefaultAppStatus.DescribeApp(mine);
            st.Foreground = mine.All(m => m.AllOurs) ? Theme.AccentInk : Theme.SubText;
        }
    }
}
