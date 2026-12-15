namespace Arctolite.UI;

// The paged intro's rules without WPF (so they're unit-tested on any machine): which topics, which page comes next,
// when a swipe or a touchpad flick turns the page, and when the intro shows by itself.

/// <summary>The topics of the intro, in order. Each is one page.</summary>
public enum IntroTopic { Welcome, Home, Widgets, Edges, Assist, Center, Looks, AI, DefaultApps, Apps, Done }

/// <summary>One intro page's words: a short title for the topic list, the page's heading and one or two sentences.</summary>
public sealed record IntroPageText(IntroTopic Topic, string Short, string Title, string Body);

public static class IntroPages
{
    /// <summary>
    /// The pages in order. <paramref name="name"/> is the product name ("Arctolite Launch"). "Choose your apps" is the
    /// last page when it's offered (it ends the intro: no separate "All set" page after it); otherwise "All set" is.
    /// <paramref name="defaultApps"/>: the "Default apps" page (not for a portable copy or a build without the apps).
    /// </summary>
    public static IReadOnlyList<IntroPageText> All(string name, bool chooseApps = true, bool defaultApps = true)
    {
        var list = new List<IntroPageText>
        {
            new(IntroTopic.Welcome, "Welcome", $"Welcome to {name}",
                "Your apps, full screen, made for touch. Pick light, dark or OLED black first, then go through it page by page, or tap a topic below to jump straight to it."),
            new(IntroTopic.Home, "Home screen", "Your home screen",
                "Swipe left and right between pages. Drop one app on another to make a folder, and swipe down (or just start typing) to search. Set it up your way below."),
            new(IntroTopic.Widgets, "Widgets", "Widgets",
                "The date, the weather and what's playing sit beside your apps to start. Switch any of them off, or add more: notes, a clock, a timer and others. Touch and hold a widget later to change its size and colour."),
            new(IntroTopic.Edges, "Edges", "Edges and gestures",
                "Slim handles on the edges of the screen work over any app: swipe in, slide along, tap or hold one to run an action. Turn them on and choose what each one does."),
            new(IntroTopic.Assist, "Assist & Orbit", "Assist and Orbit",
                "Assist is a floating button with your favourite actions; Orbit is a radial menu around your fingertip. Switch them on or off here, and fine-tune them later in Arctolite Edges."),
            new(IntroTopic.Center, "Arctolite Center", "Arctolite Center",
                "Quick toggles for Wi-Fi, Bluetooth, sound and brightness, plus screenshot and screen recording. Swipe down from the top edge, or tap its handle, to open it."),
            new(IntroTopic.Looks, "Looks", "Pick a look",
                $"One look for {name} and every Arctolite app: Light, Dark or OLED black, or match Windows (the default). Each app can still pick its own look later."),
            new(IntroTopic.AI, "Arctolite AI", "Arctolite AI",
                "A private AI and natural voices that run on this PC: nothing you ask or hear leaves it. Download the AI model to get started (Gemma 3 1B is small and quick; pick another below), or switch AI features off."),
        };
        if (defaultApps)
            list.Add(new(IntroTopic.DefaultApps, "Default apps", "Make Arctolite your default apps",
                "Arctolite can be your web browser and open your PDFs, books, photos, videos and music. Windows has you confirm the choice yourself: tap the button and pick Arctolite on Windows' page."));
        if (chooseApps)
            list.Add(new(IntroTopic.Apps, "Choose apps on Home", "Choose apps on Home",
                "Last step: pick which Arctolite apps go on Home, in search and in the dock. Everything is selected to start: tap any you don't want to leave it out."));
        else
            list.Add(new(IntroTopic.Done, "All set", "You're all set",
                "You can see this tour again any time from Settings › General."));
        return list;
    }
}

