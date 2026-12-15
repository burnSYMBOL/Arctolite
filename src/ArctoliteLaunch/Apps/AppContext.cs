using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Imaging;
using Arctolite.Services;

namespace Arctolite.UI.Apps;

/// <summary>
/// What an app is showing right now, for "Ask AI" and "Send to" in its top bar. Every member is optional: an app
/// gives what it has. Read on the UI thread when a button is tapped (keep it cheap: no disk or network).
/// </summary>
public interface IAppContext
{
    /// <summary>The selected text, or (with nothing selected) the text of the item in view — a note, an e-mail.</summary>
    string? SelectedText { get; }
    /// <summary>The file in view (a book, a photo, a document), when it's a file on disk.</summary>
    string? CurrentFile { get; }
    /// <summary>The web page or article in view.</summary>
    Uri? CurrentUrl { get; }
    /// <summary>A picture in view that isn't a file (a camera frame, a drawing).</summary>
    BitmapSource? CurrentImage { get; }
    /// <summary>A few words for what it is: "this note", "“Dune”", "the e-mail from Sam".</summary>
    string Description { get; }
}

/// <summary>The plain <see cref="IAppContext"/> apps return from their registration lambda.</summary>
public sealed record AppContextInfo : IAppContext
{
    public string? SelectedText { get; init; }
    public string? CurrentFile { get; init; }
    public Uri? CurrentUrl { get; init; }
    public BitmapSource? CurrentImage { get; init; }
    public string Description { get; init; } = "";

    /// <summary>Something to send or ask about (text, a file, a page or a picture).</summary>
    public static bool HasContent(IAppContext? c) =>
        c is not null && (!string.IsNullOrWhiteSpace(c.SelectedText) || !string.IsNullOrEmpty(c.CurrentFile) || c.CurrentUrl is not null || c.CurrentImage is not null);
}

/// <summary>
/// The context providers of open windows: <see cref="AppWindow.RegisterContext"/> (which also shows the top-bar
/// buttons) and <see cref="Register"/> for windows that aren't AppWindows (Browser, Photos), whose context the quick-ask
/// bar offers. Apps that don't register still get "Ask AI" (about the app itself) and work as before.
/// </summary>
public static class AppContexts
{
    static readonly ConditionalWeakTable<Window, Func<IAppContext?>> Providers = new();
    static WeakReference<Window>? _last;

    /// <summary>Registers a window's context. One line per app; safe to call more than once (the last one wins).</summary>
    public static void Register(Window window, Func<IAppContext?> provider)
    {
        Providers.AddOrUpdate(window, provider);
        window.Activated -= OnActivated;
        window.Activated += OnActivated;
        if (window.IsActive) _last = new(window);
    }

    static void OnActivated(object? sender, EventArgs e) { if (sender is Window w) _last = new(w); }

    /// <summary>The window's context now (null when it has none or its provider failed).</summary>
    public static IAppContext? For(Window window)
    {
        if (!Providers.TryGetValue(window, out var p)) return null;
        try { return p(); }
        catch (Exception ex) { Log.Info("App context: " + ex.Message); return null; }
    }

    /// <summary>The most recently active window with a context that's still open (for the quick-ask bar), with its app's name.</summary>
    public static (IAppContext Context, string App)? LastActive()
    {
        if (_last is null || !_last.TryGetTarget(out var w) || !w.IsVisible) return null;
        return For(w) is { } c && AppContextInfo.HasContent(c) ? (c, w is AppWindow aw ? aw.App.Name : w.Title) : null;
    }

    /// <summary>"Ask AI" shows in every app's top bar (Arctolite AI › Settings › Arctolite apps; on by default).</summary>
    public static bool AskAIButton
    {
        get
        {
            if (_askAI is null)
            {
                // On until the saved choice is read (in the background: no disk on the UI thread).
                _askAI = true;
                _ = Task.Run(LoadAskAI).ContinueWith(t => { if (t.IsCompletedSuccessfully && !t.Result) Application.Current?.Dispatcher.BeginInvoke(() => AskAIButton = false); }, TaskScheduler.Default);
            }
            return _askAI.Value;
        }
        set { if (_askAI == value) return; _askAI = value; AskAIButtonChanged?.Invoke(); }
    }
    static bool? _askAI;
    public static event Action? AskAIButtonChanged;

    static bool LoadAskAI()
    {
        try { return AI.Suite.SuiteSettings.Load(AI.Suite.SuiteData.Default).AskAIButton; }
        catch (Exception) { return true; }
    }
}
