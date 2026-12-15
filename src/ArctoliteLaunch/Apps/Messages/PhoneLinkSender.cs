using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using Condition = System.Windows.Automation.Condition;
using Arctolite.Core.Apps.Messages;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Messages;

/// <summary>How a send through Phone Link went. <see cref="Step"/> names the step that failed.</summary>
public sealed record SendResult(bool Ok, string Step, string Message);

/// <summary>
/// Sends a text by driving Phone Link's own window with UI Automation. This is the only code in Arctolite Messages
/// that touches Phone Link's window, so it's the one place to fix when a Phone Link update moves things.
///
/// The steps (each written to the log as "[PhoneLinkSender] step: …"):
/// 1. window — find Phone Link's top-level window (process PhoneExperienceHost, or a window titled "Phone Link"); open
///    Phone Link through its app id if it isn't running; restore it if it's minimised.
/// 2. messages — select the Messages page in its navigation.
/// 3. conversation — select the conversation in its list (<see cref="PhoneLinkSendLogic.PickConversation"/>, which
///    refuses to guess between two equally good matches); otherwise start a New message to the number.
/// 4. text — put the text in the message box (ValuePattern; a rich text box without one, as in Phone Link for iPhone's
///    thread view, gets it typed with Phone Link in front) and read it back.
/// 5. send — invoke the Send button.
/// 6. tidy — minimise Phone Link again if it wasn't on screen before.
/// The caller then confirms the message arrived in Phone Link's store (<see cref="MessagesStore.WaitForSent"/>).
/// The names it looks for come from <see cref="PhoneLinkUiNames"/> (overridable in messages.json).
/// </summary>
public static class PhoneLinkSender
{
    static readonly object LogGate = new();
    static readonly List<string> _log = new();
    /// <summary>One automation of Phone Link's window at a time (sending, and reading an iPhone's messages).</summary>
    internal static readonly SemaphoreSlim OneAtATime = new(1, 1);
    static readonly string[] WindowTitles = { "Phone Link", "Your Phone", "Smartphone-Link", "Enlace Móvil", "Mobile connecté", "Collegamento al telefono", "Vínculo com o Celular", "Telefoonkoppeling" };

    /// <summary>The last few hundred log lines (Messages' menu can copy them for a bug report).</summary>
    public static string LogText { get { lock (LogGate) return string.Join(Environment.NewLine, _log); } }

