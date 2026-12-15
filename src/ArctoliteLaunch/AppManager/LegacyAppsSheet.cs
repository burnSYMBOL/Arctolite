using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Install;
using Arctolite.Services;

namespace Arctolite.UI.AppManager;

/// <summary>
/// Once, after upgrading to 3.0: "Remove the separate copies?" — the single apps and Arctolite Home that earlier
/// versions installed, each with a switch (all on), big touch rows, and Keep / Remove. Their data always stays.
/// </summary>
public static class LegacyAppsSheet
{
    public static async Task Offer(ILauncherHost host, IReadOnlyList<FoundLegacy> found)
    {
        var chosen = await host.Sheets.Show<List<FoundLegacy>?>(done =>
        {
            var root = new StackPanel();
            bool home = found.Any(f => f.Install.Kind == LegacyKind.Home);
            root.Children.Add(SheetHost.Header(
                found.Count == 1 ? $"Remove the separate {found[0].Name}?" : "Remove the separate copies?",
                $"Every Arctolite app is now built into {Brand.Name}, so these copies from earlier versions aren't needed any more. "
                + "Their notes, mail, settings and other data stay — " + Brand.Name + " uses them."
                + (home ? " Arctolite Home's own settings stay too." : "")));

            var switches = new List<(FoundLegacy f, ToggleSwitch t)>();
            var list = new StackPanel();
            foreach (var f in found)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), MinHeight = 60 };
                var t = new ToggleSwitch(true) { VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(t, "Remove " + f.Name);
                DockPanel.SetDock(t, Dock.Right);
                row.Children.Add(t);
                var app = f.Install.Kind == LegacyKind.App ? ArctoliteApps.All.FirstOrDefault(a => a.Key == f.Install.Key) : null;
                ImageSource? icon = null;
                try { icon = app is not null ? AppHost.Icon(app, 96) : AppIcons.Launcher(96); } catch { }
                if (icon is not null)
                {
                    var img = new Image { Source = icon, Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(img, Dock.Left);
                    row.Children.Add(img);
                }
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(Ui.Text(f.Name, 16));
                texts.Children.Add(Ui.Text(Where(f), 12, Theme.SubText, wrap: true));
                row.Children.Add(texts);
                list.Children.Add(row);
                switches.Add((f, t));
            }
            root.Children.Add(new ScrollViewer
            {
                Content = list,
                MaxHeight = Math.Max(240, (host.OwnerWindow?.ActualHeight ?? 800) - 360),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                PanningMode = PanningMode.VerticalOnly,
            });

            var keep = new GlassButton(null, "Keep them") { MinHeight = 52 };
            var remove = new GlassButton(null, "Remove", accent: true) { MinHeight = 52, MinWidth = 160 };
            keep.Click += () => done(null);
            remove.Click += () => done(switches.Where(s => s.t.IsOn).Select(s => s.f).ToList());
            root.Children.Add(SheetHost.Buttons(keep, remove));
            return root;
        }, 640);

        if (chosen is not { Count: > 0 })
        {
            host.Toast("Kept them. You can uninstall them any time in Windows Settings › Apps.");
            return;
        }
        host.Toast(chosen.Count == 1 ? $"Removing {chosen[0].Name}…" : $"Removing {chosen.Count} separate copies…");
        var problems = await RunSta(() => chosen.Select(LegacyApps.Remove).OfType<string>().ToList());
        if (problems.Count == 0) host.Toast(chosen.Count == 1 ? $"Removed the separate {chosen[0].Name}." : $"Removed {chosen.Count} separate copies. Everything is in {Brand.Name} now.");
        else host.Toast(string.Join(" ", problems));
    }

    /// <summary>"Installed in …\Programs\Arctolite\Music · Start menu shortcut · Apps & features entry".</summary>
    static string Where(FoundLegacy f)
    {
        var parts = new List<string>();
        if (f.HasFiles) parts.Add(f.Install.Folder);
        if (f.Shortcuts.Count > 0) parts.Add(f.Shortcuts.Count == 1 ? "a shortcut" : $"{f.Shortcuts.Count} shortcuts");
        if (f.HasUninstallEntry) parts.Add("its Apps & features entry");
        return string.Join(" · ", parts);
    }

    /// <summary>Removing reads and writes shortcuts (shell COM): a background STA thread, so the launcher stays smooth.</summary>
    static Task<T> RunSta<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }) { IsBackground = true, Name = "Remove earlier copies" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return tcs.Task;
    }
}
