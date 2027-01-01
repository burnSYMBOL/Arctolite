using Arctolite.Core.Apps.Translate;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// An inline "Download Spanish (45 MB)" button for wherever a missing language is mentioned (a conversation's
/// bubble, the bar above the microphones): it shows the size, then the progress with Cancel, and calls back when
/// everything it was waiting for is on this Mac. Downloads go through <see cref="TranslateApp.DownloadLanguage"/>, so
/// every window shows the same progress.
/// </summary>
public sealed partial class TranslateWindow
{
    sealed class DownloadStrip : StackPanel
    {
        readonly TranslateWindow _w;
        readonly Func<IReadOnlyList<string>> _missing;
        readonly Func<IReadOnlyList<string>, string> _message;
        readonly Action? _ready;
        readonly TextBlock _text;
        readonly GlassButton _button;
        readonly Border _track, _fill;
        Action? _act;
        bool _done;
        readonly bool _asksForList;

        /// <param name="missing">The languages still needed (asked again on every change).</param>
        /// <param name="message">What to say about them ("Download Spanish to translate offline.").</param>
        /// <param name="ready">Called once when nothing is missing any more.</param>
        public DownloadStrip(TranslateWindow w, Func<IReadOnlyList<string>> missing, Func<IReadOnlyList<string>, string> message, Action? ready, bool asksForList = false)
        {
            _w = w;
            _missing = missing;
            _message = message;
            _ready = ready;
            _asksForList = asksForList;
            _text = Ui.Text("", 15, w.P.Text, wrap: true);
            Children.Add(_text);
            _track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = w.P.Line, Margin = new Thickness(0, 8, 0, 0), Width = 240, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
            _fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Skin.AccentInk, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            _track.Child = _fill;
            Children.Add(_track);
            _button = new GlassButton(Glyph.Download, "Download", accent: true) { HorizontalAlignment = HorizontalAlignment.Left, Height = 44, Margin = new Thickness(0, 10, 0, 0) };
            _button.Click += () => _act?.Invoke();
            Children.Add(_button);
            Loaded += (_, _) => { TranslateApp.ModelsChanged += Refresh; Refresh(); };
            Unloaded += (_, _) => TranslateApp.ModelsChanged -= Refresh;
            Refresh();
        }

        public void Refresh()
        {
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(Refresh); return; }
            if (_asksForList && TranslateApp.Catalog.IsEmpty)
            {
                IsVisible = true;
                _track.Visibility = Visibility.Collapsed;
                _text.Text = TranslateApp.Refreshing ? "Getting the language list…" : TranslateApp.CatalogError ?? "No languages on this Mac yet. The list of them comes from Mozilla; then you download the ones you want.";
                _button.IsVisible = !TranslateApp.Refreshing;
                _button.GlyphText = Glyph.Download;
                _button.Text = TranslateApp.CatalogError is null ? "Get the language list" : "Try again";
                _act = () => _ = TranslateApp.RefreshCatalog();
                return;
            }
            _button.IsVisible = true;
            var missing = _missing();
            if (missing.Count == 0)
            {
                IsVisible = false;
                if (!_done && _ready is not null) { _done = true; TranslateApp.ModelsChanged -= Refresh; _ready(); }
                return;
            }
            IsVisible = true;
            _text.Foreground = _w.P.Text;
            _track.Background = _w.P.Line;
            var running = missing.Select(TranslateApp.Downloading).FirstOrDefault(d => d is not null);
            if (running is not null)
            {
                _text.Text = $"Downloading {TranslateLanguages.Name(running.Key)}… {running.Fraction:P0}";
                _track.Visibility = Visibility.Visible;
                _fill.Width = 240 * running.Fraction;
                _button.SetAccent(false);
                _button.SetForeground(_w.P.Text);
                _button.GlyphText = Glyph.Close;
                _button.Text = "Cancel";
                AutomationProperties.SetName(_button, "Cancel the " + TranslateLanguages.Name(running.Key) + " download");
                _act = () => TranslateApp.CancelDownload(running.Key);
                return;
            }
            _track.Visibility = Visibility.Collapsed;
            _text.Text = _message(missing);
            long size = missing.Sum(TranslateApp.Catalog.PackSize) + (TranslateApp.Store.EngineReady ? 0 : EnginePins.WasmSize + EnginePins.GlueSize);
            _button.SetAccent(true, Accent);
            _button.GlyphText = Glyph.Download;
            _button.Text = $"Download {Names(missing)} ({TranslateApp.Size(size)})";
            var codes = missing.ToList();
            _act = () => _ = _w.DownloadLanguages(codes);
        }

        static string Names(IReadOnlyList<string> codes) => codes.Count switch
        {
            1 => TranslateLanguages.Name(codes[0]),
            2 => TranslateLanguages.Name(codes[0]) + " and " + TranslateLanguages.Name(codes[1]),
            _ => codes.Count + " languages",
        };
    }

    /// <summary>The languages a conversation still needs, in both directions.</summary>
    static IReadOnlyList<string> ConversationMissing()
    {
        var c = TranslateApp.Catalog;
        var a = PairPlanner.Plan(c, S.ConversationA, S.ConversationB, TranslateApp.IsInstalled);
        var b = PairPlanner.Plan(c, S.ConversationB, S.ConversationA, TranslateApp.IsInstalled);
        return a.Missing.Union(b.Missing).ToList();
    }
}
