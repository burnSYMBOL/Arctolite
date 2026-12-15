using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI.Suite;

/// <summary>
/// A short streamed answer under "Ask Arctolite AI" in the launcher's Spotlight, when the typed text looks like a
/// question and the model is ALREADY loaded (it's never loaded just for this). No web search unless the user taps
/// "Search the web"; typing again cancels it. Nothing is saved.
/// </summary>
public sealed class SpotlightAnswer
{
    readonly Debouncer _debounce = new(TimeSpan.FromMilliseconds(550));
    CancellationTokenSource? _cts;
    SuiteSettings? _settings;
    DateTime _settingsRead;

    /// <summary>Stops the answer being written (the text changed or search closed).</summary>
    public void Cancel()
    {
        _cts?.Cancel();
        _cts = null;
    }

    bool Enabled()
    {
        if (_settings is null || DateTime.UtcNow - _settingsRead > TimeSpan.FromSeconds(20))
        {
            _settings = SuiteSettings.Load(SuiteData.Default);
            _settingsRead = DateTime.UtcNow;
        }
        return _settings.SpotlightAnswers;
    }

    /// <summary>
    /// Starts (after a short pause in typing) an answer to <paramref name="question"/>. <paramref name="stillAsked"/>
    /// says whether the search box still shows that question; <paramref name="show"/> puts the card under the AI row;
    /// <paramref name="openInApp"/> opens Arctolite AI with the question.
    /// </summary>
    public void Start(string question, Func<bool> stillAsked, Action<FrameworkElement> show, Action openInApp)
    {
        Cancel();
        // Not while Arctolite AI is locked: an answer here would get round its lock.
        if (!Arctolite.Core.Settings.AIGate.Enabled || !Enabled() || AIApp.ReadyEngine is null || QuickAskBar.AILocked) return;
        var cts = _cts = new CancellationTokenSource();
        _debounce.Run(() =>
        {
            if (cts.IsCancellationRequested || !stillAsked() || !Arctolite.Core.Settings.AIGate.Enabled || QuickAskBar.AILocked || AIApp.ReadyEngine is not { } engine) return;
            var card = new Card(question, openInApp, web => _ = Run(engine, question, web, cts, stillAsked, null));
            show(card);
            _ = Run(engine, question, false, cts, stillAsked, card);
        });
    }

    Card? _card;

    async Task Run(IAIEngine engine, string question, bool web, CancellationTokenSource owner, Func<bool> stillAsked, Card? card)
    {
        if (card is not null) _card = card;
        card ??= _card;
        if (card is null || owner.IsCancellationRequested) return;
        // A new run (the web button) replaces the one writing now.
        card.Cts?.Cancel();
        var cts = card.Cts = CancellationTokenSource.CreateLinkedTokenSource(owner.Token);
        var ct = cts.Token;
        var text = new StringBuilder();
        card.Set(web ? "Searching the web…" : "", web);
        try
        {
            if (web)
            {
                var options = new AskOptions(true) { Incognito = true, Length = AnswerLength.Short };
                await foreach (var ev in engine.AskAsync(0, question, options, ct).WithCancellation(ct))
                {
                    if (!stillAsked()) { cts.Cancel(); break; }
                    if (ev is AIToken t) { text.Append(t.Text); card.Set(Md.Plain(text.ToString()), web); }
                    else if (ev is AIStep s && text.Length == 0) card.Set(s.Stage == "search" ? $"Searching {s.Text}…" : s.Text, web);
                    else if (ev is AISourcesFound f) card.Sources = f.Sources.Count;
                    else if (ev is AIFailed fail) card.Set(fail.Message, web);
                }
            }
            else
            {
                const string system = "Answer the question in at most three short sentences of plain text. If you aren't sure, say so briefly.";
                await foreach (var piece in engine.GenerateAsync(system, question, 160, ct).WithCancellation(ct))
                {
                    if (!stillAsked()) { cts.Cancel(); break; }
                    text.Append(piece);
                    card.Set(Md.Plain(text.ToString()), web);
                }
            }
            card.Done();
        }
        catch (OperationCanceledException) { }
        catch (NotSupportedException) { card.Set("Open Arctolite AI for the answer.", web); }
        catch (Exception ex) { Log.Info("Spotlight answer: " + ex.Message); card.Set("No answer right now.", web); }
    }

    /// <summary>The card: the answer, "Search the web" and "Open in Arctolite AI".</summary>
    sealed class Card : Border
    {
        readonly TextBlock _text;
        readonly TextBlock _meta;
        readonly GlassButton _web;
        public CancellationTokenSource? Cts;
        public int Sources;

        public Card(string question, Action openInApp, Action<bool> run)
        {
            Background = Theme.GlassFill;
            BorderBrush = Theme.GlassStroke;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(18);
            Padding = new Thickness(18, 14, 18, 12);
            Margin = new Thickness(56, 0, 0, 8);
            var stack = new StackPanel();
            _text = Ui.Text("", 15.5, Theme.Text, wrap: true);
            _text.MinHeight = 22;
            stack.Children.Add(_text);
            _meta = Ui.Text("Answered on this PC · not checked on the web", 12.5, Theme.SubText);
            _meta.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(_meta);
            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            _web = new GlassButton(Glyph.Globe, "Search the web") { Margin = new Thickness(0, 0, 8, 0) };
            _web.Click += () => run(true);
            var open = new GlassButton(Glyph.Smart, "Open in Arctolite AI");
            open.Click += openInApp;
            buttons.Children.Add(_web);
            buttons.Children.Add(open);
            stack.Children.Add(buttons);
            Child = stack;
            System.Windows.Automation.AutomationProperties.SetName(this, "Arctolite AI's answer to " + question);
        }

        public void Set(string text, bool web)
        {
            _text.Text = text.Length > 600 ? text[..600].TrimEnd() + "…" : text;
            _meta.Text = web ? "From the web" + (Sources > 0 ? $" · {Sources} sources" : "") : "Answered on this PC · not checked on the web";
            _web.Visibility = web ? Visibility.Collapsed : Visibility.Visible;
        }

        public void Done() { if (_text.Text.Length == 0) _text.Text = "No answer."; }
    }
}