/// <summary>
/// The intro's Widgets page: the date (Calendar), weather and Now Playing widgets are switched on and off there, and
/// the others are added from a list. A widget kind is "on" when Home has one; switching it off removes every one of
/// that kind, and switching it on adds one at its usual size on its usual side.
/// </summary>
public static class IntroWidgets
{
    /// <summary>The widgets Home starts with, offered as switches.</summary>
    public static readonly IReadOnlyList<Arctolite.Core.Settings.WidgetKind> Main = new[]
    {
        Arctolite.Core.Settings.WidgetKind.Calendar, Arctolite.Core.Settings.WidgetKind.Weather, Arctolite.Core.Settings.WidgetKind.NowPlaying,
    };

    /// <summary>The rest, offered with "Add" (Rainmeter and Windows Widgets are for later: they need set-up).</summary>
    public static readonly IReadOnlyList<Arctolite.Core.Settings.WidgetKind> Extra = new[]
    {
        Arctolite.Core.Settings.WidgetKind.Notes, Arctolite.Core.Settings.WidgetKind.Clock, Arctolite.Core.Settings.WidgetKind.WorldClock,
        Arctolite.Core.Settings.WidgetKind.Timer, Arctolite.Core.Settings.WidgetKind.Countdown, Arctolite.Core.Settings.WidgetKind.Battery,
        Arctolite.Core.Settings.WidgetKind.BluetoothBattery, Arctolite.Core.Settings.WidgetKind.SystemMonitor, Arctolite.Core.Settings.WidgetKind.Photos,
        Arctolite.Core.Settings.WidgetKind.Calculator, Arctolite.Core.Settings.WidgetKind.Puzzle,
    };

    public static bool IsOn(Arctolite.Core.Settings.WidgetSettings w, Arctolite.Core.Settings.WidgetKind k) => w.Enabled && w.Items.Any(i => i is not null && i.Kind == k);

    /// <summary>Switches a kind on (adds one, and shows widgets again if they were hidden) or off (removes every one of it). True if anything changed.</summary>
    public static bool Set(Arctolite.Core.Settings.WidgetSettings w, Arctolite.Core.Settings.WidgetKind k, bool on, Arctolite.Core.Settings.WidgetSize size)
    {
        if (!on) return w.Items.RemoveAll(i => i is null || i.Kind == k) > 0;
        bool changed = !w.Enabled;
        w.Enabled = true;
        if (w.Items.Any(i => i is not null && i.Kind == k)) return changed;
        w.Items.Add(Arctolite.Core.Settings.WidgetItem.Make(k, size, SideFor(w, k)));
        return true;
    }

    /// <summary>
    /// Date, weather and Now Playing go in the left column (as Home starts, Core's default set); the others on the right,
    /// like the widget gallery's Add.
    /// </summary>
    public static Arctolite.Core.Settings.WidgetSide SideFor(Arctolite.Core.Settings.WidgetSettings w, Arctolite.Core.Settings.WidgetKind k) =>
        Main.Contains(k) ? Arctolite.Core.Settings.WidgetSide.Left : Arctolite.Core.Settings.WidgetSide.Right;

    /// <summary>A setting's value nearest to one of the chips' values (the chip to show as picked).</summary>
    public static int Nearest(IReadOnlyList<double> values, double v) =>
        values.Count == 0 ? -1 : Enumerable.Range(0, values.Count).OrderBy(i => Math.Abs(values[i] - (double.IsFinite(v) ? v : 0))).First();
}

/// <summary>The intro's Arctolite AI page: which model is picked to start, and when Next reminds about the download.</summary>
public static class IntroAIRules
{
    /// <summary>
    /// The model the page starts on: the model Arctolite AI already uses when it's downloaded, otherwise Gemma 3 1B
    /// (<paramref name="defaultKey"/>) on every PC, however powerful.
    /// </summary>
    public static string StartKey(string? currentKey, bool currentInstalled, string defaultKey) =>
        currentInstalled && !string.IsNullOrWhiteSpace(currentKey) ? currentKey : defaultKey;

    /// <summary>Next on the AI page reminds once: AI is on and the picked model is neither downloaded nor downloading.</summary>
    public static bool RemindOnNext(bool aiOn, bool installed, bool downloading, bool remindedAlready) =>
        aiOn && !installed && !downloading && !remindedAlready;

