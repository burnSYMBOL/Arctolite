using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Mail;

/// <summary>What Mail's three kinds of window share.</summary>
public abstract class MailBase : AppWindow
{
    protected MailBase(double w, double h, string place) : base(MailApp.Info, MailUi.Look, w, h, place) => TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; // (the message is a web page under a hole in the window)
    internal static MailStore Store => MailStore.Shared; internal static MailSettings Set => Store.Settings;
    internal SheetHost Sheet => Sheets;
    /// <summary>Runs something that isn't waited for; what goes wrong is said.</summary>
    internal async void Go(Task t) { try { await t; } catch (OperationCanceledException) { } catch (Exception e) { Log.Warn("Mail: " + e.GetType().Name); Toast(MailService.Friendly(e)); } }
    /// <summary>Brings the window to the front (and out of the Dock).</summary>
    internal void Front(Action<MailBase>? then) { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); then?.Invoke(this); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (!e.Handled) Bar.Handle(e); }

    // ───────── the menu bar: it acts on the window in front ─────────
    static MailBase? _front; protected override void OnOpened(EventArgs e) { base.OnOpened(e); _front = this; Activated += (_, _) => _front = this; Closed += (_, _) => { if (_front == this) _front = MailApp.Main; }; }
    static MailWindow? M => _front as MailWindow ?? MailApp.Main; static ComposeWindow? C => _front as ComposeWindow; static MessageView? V => _front is EmlWindow e ? e.View : M?.View;
    static BarItem I(string text, Action act, Key k = Key.None, KeyModifiers m = KeyModifiers.Meta) => new(text, act, k, m); static readonly BarItem Line = new("-");
    internal static readonly MenuBar Bar = new MenuBar(() => _front is { } f && (f.Sheets.IsOpen || f.Menu.IsOpen))
        .Add("Message", I("New message", () => M?.Compose(null), Key.N), Line, I("Reply", () => V?.Do("reply"), Key.R), I("Reply all", () => V?.Do("all"), Key.R, KeyModifiers.Meta | KeyModifiers.Shift), I("Forward", () => V?.Do("forward"), Key.F, KeyModifiers.Meta | KeyModifiers.Shift), I("Redirect…", () => V?.Do("redirect"), Key.E, KeyModifiers.Meta | KeyModifiers.Shift), Line,
            I("Send", () => C?.Go(C.Send()), Key.Enter), I("Save draft", () => C?.Go(C.SaveDraft()), Key.S), I("Attach files…", () => C?.Go(C.Attach()), Key.A, KeyModifiers.Meta | KeyModifiers.Shift), Line, I("Mark as read or unread", () => M?.ToggleRead(), Key.U, KeyModifiers.Meta | KeyModifiers.Shift), I("Flag", () => M?.ToggleFlag(), Key.L, KeyModifiers.Meta | KeyModifiers.Shift), I("Archive", () => M?.Archive(), Key.A, KeyModifiers.Meta | KeyModifiers.Control), I("Move to Trash", () => M?.Trash(), Key.Back), I("Put off until…", () => M?.Snooze(), Key.H, KeyModifiers.Meta | KeyModifiers.Shift), I("Junk or not junk", () => M?.JunkIt(), Key.J, KeyModifiers.Meta | KeyModifiers.Shift), I("Open in its own window", () => M?.OpenOwn(), Key.O), Line, I("Print…", () => V?.Print(), Key.P))
        .Add("Mailbox", I("Check for mail", () => M?.Refresh(), Key.N, KeyModifiers.Meta | KeyModifiers.Shift), I("Find…", () => M?.FocusSearch(), Key.F), Line, I("All inboxes", () => M?.Open(MailView.All), Key.D1), I("Flagged", () => M?.Open(MailView.Flagged), Key.D2), I("Unread", () => M?.Open(MailView.Unread), Key.D3), I("Today", () => M?.Open(MailView.Today), Key.D4), I("With files", () => M?.Open(MailView.Files), Key.D5), I("Put off", () => M?.Open(MailView.Snoozed), Key.D6), Line, I("Choose several", () => M?.Pick(!M.Picking)), I("Rules…", () => M?.ShowRules()), I("Blocked senders…", () => M?.ShowBlocked()), I("Waiting to go out…", () => M?.ShowOutbox()), I("Waiting for an answer…", () => M?.ShowFollowUps()), Line, I("Add account…", () => M?.Go(M.EditAccount(null))))
        .Add("View", I("Bigger text", () => V?.Bigger(1.15), Key.OemPlus), I("Smaller text", () => V?.Bigger(1 / 1.15), Key.OemMinus), I("Normal text", () => V?.Bigger(0), Key.D0), I("Original or dark colours", () => V?.Flip(), Key.D, KeyModifiers.Meta | KeyModifiers.Shift), I("Technical details", () => V?.FlipHeaders()));
    internal static void FillMenuBar(NativeMenu m) => Bar.Fill(m);
}

