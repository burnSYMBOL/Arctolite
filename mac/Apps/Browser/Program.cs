using System.Runtime.CompilerServices;
using Arctolite.Services.Browser;
using Arctolite.UI.Browser;
using Avalonia.Controls.ApplicationLifetimes;

namespace Arctolite;

static class Program
{
    internal static Window Window() => new BrowserWindow();
    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, SelfTest.Run) is { } code) return code;
        MacApp.Settings = () => App_.Front?.ShowSettings(); MacApp.Menus = m => BrowserWindow.FillMenuBar(m, () => App_.Front); MacApp.Links = App_.Address; MacApp.Reopened = () => App_.Front?.Activate();
        Arctolite.Services.Notices.Start();
        int end = MacApp.Run("browser", args, () => { App_.Start(); return new BrowserWindow(); }, App_.Files); if (Arctolite.Services.Notices.ShownAny) Arctolite.Services.Notices.Finish(); return end;
    }
}

/// <summary>What concerns all windows: links and files from outside, more windows, the end.</summary>
static class App_
{
    public static BrowserWindow? Front => BrowserWindow.Windows.FirstOrDefault(w => w.IsActive) ?? BrowserWindow.Windows.LastOrDefault();
    /// <summary>The app ends with its last window, not its first. (Real windows only.)</summary>
    public static void Start() { if (!MacApp.Headless && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime l) l.ShutdownMode = ShutdownMode.OnLastWindowClose; }
    /// <summary>A further window gets the menu bar too. (Real windows only.)</summary>
    public static void Adopt(BrowserWindow w) { if (MacApp.Headless) return; var m = new NativeMenu(); BrowserWindow.FillMenuBar(m, () => Front); NativeMenu.SetMenu(w, m); }
    /// <summary>A link from another app: anyone may have made it. Only web addresses, always in a tab of its own.</summary>
    public static void Address(string url) { if (Front is not { } w || url.Length > 16_000 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return; w.FromOutside(u.AbsoluteUri); }
    public static void Files(IReadOnlyList<string> files) { foreach (var f in files.Take(20)) Front?.FromOutside(new Uri(f).AbsoluteUri); }
}