    /// <summary>The HD voice is downloaded with the model (when its switch is on and it isn't there or on its way).</summary>
    public static bool GetVoice(bool aiOn, bool voiceWanted, bool voiceReady, bool voiceDownloading, bool modelInstalledOrDownloading) =>
        aiOn && voiceWanted && !voiceReady && !voiceDownloading && modelInstalledOrDownloading;

    /// <summary>The model list's search: name, family or description, any word order; empty shows everything.</summary>
    public static bool Matches(string query, string name, string family, string blurb)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var hay = $"{name} {family} {blurb}";
        return words.All(w => hay.Contains(w, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Which page is showing, and moving between them (never past either end).</summary>
public sealed class IntroPager
{
    public int Count { get; }
    public int Index { get; private set; }

    public IntroPager(int count, int start = 0)
    {
        Count = Math.Max(1, count);
        Index = Math.Clamp(start, 0, Count - 1);
    }

    public bool IsFirst => Index == 0;
    public bool IsLast => Index == Count - 1;

    /// <summary>Goes to <paramref name="index"/> (clamped). True if the page changed.</summary>
    public bool GoTo(int index)
    {
        int to = Math.Clamp(index, 0, Count - 1);
        if (to == Index) return false;
        Index = to;
        return true;
    }

    public bool Next() => GoTo(Index + 1);
    public bool Back() => GoTo(Index - 1);

    /// <summary>
    /// A finger let go after dragging the page <paramref name="dx"/> px sideways (positive = to the right, towards the
    /// previous page) at <paramref name="velocity"/> px/ms: -1 = previous page, +1 = next page, 0 = spring back.
    /// A third of the width, or a quick flick past 40 px, turns the page.
    /// </summary>
    public int SwipeResult(double dx, double velocity, double width)
    {
        if (!double.IsFinite(dx) || width <= 0) return 0;
        bool far = Math.Abs(dx) > width / 3;
        bool flick = Math.Abs(dx) > 40 && double.IsFinite(velocity) && Math.Abs(velocity) > 0.5 && Math.Sign(velocity) == Math.Sign(dx);
        if (!far && !flick) return 0;
        int dir = dx < 0 ? 1 : -1;
        if (dir > 0 && IsLast || dir < 0 && IsFirst) return 0;
        return dir;
    }

    /// <summary>How far the page follows the finger: fully, except past either end, where it drags with resistance.</summary>
    public double Follow(double dx) => dx > 0 && IsFirst || dx < 0 && IsLast ? dx / 3 : dx;
}

/// <summary>The way a drag is heading, decided once it has moved far enough.</summary>
public enum IntroAxis { Undecided, Horizontal, Vertical }

/// <summary>Keys the intro looks at (the rest are left alone).</summary>
public enum IntroKey { Other, Left, Right, Up, Down, PageUp, PageDown, Home, End }

/// <summary>
/// Which input turns the intro's pages. Only sideways movement does: a finger, pen or mouse dragged left or right, a
/// touchpad's two-finger swipe sideways (or a tilted wheel / Shift+wheel), and the Left and Right arrow keys. Up and down
/// (a vertical swipe, the wheel, a touchpad's two-finger scroll up or down, Up/Down/Page Up/Page Down/Home/End) only
/// scroll the page's own content and never change the page.
/// </summary>
public static class IntroPaging
{
    /// <summary>How far (px) a drag goes sideways before it's taken as a page swipe.</summary>
    public const double SlideStart = 16;
    /// <summary>How far (px) a drag goes up or down before it's taken as a scroll (and never turns the page).</summary>
    public const double ScrollStart = 12;

    /// <summary>
    /// A drag of (<paramref name="dx"/>, <paramref name="dy"/>) px so far: Horizontal (a page swipe) once it's gone
    /// <see cref="SlideStart"/> sideways and clearly more sideways than up or down; Vertical (a scroll, never a page
    /// turn) once it's gone <see cref="ScrollStart"/> up or down without being clearly sideways; otherwise not yet known.
    /// </summary>
    public static IntroAxis Axis(double dx, double dy)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) return IntroAxis.Undecided;
        double ax = Math.Abs(dx), ay = Math.Abs(dy);
        if (ax >= SlideStart && ax >= ay * 1.3) return IntroAxis.Horizontal;
        if (ay >= ScrollStart) return IntroAxis.Vertical; // up, down or diagonal: a scroll
        return IntroAxis.Undecided;
    }

    /// <summary>
    /// Whether a wheel or touchpad scroll turns the page: only a sideways one (a two-finger swipe left or right, a tilted
    /// wheel, or Shift+wheel). Up and down scroll the page's content instead.
    /// </summary>
    public static bool WheelTurnsPage(bool sideways) => sideways;

    /// <summary>A key's page turn: Right = next (+1), Left = previous (-1), everything else 0 (Up/Down etc. scroll).</summary>
    public static int KeyTurn(IntroKey key) => key switch
    {
        IntroKey.Right => 1,
        IntroKey.Left => -1,
        _ => 0,
    };

    /// <summary>Keys that scroll the page's content (up and down): how far, in lines (+ = down), or 0 for none.</summary>
    public static double KeyScroll(IntroKey key) => key switch
    {
        IntroKey.Down => 1,
        IntroKey.Up => -1,
        IntroKey.PageDown => 8,
        IntroKey.PageUp => -8,
        IntroKey.End => double.PositiveInfinity,
        IntroKey.Home => double.NegativeInfinity,
        _ => 0,
    };
}

/// <summary>
/// Turns wheel turns and a precision touchpad's two-finger swipes (many small deltas, then inertia) into single page
/// turns: deltas add up until a notch's worth (120), the page turns once, and the rest of that flick is ignored.
/// </summary>
public sealed class IntroWheel
{
    public const int Notch = 120;
    /// <summary>After a turn, input is ignored this long (ms) so a touchpad's inertia doesn't turn several pages.</summary>
    public const double Cooldown = 450;
    /// <summary>The longest a touchpad's trailing inertia can hold the next turn off (ms after the turn).</summary>
    public const double MaxQuiet = 1200;
    double _sum, _lastAt = double.NegativeInfinity, _turnedAt = double.NegativeInfinity, _quietUntil = double.NegativeInfinity;