    internal static void Note(string step, string text)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {step}: {text}";
        lock (LogGate)
        {
            _log.Add(line);
            if (_log.Count > 400) _log.RemoveRange(0, _log.Count - 400);
        }
        Log.Note("[PhoneLinkSender] " + step + ": " + text);
    }

    /// <summary>Sends <paramref name="text"/> to <paramref name="target"/>. Runs on a worker thread; never throws.</summary>
    public static async Task<SendResult> SendAsync(SendTarget target, string text, PhoneLinkUiNames names, CancellationToken ct = default)
    {
        try { await OneAtATime.WaitAsync(ct); }
        catch (OperationCanceledException) { return new SendResult(false, "cancelled", "Sending was cancelled."); }
        try { return await Task.Run(() => Send(target, text, names.WithDefaults(), ct), ct); }
        catch (OperationCanceledException) { return new SendResult(false, "cancelled", "Sending was cancelled."); }
        catch (Exception ex) { Note("error", ex.ToString()); return new SendResult(false, "error", ex.Message); }
        finally { OneAtATime.Release(); }
    }

    static SendResult Send(SendTarget target, string text, PhoneLinkUiNames names, CancellationToken ct)
    {
        // Privacy: the log never holds the message, the contact's name or number (only counts and ids).
        Note("start", $"to thread {target.ThreadId} ({target.Addresses.Count} address(es)), {text.Length} characters");

        // 1. The window.
        var (window, wasRunning) = FindOrOpenWindow(ct);
        if (window is null) return Fail("window", "Phone Link's window couldn't be found. Is Phone Link installed and signed in?");
        var wp = Pattern<WindowPattern>(window, WindowPattern.Pattern);
        WindowVisualState? before = null;
        try { before = wp?.Current.WindowVisualState; } catch (ElementNotAvailableException) { }
        bool hideAfter = !wasRunning || before == WindowVisualState.Minimized;
        Note("window", $"found \"{Safe(() => window.Current.Name)}\" (pid {Safe(() => window.Current.ProcessId.ToString())}), state {before?.ToString() ?? "?"}, was running {wasRunning}");
        if (before == WindowVisualState.Minimized)
        {
            // Restored without activating it (SetWindowVisualState would bring it to the front): it only has to be
            // laid out for its lists to show; it comes forward later only if the text has to be typed.
            try { if (!ForegroundKeeper.RestoreWithoutActivating(window)) wp!.SetWindowVisualState(WindowVisualState.Normal); Thread.Sleep(400); }
            catch (Exception ex) { Note("window", "restore failed: " + ex.Message); }
        }

        try
        {
            // 2. The Messages page.
            var nav = WaitFor(window, e => PhoneLinkSendLogic.MatchesControl(Safe(() => e.Current.Name), Safe(() => e.Current.AutomationId), names.MessagesTab),
                new[] { ControlType.ListItem, ControlType.TabItem, ControlType.Button, ControlType.Hyperlink, ControlType.MenuItem, ControlType.RadioButton }, 6000, ct);
            if (nav is null) return Fail("messages", "The Messages page wasn't found in Phone Link. Is Messages switched on in Phone Link?");
            bool navOk;
            using (ForegroundKeeper.For(window)) navOk = Activate(nav);
            if (!navOk) return Fail("messages", "The Messages page couldn't be opened.");
            Note("messages", "selected " + Describe(nav));
            Thread.Sleep(600);

            // 3. The conversation.
            AutomationElement? box = null;
            if (target.Addresses.Count > 0 || target.Names.Count > 0)
            {
                var item = FindConversation(window, target, names, ct);
                if (item is not null)
                {
                    bool opened;
                    using (ForegroundKeeper.For(window)) opened = PhoneLinkWindowReader.Open(item);
                    if (!opened) return Fail("conversation", "The conversation couldn't be opened in Phone Link.");
                    Note("conversation", "selected " + Describe(item, withName: false)); // its name holds the contact and the last message
                    Thread.Sleep(700);
                }
                else
                {
                    Note("conversation", "not in the list: starting a new message");
                    box = StartNewMessage(window, target, names, ct, out var newWhy);
                    if (newWhy is not null) return Fail("conversation", newWhy);
                }
            }

            // 4. The text.
            box ??= FindMessageBox(window, names, ct);
            if (box is null) return Fail("text", "Phone Link's message box wasn't found.");
            var why = SetText(window, box, text, out bool typed);
            if (why is not null) { Wipe(window, box, typed); return Fail("text", why); }
            Note("text", (typed ? "typed into " : "set ") + Describe(box, withName: false));

            // 5. Send.
            var send = WaitFor(window, e => PhoneLinkSendLogic.MatchesControl(Safe(() => e.Current.Name), Safe(() => e.Current.AutomationId), names.SendButton),
                new[] { ControlType.Button }, 4000, ct, mustBeEnabled: true);
            if (send is null)
            {
                Wipe(window, box, typed);
                return Fail("send", "Phone Link's Send button wasn't found (or stayed greyed out).");
            }
            if (!Activate(send)) { Wipe(window, box, typed); return Fail("send", "Phone Link's Send button couldn't be pressed."); }
            Note("send", "pressed " + Describe(send));

            // Phone Link empties its box once it has taken the message.
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000 && (BoxText(box) ?? "").Trim().Length > 0) Thread.Sleep(150);
            Note("send", (BoxText(box) ?? "").Trim().Length == 0 ? "box emptied: Phone Link took it" : "box still holds the text after 3 s");
            return new SendResult(true, "send", "Sent to Phone Link.");
        }
        finally
        {
            // Back to the window that was in front before Phone Link had to be (to type into it).
            if (_restoreForeground is { } fg && fg != IntPtr.Zero) { try { ForegroundKeeper.ForceForeground(fg); } catch (Exception) { } }
            _restoreForeground = null;
            // 6. Out of the way again.
            if (hideAfter)
            {
                try { Pattern<WindowPattern>(window, WindowPattern.Pattern)?.SetWindowVisualState(WindowVisualState.Minimized); Note("tidy", "minimised Phone Link"); }
                catch (Exception ex) { Note("tidy", "minimise failed: " + ex.Message); }
            }
        }
    }

    static SendResult Fail(string step, string message)
    {
        Note(step, "FAILED: " + message);
        return new SendResult(false, step, message);
    }

    // ───────── finding things ─────────

    /// <summary>Phone Link's main window, opening Phone Link (up to 20 s) when it isn't there.</summary>
    static (AutomationElement? Window, bool WasRunning) FindOrOpenWindow(CancellationToken ct)
    {
        var w = FindWindow();
        if (w is not null) return (w, true);
        bool running = MessagesApp.PhoneLinkRunning;
        Note("window", running ? "Phone Link runs in the background without a window: opening it" : "Phone Link isn't running: opening it");
        try { Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + PhoneLinkLocator.AppUserModelId) { UseShellExecute = true }); }
        catch (Exception ex) { Note("window", "couldn't start Phone Link: " + ex.Message); return (null, false); }
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(20))
        {
            ct.ThrowIfCancellationRequested();
            Thread.Sleep(500);
            if (FindWindow() is { } opened)
            {
                Thread.Sleep(1500); // let it draw its pages
                return (opened, false);
            }
        }
        return (null, false);
    }

    internal static AutomationElement? FindWindow()
    {
        var pids = new HashSet<int>();
        // 3.18: Phone Link's processes from the event-driven watch while Messages runs (no process snapshot per read).
        if (PhoneLinkProcess.Pids is { } known) pids.UnionWith(known);
        else
            foreach (var name in new[] { PhoneLinkLocator.ProcessName, "YourPhone" })
            {
                try { foreach (var p in Process.GetProcessesByName(name)) { pids.Add(p.Id); p.Dispose(); } } catch (Exception) { }
            }
        AutomationElementCollection tops;
        try { tops = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)); }
        catch (Exception ex) { Note("window", "listing windows failed: " + ex.Message); return null; }
        AutomationElement? byTitle = null;
        foreach (AutomationElement w in tops)
        {
            int pid = 0;
            string name = "";
            try { pid = w.Current.ProcessId; name = w.Current.Name ?? ""; } catch (ElementNotAvailableException) { continue; }
            if (pids.Contains(pid)) return w;
            // A Store app hosted by ApplicationFrameHost: the frame window carries the title.
            if (WindowTitles.Any(t => name.Equals(t, StringComparison.OrdinalIgnoreCase))) byTitle ??= w;
        }
        return byTitle;
    }

    /// <summary>Waits until an element of one of <paramref name="types"/> passes <paramref name="match"/> (polling).</summary>
    internal static AutomationElement? WaitFor(AutomationElement root, Func<AutomationElement, bool> match, ControlType[] types, int timeoutMs, CancellationToken ct, bool mustBeEnabled = false)
    {
        var cond = types.Length == 1
            ? (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, types[0])
            : new OrCondition(types.Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());
        var sw = Stopwatch.StartNew();
        do
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, cond))
                    if (match(e) && (!mustBeEnabled || Safe(() => e.Current.IsEnabled.ToString()) == "True")) return e;
            }
            catch (ElementNotAvailableException) { }
            Thread.Sleep(250);
        } while (sw.ElapsedMilliseconds < timeoutMs);
        return null;
    }

    /// <summary>
    /// The target's item in Phone Link's conversation list, or null (none, or not sure which). The list and its items
    /// come from a raw-view snapshot (<see cref="PhoneLinkUiTree"/>): items in groups and items whose words are in Text
    /// children count too, and a virtualised list with nothing realised is asked for its items.
    /// </summary>
    static AutomationElement? FindConversation(AutomationElement window, SendTarget target, PhoneLinkUiNames names, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        bool realised = false;
        while (sw.ElapsedMilliseconds < 5000)
        {
            ct.ThrowIfCancellationRequested();
            var snap = UiSnapshot.Take(window);
            if (snap is null) { Thread.Sleep(250); continue; }
            var found = PhoneLinkUiTree.FindConversationList(snap.Root, names, DateTime.Now);
            if (found.List is not null && found.Items.Count == 0 && !realised)
            {
                realised = true;
                int n = PhoneLinkWindowReader.Realise(snap.Element(found.List), ct);
                Note("conversation", $"list {PhoneLinkUiTree.Describe(found.List)} had no items: realised {n}");
                continue;
            }
            if (found.Items.Count > 0)
            {
                var texts = found.Items.Select(PhoneLinkUiTree.ItemText).ToList();
                int pick = PhoneLinkSendLogic.PickConversation(texts, target);
                Note("conversation", $"list {PhoneLinkUiTree.Describe(found.List!)} ({found.Why}) has {found.Items.Count} items; pick {pick}");
                if (pick >= 0)
                {
                    var item = snap.Element(found.Items[pick]);
                    if (PhoneLinkSender.Pattern<ScrollItemPattern>(item, ScrollItemPattern.Pattern) is { } si)
                        try { si.ScrollIntoView(); } catch (Exception) { }
                    return item;
                }
                return null; // the list is there and the target isn't in it (or it's ambiguous): a new message
            }
            Thread.Sleep(400);
        }
        return null;
    }

    /// <summary>A list item's words: its name, or (when that's empty) its text children joined with commas.</summary>
    internal static string ItemText(AutomationElement item)
    {
        var name = Safe(() => item.Current.Name) ?? "";
        if (name.Trim().Length > 0) return name;
        try
        {
            var texts = item.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
            return string.Join(", ", texts.Cast<AutomationElement>().Select(t => Safe(() => t.Current.Name)).Where(s => !string.IsNullOrWhiteSpace(s)));
        }
        catch (ElementNotAvailableException) { return ""; }
    }

    /// <summary>New message → the number in the To box → Enter. The message box, or null with <paramref name="why"/>.</summary>
    static AutomationElement? StartNewMessage(AutomationElement window, SendTarget target, PhoneLinkUiNames names, CancellationToken ct, out string? why)
    {
        why = null;
        if (target.Addresses.Count != 1)
        {
            why = "This group conversation isn't in Phone Link's list, and a group can't be started from here.";
            return null;
        }
        var newBtn = WaitFor(window, e => PhoneLinkSendLogic.MatchesControl(Safe(() => e.Current.Name), Safe(() => e.Current.AutomationId), names.NewMessage),
            new[] { ControlType.Button, ControlType.SplitButton, ControlType.Hyperlink }, 4000, ct);
        if (newBtn is null || !Activate(newBtn)) { why = "Phone Link's New message button wasn't found."; return null; }
        Note("conversation", "pressed " + Describe(newBtn));
        var to = WaitFor(window, e => PhoneLinkSendLogic.MatchesControl(Safe(() => e.Current.Name), Safe(() => e.Current.AutomationId), names.Recipient),
            new[] { ControlType.Edit, ControlType.ComboBox }, 4000, ct);
        if (to is null || Pattern<ValuePattern>(to, ValuePattern.Pattern) is not { } vp) { why = "Phone Link's To box wasn't found."; return null; }
        var number = PhoneLinkSendLogic.RecipientText(target);
        vp.SetValue(number);
        Note("conversation", $"typed the number into {Describe(to, withName: false)}");
        Thread.Sleep(900);
        // Phone Link turns the number into a recipient on Enter: that needs the keyboard (and Phone Link in front).
        try
        {
            to.SetFocus();
            var h = new IntPtr(window.Current.NativeWindowHandle);
            if (h != IntPtr.Zero) { _restoreForeground ??= GetForegroundWindow(); SetForegroundWindow(h); }
            Thread.Sleep(150);
            // Enter goes to whichever window is in front: only press it when that's Phone Link (else it could send or
            // type into another app, Arctolite Messages' own box included).
            if (h == IntPtr.Zero || GetAncestor(GetForegroundWindow(), 2 /* GA_ROOT */) != h)
            {
                why = "Phone Link couldn't be brought to the front to confirm the recipient. Open Phone Link and try again.";
                return null;
            }
            PressEnter();
        }
        catch (Exception ex) { Note("conversation", "Enter failed: " + ex.Message); }
        Thread.Sleep(900);
        return FindMessageBox(window, names, ct, exclude: to);
    }

    /// <summary>
    /// The message box: an editable box named like one, else one in the open conversation's pane (right of the
    /// conversation list), lowest first (<see cref="PhoneLinkUiTree.MessageBoxCandidates"/>). Phone Link for iPhone's
    /// thread view has its compose box there; it may be a rich text box (no ValuePattern), which <see cref="SetText"/> handles.
    /// </summary>
    static AutomationElement? FindMessageBox(AutomationElement window, PhoneLinkUiNames names, CancellationToken ct, AutomationElement? exclude = null)
    {
        var sw = Stopwatch.StartNew();
        do
        {
            ct.ThrowIfCancellationRequested();
            var snap = UiSnapshot.Take(window);
            if (snap is not null)
            {
                var conv = PhoneLinkUiTree.FindConversationList(snap.Root, names, DateTime.Now).List;
                foreach (var n in PhoneLinkUiTree.MessageBoxCandidates(snap.Root, conv, names))
                {
                    var e = snap.Element(n);
                    if (Same(e, exclude)) continue;
                    Note("text", $"message box {PhoneLinkUiTree.Describe(n)}{(PhoneLinkSendLogic.MatchesControl(n.Name, n.AutomationId, names.MessageBox) ? " (by name)" : " (by place)")}");
                    return e;
                }
            }
            Thread.Sleep(250);
        } while (sw.ElapsedMilliseconds < 3000);
        return null;
    }

    /// <summary>The box's text (ValuePattern, else TextPattern), or null when it can't be read.</summary>
    static string? BoxText(AutomationElement box)
    {
        if (Pattern<ValuePattern>(box, ValuePattern.Pattern) is { } vp) return Safe(() => vp.Current.Value);
        if (Pattern<TextPattern>(box, TextPattern.Pattern) is { } tp) return Safe(() => tp.DocumentRange.GetText(-1)?.TrimEnd('\r', '\n'));
        return null;
    }

    /// <summary>
    /// Puts <paramref name="text"/> in the box: through ValuePattern when it has one, else (a rich text box, as in Phone
    /// Link for iPhone) by focusing it with Phone Link in front and typing the characters (Unicode key events; new lines
    /// as Shift+Enter so they don't send). Null when it worked, else why not.
    /// </summary>
    static string? SetText(AutomationElement window, AutomationElement box, string text, out bool typed)
    {
        typed = false;
        var vp = Pattern<ValuePattern>(box, ValuePattern.Pattern);
        if (vp is not null && Safe(() => vp.Current.IsReadOnly.ToString()) != "True")
        {
            var old = Safe(() => vp.Current.Value) ?? "";
            if (old.Trim().Length > 0) Note("text", $"the box already held {old.Length} characters (a draft): replacing them");
            try { vp.SetValue(text); }
            catch (Exception ex) when (ex is InvalidOperationException or ElementNotEnabledException) { Note("text", "SetValue failed: " + ex.GetType().Name); goto keyboard; }
            Thread.Sleep(250);
            if (PhoneLinkSendLogic.BoxHolds(Safe(() => vp.Current.Value), text)) return null;
            Note("text", "SetValue didn't stick: typing instead");
        }
    keyboard:
        if (!BringToFront(window, box)) return "Phone Link couldn't be brought to the front to type the message. Open Phone Link and try again.";
        typed = true;
        if ((BoxText(box) ?? "").Trim().Length > 0) { SendKeys(new[] { Chord(VK_CONTROL, 'A') }); Thread.Sleep(50); SendKeys(new[] { Key(VK_DELETE) }); Thread.Sleep(80); }
        TypeText(text);
        Thread.Sleep(300);
        var now = BoxText(box);
        if (now is null) { Note("text", "typed; the box can't be read back"); return null; }
        return PhoneLinkSendLogic.BoxHolds(now, text) ? null : $"The text didn't arrive in Phone Link's message box (it holds {now.Length} characters).";
    }

    /// <summary>Phone Link in front with <paramref name="focus"/> focused: keys may only go there. False when it isn't.</summary>
    static bool BringToFront(AutomationElement window, AutomationElement focus)
    {
        try
        {
            var h = new IntPtr(window.Current.NativeWindowHandle);
            if (h == IntPtr.Zero) return false;
            _restoreForeground ??= GetForegroundWindow();
            SetForegroundWindow(h);
            Thread.Sleep(150);
            focus.SetFocus();
            Thread.Sleep(100);
            return GetAncestor(GetForegroundWindow(), 2 /* GA_ROOT */) == h;
        }
        catch (Exception ex) { Note("text", "focus failed: " + ex.GetType().Name); return false; }
    }

    [ThreadStatic] static IntPtr? _restoreForeground;

    static void Wipe(AutomationElement window, AutomationElement box, bool typed)
    {
        if (Pattern<ValuePattern>(box, ValuePattern.Pattern) is { } vp && !typed) { Clear(vp); return; }
        if (BringToFront(window, box)) { SendKeys(new[] { Chord(VK_CONTROL, 'A') }); Thread.Sleep(50); SendKeys(new[] { Key(VK_DELETE) }); }
    }

    // ───────── acting ─────────

    /// <summary>Selects or presses an element with whatever pattern it has.</summary>
    internal static bool Activate(AutomationElement e)
    {
        try
        {
            if (Pattern<SelectionItemPattern>(e, SelectionItemPattern.Pattern) is { } sel) { sel.Select(); return true; }
            if (Pattern<InvokePattern>(e, InvokePattern.Pattern) is { } inv) { inv.Invoke(); return true; }
            if (Pattern<TogglePattern>(e, TogglePattern.Pattern) is { } tog) { tog.Toggle(); return true; }
            if (Pattern<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern) is { } ex) { ex.Expand(); return true; }
        }
        catch (Exception ex) { Note("act", $"{Describe(e)}: {ex.Message}"); }
        return false;
    }

    static void Clear(ValuePattern vp)
    {
        try { vp.SetValue(""); } catch (Exception) { }
    }

    internal static T? Pattern<T>(AutomationElement e, AutomationPattern p) where T : BasePattern
    {
        try { return e.TryGetCurrentPattern(p, out var o) ? o as T : null; }
        catch (Exception) { return null; }
    }

    static bool Same(AutomationElement a, AutomationElement? b)
    {
        if (b is null) return false;
        try { return Automation.Compare(a, b); } catch (Exception) { return false; }
    }

    static double Bottom(AutomationElement e)
    {
        try { var r = e.Current.BoundingRectangle; return r.IsEmpty ? double.MinValue : r.Bottom; } catch (Exception) { return double.MinValue; }
    }

    internal static string? Safe(Func<string?> f)
    {
        try { return f(); } catch (Exception) { return null; }
    }

    /// <summary>An element for the log. <paramref name="withName"/> false for anything whose name can hold a contact or message text.</summary>
    internal static string Describe(AutomationElement e, bool withName = true) =>
        $"[{Safe(() => e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""))}" + (withName ? $" name=\"{Safe(() => e.Current.Name)}\"" : "") + $" id=\"{Safe(() => e.Current.AutomationId)}\"]";

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }

    const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004;
    const ushort VK_RETURN = 0x0D, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_DELETE = 0x2E;

    static INPUT Raw(ushort vk, ushort scan, uint flags) => new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } } };

    /// <summary>A key press and release.</summary>
    static INPUT[] Key(ushort vk) => new[] { Raw(vk, 0, 0), Raw(vk, 0, KEYEVENTF_KEYUP) };

    /// <summary>A modifier held while a key (a letter's virtual key is its capital) is pressed.</summary>
    static INPUT[] Chord(ushort modifier, char key) => new[] { Raw(modifier, 0, 0), Raw(key, 0, 0), Raw(key, 0, KEYEVENTF_KEYUP), Raw(modifier, 0, KEYEVENTF_KEYUP) };

    static void SendKeys(IEnumerable<INPUT[]> groups)
    {
        var all = groups.SelectMany(g => g).ToArray();
        if (all.Length > 0) SendInput((uint)all.Length, all, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Types text as Unicode key events (any language, emoji too); a new line is Shift+Enter, so it doesn't send.</summary>
    static void TypeText(string text)
    {
        var batch = new List<INPUT[]>();
        foreach (var line in PhoneLinkSendLogic.TypingChunks(text))
        {
            if (line == "\n") batch.Add(new[] { Raw(VK_SHIFT, 0, 0), Raw(VK_RETURN, 0, 0), Raw(VK_RETURN, 0, KEYEVENTF_KEYUP), Raw(VK_SHIFT, 0, KEYEVENTF_KEYUP) });
            else foreach (var ch in line) batch.Add(new[] { Raw(0, ch, KEYEVENTF_UNICODE), Raw(0, ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP) });
            if (batch.Count >= 64) { SendKeys(batch); batch.Clear(); Thread.Sleep(10); }
        }
        SendKeys(batch);
    }

    static void PressEnter() => SendKeys(new[] { Key(VK_RETURN) });

    /// <summary>For the failure sheet: puts the text on the clipboard (UI thread) so it can be pasted into Phone Link.</summary>
    public static void CopyToClipboard(string text)
    {
        try { Clipboard.SetText(text); } catch (Exception ex) { Log.Warn("[Messages] clipboard: " + ex.Message); }
    }
}