/// <summary>What the list shows: every inbox, the flagged ones, or one folder.</summary>
public sealed record MailView(string Account, string Folder)
{
    public static readonly MailView All = new("", "*inbox"), Flagged = new("", "*flagged"), Unread = new("", "*unread"), Today = new("", "*today"), Files = new("", "*files"), Important = new("", "*important"), Snoozed = new("", "*snoozed");
    public bool One => Account.Length > 0;
}

/// <summary>Small things several of Mail's parts draw.</summary>
static class MailUi
{
    /// <summary>The list's short date, with the time the way this Mac shows times.</summary>
    public static string When(DateTimeOffset d) => d.LocalDateTime.Date == DateTime.Today ? Calendar.TimeKit.Time(d.LocalDateTime) : MailText.ListDate(d, DateTime.Now);
    public static AppLook Look => Enum.TryParse<AppLook>(MailStore.Shared.Settings.Look, true, out var l) ? l : AppLook.Auto;
    public static Color Hue(string s) { uint h = 2166136261; foreach (var c in s.ToLowerInvariant()) h = (h ^ c) * 16777619; var r = MailDarkMode.FromHsl(h % 360, 0.45, 0.42); return Color.FromRgb(r.R, r.G, r.B); }
    public static Control Avatar(string name, double size = 40)
    {
        var parts = name.Split([' ', '.', '@', '_'], StringSplitOptions.RemoveEmptyEntries).Where(p => char.IsLetterOrDigit(p[0])).ToArray(); var t = parts.Length == 0 ? "?" : parts.Length == 1 || name.Contains('@') ? parts[0][..1] : parts[0][..1] + parts[^1][..1]; var x = Ui.Text(t.ToUpperInvariant(), size * 0.38, Brushes.White, FontWeight.SemiBold); x.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(Hue(name)), Child = x, VerticalAlignment = VerticalAlignment.Top };
    }
    public static string Glyph(FolderRole r) => r switch { FolderRole.Inbox => "sf:tray", FolderRole.Drafts => "sf:doc", FolderRole.Sent => "sf:paperplane", FolderRole.Junk => "sf:xmark.bin", FolderRole.Trash => "sf:trash", FolderRole.Archive => "sf:archivebox", FolderRole.Flagged => "sf:flag", FolderRole.All => "sf:tray.2", _ => "sf:folder" };
    public static string Name(FolderRole r, string own) => r switch { FolderRole.Inbox => "Inbox", FolderRole.Junk => "Junk", FolderRole.Trash => "Trash", FolderRole.Sent => "Sent", FolderRole.Drafts => "Drafts", _ => own };
    public static Color ToColor(string hex, Color or) => ColorMath.TryParseHex(hex, out var c) ? Color.FromRgb(c.R, c.G, c.B) : or;
    public static Color? Own => MailHighlightLogic.CustomColor(MailStore.Shared.Settings) is { } c ? Color.FromRgb(c.R, c.G, c.B) : null;
    public static IBrush Fill(AppPalette p) => Own is { } c ? new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B)) : p.CardHover;
    /// <summary>The open row's glow or outline (Settings › Selected email and mailbox highlight).</summary>
    public static void Mark(DrawingContext dc, Rect r, AppPalette p)
    {
        switch (MailHighlightLogic.Resolve(MailStore.Shared.Settings.SelectedHighlight, SharedSettings.Now.Glow, false))
        {
            case SelectionLook.Glow when Own is { } c: for (int i = 3; i > 0; i--) dc.DrawRectangle(null, new Pen(new SolidColorBrush(c, 0.16), i * 3), r, 12, 12); dc.DrawRectangle(null, new Pen(new SolidColorBrush(c), 1.2), r, 12, 12); break;
            case SelectionLook.Glow: AccentGlow.Draw(dc, r, 12); break; case SelectionLook.WhiteOutline: dc.DrawRectangle(null, new Pen(p.Text, 1.5), r.Deflate(0.75), 12, 12); break; case SelectionLook.AccentOutline: dc.DrawRectangle(null, new Pen(Own is { } o ? new SolidColorBrush(o) : p.AccentInk, 1.5), r.Deflate(0.75), 12, 12); break;
        }
    }
}