    /// <summary>
    /// Adds a delta (positive = next page) at <paramref name="nowMs"/>. Returns +1 / -1 when the page should turn, else 0.
    /// </summary>
    public int Add(double delta, double nowMs)
    {
        if (!double.IsFinite(delta) || delta == 0) return 0;
        if (nowMs < _quietUntil)
        {
            // Still the same flick: small touchpad deltas keep it quiet a little longer (never past MaxQuiet); a wheel
            // notch just waits out the cooldown.
            if (Math.Abs(delta) < Notch) _quietUntil = Math.Max(_quietUntil, Math.Min(nowMs + 150, _turnedAt + MaxQuiet));
            return 0;
        }
        if (nowMs - _lastAt > 300 || Math.Sign(delta) != Math.Sign(_sum)) _sum = 0; // a new gesture or a change of direction
        _lastAt = nowMs;
        _sum += delta;
        if (Math.Abs(_sum) < Notch) return 0;
        int dir = Math.Sign(_sum);
        _sum = 0;
        _turnedAt = nowMs;
        _quietUntil = nowMs + Cooldown;
        return dir;
    }
}

/// <summary>How the intro ended (see IntroTour), which pages were seen, and the apps chosen on its "Choose your apps" page.</summary>
/// <param name="Apps">Apps to show and hide (null when the page wasn't seen, or nothing changed there).</param>
public sealed record IntroResult(IntroEnd End, IReadOnlySet<IntroTopic> Seen, IntroAppsChoice? Apps = null)
{
    public static readonly IntroResult NotShown = new(IntroEnd.Skipped, new HashSet<IntroTopic>());
}

/// <summary>How the intro ended.</summary>
public enum IntroEnd { Done, Skipped }

/// <summary>A "Choose your apps" answer: every app that was on the picker, and the ticked ones.</summary>
public sealed record IntroAppsChoice(IReadOnlyList<string> Shown, IReadOnlyCollection<string> Ticked);

/// <summary>The setup sheet's sections that the intro's pages also offer.</summary>
public enum SetupSection { Home, Widgets, Edges, Looks }

/// <summary>Nothing is asked twice: a setting set on an intro page isn't asked again on the setup sheet.</summary>
public static class IntroCoverage
{
    public static IntroTopic TopicOf(SetupSection s) => s switch
    {
        SetupSection.Home => IntroTopic.Home,
        SetupSection.Widgets => IntroTopic.Widgets,
        SetupSection.Edges => IntroTopic.Edges,
        _ => IntroTopic.Looks,
    };

