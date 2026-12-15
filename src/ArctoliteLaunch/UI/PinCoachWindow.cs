using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// A small glass guide shown just above the taskbar. While it's open, Arctolite Launch has a taskbar button, so the user
/// can right-click (or press and hold) it and choose "Pin to taskbar". The guide notices the pin and closes itself.
/// </summary>
public sealed class PinCoachWindow : Window
{
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(700) };
    readonly TextBlock _status;
    public bool PinnedToTaskbar { get; private set; }

    public PinCoachWindow(bool taskbar, bool start)
    {
        Title = $"{Brand.Name}";
        WindowStyle = WindowStyle.None;
        Background = Brushes.Transparent;
        CompositedWindow.Setup(this, "Pin guide");
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true; // the whole point: gives Arctolite Launch a taskbar button to pin
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var card = Ui.Glass(26);
        card.Background = new SolidColorBrush(Theme.IsDark ? Color.FromArgb(0xF2, 0x1C, 0x20, 0x2A) : Color.FromArgb(0xF4, 0xF8, 0xF9, 0xFC));
        card.Padding = new Thickness(26, 22, 26, 20);
        card.Margin = new Thickness(24, 24, 24, 8);
        card.Width = 520;

        var root = new StackPanel();
        root.Children.Add(Ui.Text(taskbar ? $"Pin {Brand.Name} to your taskbar" : $"Pin {Brand.Name} to Start", 20, Theme.Text, FontWeights.SemiBold));
        var steps = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        void Step(string n, string text)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var badge = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Theme.AccentBrush, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            badge.Child = Ui.Text(n, 14, Theme.OnAccent, FontWeights.SemiBold);
            ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(Ui.Text(text, 15, Theme.Text, wrap: true));
            steps.Children.Add(row);
        }
        if (taskbar)
        {
            Step("1", $"Find the {Brand.Name} icon on your taskbar, just below this box.");
            Step("2", "Right-click it, or press and hold it with your finger.");
            Step("3", "Choose “Pin to taskbar”.");
        }
        if (start)
        {
            Step(taskbar ? "4" : "1", taskbar
                ? $"Optional: open Start, type {Brand.Name}, right-click it and choose “Pin to Start”."
                : $"Open Start, type {Brand.Name}, then right-click it (or press and hold) and choose “Pin to Start”.");
        }
        root.Children.Add(steps);

        _status = Ui.Text(taskbar ? "Waiting for the pin…" : "", 14, Theme.SubText);
        _status.Margin = new Thickness(0, 10, 0, 0);
        _status.Visibility = taskbar ? Visibility.Visible : Visibility.Collapsed;
        root.Children.Add(_status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        if (start)
        {
            var openStart = new GlassButton(Glyph.Apps, "Open Start") { Margin = new Thickness(0, 0, 8, 0) };
            openStart.Click += PinService.OpenStartMenu;
            buttons.Children.Add(openStart);
        }
        var done = new GlassButton(null, "Done", accent: true);
        done.Click += Close;
        buttons.Children.Add(done);
        root.Children.Add(buttons);
        card.Child = root;

        // A gently bouncing arrow pointing at the taskbar.
        var arrow = Ui.Icon("", 28, Theme.Text); // ChevronDown-style arrow
        arrow.Margin = new Thickness(0, 0, 0, 6);
        var bounce = new TranslateTransform();
        arrow.RenderTransform = bounce;
        arrow.Visibility = taskbar ? Visibility.Visible : Visibility.Collapsed;
        if (Anim.Active)
            bounce.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 8, TimeSpan.FromMilliseconds(650)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });

        var outer = new StackPanel();
        outer.Children.Add(card);
        outer.Children.Add(arrow);
        Content = outer;

        SourceInitialized += (_, _) => Services.AppIdentity.ApplyToWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Arctolite.ico")); } catch { }
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - ActualWidth) / 2;
            Top = wa.Bottom - ActualHeight;
        };
        if (taskbar)
        {
            _poll.Tick += (_, _) =>
            {
                if (!PinService.IsPinnedToTaskbar()) return;
                _poll.Stop();
                PinnedToTaskbar = true;
                _status.Text = "✓ Pinned to your taskbar";
                _status.Foreground = Theme.AccentInk;
                if (!start)
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
                    t.Tick += (_, _) => { t.Stop(); Close(); };
                    t.Start();
                }
            };
            _poll.Start();
        }
        Closed += (_, _) => { _poll.Stop(); bounce.BeginAnimation(TranslateTransform.YProperty, null); };
    }
}