    /// <summary>Whether the setup sheet asks <paramref name="s"/>: only when its intro page wasn't seen (skipped, or no intro).</summary>
    public static bool SetupAsks(SetupSection s, IReadOnlyCollection<IntroTopic>? seen) => seen is null || !seen.Contains(TopicOf(s));

    /// <summary>The sections the setup sheet still asks, in order.</summary>
    public static IReadOnlyList<SetupSection> SetupSections(IReadOnlyCollection<IntroTopic>? seen) =>
        Enum.GetValues<SetupSection>().Where(s => SetupAsks(s, seen)).ToList();

    /// <summary>
    /// The intro's apps page answers "Choose your apps" when it was seen. On first run the answer always counts (so the
    /// full-screen picker isn't shown again); replayed, only a change does.
    /// </summary>
    public static IntroAppsChoice? AppsAnswer(bool seen, bool firstRunPicker, IReadOnlyList<string> shown, IReadOnlyCollection<string> tickedBefore, IReadOnlyCollection<string> ticked)
    {
        if (!seen || shown.Count == 0) return null;
        bool changed = !(tickedBefore.Count == ticked.Count && tickedBefore.All(k => ticked.Contains(k, StringComparer.OrdinalIgnoreCase)));
        return firstRunPicker || changed ? new IntroAppsChoice(shown.ToList(), ticked.ToList()) : null;
    }
}

/// <summary>When the intro shows by itself.</summary>
public static class IntroPolicy
{
    /// <summary>First run: the intro comes before setup.</summary>
    public static bool ShowOnFirstRun(bool firstRunDone, bool introSeen) => !firstRunDone && !introSeen;

    /// <summary>Someone who set up before the intro existed is offered it once (a small "See what's new"), never made to go through it.</summary>
    public static bool OfferWhatsNew(bool firstRunDone, bool introSeen, bool introOffered) => firstRunDone && !introSeen && !introOffered;
}

/// <summary>
/// First run survives a restart: the intro opens again at the page it was on, and the topics already seen stay seen
/// (the setup sheet doesn't ask them again). Saved by topic name, so a different page list (portable, no apps) still
/// finds its place.
/// </summary>
public static class IntroResume
{
    /// <summary>The page to open on: the saved topic's page, or the first.</summary>
    public static int StartPage(IReadOnlyList<IntroPageText> pages, string? savedTopic)
    {
        if (savedTopic is null || !Enum.TryParse<IntroTopic>(savedTopic, out var t)) return 0;
        for (int i = 0; i < pages.Count; i++) if (pages[i].Topic == t) return i;
        return 0;
    }

    public static HashSet<IntroTopic> ParseSeen(IEnumerable<string>? names)
    {
        var set = new HashSet<IntroTopic>();
        if (names is null) return set;
        foreach (var n in names) if (Enum.TryParse<IntroTopic>(n, out var t) && Enum.IsDefined(t)) set.Add(t);
        return set;
    }

    public static List<string> SaveSeen(IEnumerable<IntroTopic> seen) => seen.Distinct().OrderBy(t => t).Select(t => t.ToString()).ToList();

    /// <summary>
    /// After a restart during first run: the intro was already finished (or skipped) but setup wasn't, so setup opens
    /// on its own with what the intro covered before.
    /// </summary>
    public static bool ResumeSetupOnly(bool firstRunDone, bool introSeen) => !firstRunDone && introSeen;
}
