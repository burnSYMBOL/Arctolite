using Arctolite.Core.Apps.Mail;
using Arctolite.Services;
using MailKit.Net.Smtp;

namespace Arctolite.UI.Apps.Mail;

/// <summary>Where a message is on its way out. It's written to disk before every step, so a crash can't lose it or send it twice.</summary>
public enum MailOut
{
    None,
    /// <summary>Goes out at its time, or once the Mac is online.</summary>
    Waiting,
    /// <summary>Handed to the server right now. Found like this after a crash, nobody knows whether it went.</summary>
    Going,
    /// <summary>It's out; only the copy for Sent is missing.</summary>
    Filing,
    /// <summary>The line broke while it went out: never sent again without asking.</summary>
    Unsure,
    /// <summary>The server said no: it needs the person.</summary>
    Refused,
}

/// <summary>
/// Messages on their way out: held a few seconds for a change of mind, for a chosen time, or until the Mac is online.
/// Each is a <see cref="Draft"/> on disk. One timer, set for the next one that is due; none when nothing waits. Used from the UI thread.
/// </summary>
static class Outbox
{
    static readonly List<Draft> _all = new(); static readonly Dictionary<string, (int Tries, DateTimeOffset Next)> _again = new(); static DispatcherTimer? _timer; static bool _running, _more, _hooked; static Draft? _now; static Task? _busy;
    public static IReadOnlyList<Draft> All => _all;
    public static event Action? Changed;
    /// <summary>Something to tell the person: the words, the message, and whether it went out.</summary>
    public static event Action<string, Draft, bool>? Said;
    /// <summary>It's out (the server's draft can go, the original is marked as answered).</summary>
    public static event Action<Draft>? Sent;
    /// <summary>For the checks: when it looks again.</summary>
    internal static TimeSpan? Waits => _timer is { IsEnabled: true } t ? t.Interval : null;

    /// <summary>What was on its way when the app last ended.</summary>
    public static void Load(IEnumerable<Draft> kept)
    {
        foreach (var d in kept.Where(d => d.Out != MailOut.None && _all.All(x => x.Id != d.Id))) { if (d.Out == MailOut.Going) d.Out = MailOut.Unsure; _all.Add(d); } if (_all.Count == 0) return;
        foreach (var d in _all.Where(d => d.Out == MailOut.Unsure).ToList()) _ = Look(d); Tell(); Arm();
    }
    internal static void Forget() { _all.Clear(); _again.Clear(); _timer?.Stop(); _running = _more = false; _now = null; }

    /// <summary>Takes a message to send at a time. Fails when it can't be kept on disk (then it stays where it was).</summary>
    public static async Task Put(Draft d, DateTimeOffset at, bool later)
    {
        if (MailBase.Set.Accounts.FirstOrDefault(a => a.Id == d.AccountId) is { } a) d.MessageId ??= Drafts.NewId(Drafts.Sender(d, a).Address); d.Out = MailOut.Waiting; d.SendAt = at; d.Later = later; d.Why = null; d.Open = false; d.Unsaved = true;
        try { await Drafts.Keep(d); } catch { d.Out = MailOut.None; d.Open = true; throw; } if (!_all.Contains(d)) _all.Add(d); _again.Remove(d.Id); Tell(); Arm();
    }
    /// <summary>A change of mind. False: it's on its way already.</summary>
    public static async Task<bool> Take(Draft d)
    {
        if (d == _now || d.Out is MailOut.Going or MailOut.Filing || !_all.Contains(d)) return false; _all.Remove(d); d.Out = MailOut.None; d.SendAt = null; d.Later = false; d.Why = null; d.Open = d.Unsaved = true; Tell(); Arm(); await Drafts.Keep(d); return true;
    }
    public static async Task Now(Draft d) { if (!_all.Contains(d) || d == _now) return; if (d.Out is MailOut.Unsure or MailOut.Refused) d.Out = MailOut.Waiting; d.SendAt = DateTimeOffset.Now; d.Later = false; d.Why = null; _again.Remove(d.Id); await Drafts.Keep(d); Tell(); Arm(); }
    /// <summary>Gone for good: thrown away, or the person says it was sent.</summary>
    public static async Task Drop(Draft d) { if (d == _now) return; _all.Remove(d); _again.Remove(d.Id); await Drafts.Drop(d.Id); Tell(); Arm(); }

    static void Tell() { if (!_hooked) { _hooked = true; MailService.Woke += () => Dispatcher.UIThread.Post(() => { _again.Clear(); foreach (var d in _all.Where(d => d.Out == MailOut.Unsure).ToList()) _ = Look(d); Arm(); }); } MailService.Instance.Hold(_all.Count > 0); Changed?.Invoke(); }
    static DateTimeOffset Due(Draft d) { var t = d.Out == MailOut.Filing ? DateTimeOffset.MinValue : d.SendAt ?? DateTimeOffset.MinValue; return _again.TryGetValue(d.Id, out var a) && a.Next > t ? a.Next : t; }
    /// <summary>Sets the timer for the next one that is due. Offline there is none: the network coming back starts it.</summary>
    static void Arm()
    {
        _timer?.Stop(); var next = _all.Where(d => d.Out is MailOut.Waiting or MailOut.Filing).Select(Due).DefaultIfEmpty(DateTimeOffset.MaxValue).Min(); if (next == DateTimeOffset.MaxValue || !MailService.Online) return;
        var left = next - DateTimeOffset.Now; if (left <= TimeSpan.Zero) { Go(); return; } if (_timer is null) { _timer = new DispatcherTimer(DispatcherPriority.Background); _timer.Tick += (_, _) => { _timer.Stop(); Arm(); }; } _timer.Interval = left > TimeSpan.FromHours(12) ? TimeSpan.FromHours(12) : left + TimeSpan.FromMilliseconds(20); _timer.Start();
    }

    static async void Go()
    {
        if (_running) { _more = true; return; } _running = true; try
        {
            do
            {
                _more = false; foreach (var d in _all.Where(d => d.Out is MailOut.Waiting or MailOut.Filing && Due(d) <= DateTimeOffset.Now).ToList())
                {
                    if (!MailService.Online) break; if (!_all.Contains(d) || d.Out is not (MailOut.Waiting or MailOut.Filing)) continue; // (taken back meanwhile)
                    if (MailBase.Set.Accounts.FirstOrDefault(a => a.Id == d.AccountId) is not { } a) { await Stop(d, MailOut.Refused, "Its account isn't in Mail any more."); continue; }
                    _now = d; bool filing = d.Out == MailOut.Filing; Changed?.Invoke(); try
                    {
                        var work = Deliver(d, a, filing || _again.ContainsKey(d.Id)); _busy = work; bool filed = await work; if (!filing) { Sent?.Invoke(d); Said?.Invoke(filed ? "Sent" : "Sent. The copy for Sent follows.", d, true); } if (filed) { _all.Remove(d); _again.Remove(d.Id); } else Later(d);
                    }
                    catch (Exception e)
                    {
                        Log.Warn("Mail outbox: " + e.GetType().Name); if (e is MailUnsureException) { d.Why = MailService.Friendly(e); await Stop(d, MailOut.Unsure, d.Why); _ = Look(d); } else if (e is FileNotFoundException or DirectoryNotFoundException) await Stop(d, MailOut.Refused, "An attached file isn't there any more."); else if (Passing(e)) { d.Why = MailService.Friendly(e); Later(d); await Quietly(Drafts.Keep(d)); } else await Stop(d, MailOut.Refused, MailService.Friendly(e));
                    }
                    finally { _now = null; _busy = null; }
                }
            } while (_more);
        }
        finally { _running = false; Tell(); Arm(); }
    }
    static async Task Stop(Draft d, MailOut state, string why) { d.Out = state; d.Why = why; await Quietly(Drafts.Keep(d)); Said?.Invoke(state == MailOut.Unsure ? "It isn't certain whether a message was sent" : "A message couldn't be sent", d, false); }
    static async Task Quietly(Task t) { try { await t; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Outbox: " + e.GetType().Name); } }
    static void Later(Draft d) { int n = _again.TryGetValue(d.Id, out var a) ? a.Tries : 0; int[] min = [1, 2, 5, 15, 30, 60]; _again[d.Id] = (n + 1, DateTimeOffset.Now.AddMinutes(min[Math.Min(n, min.Length - 1)])); }
    /// <summary>Trouble that goes away by itself (no way to the server, "try again later"); a refusal doesn't.</summary>
    static bool Passing(Exception e) => e is MailOfflineException or System.Net.Sockets.SocketException or IOException or TimeoutException or OperationCanceledException or MailKit.ServiceNotConnectedException or SmtpProtocolException || e is SmtpCommandException s && (int)s.StatusCode is >= 400 and < 500;

    /// <summary>
    /// Sends one message, whatever thread this is on. True: out and filed. False: out, the copy for Sent is still missing. An exception: it's not
    /// out (<see cref="MailUnsureException"/>: nobody knows). Each step is on disk before the next one begins.
    /// </summary>
    internal static async Task<bool> Deliver(Draft d, MailAccount a, bool again)
    {
        var c = MailService.Instance.For(a); d.MessageId ??= Drafts.NewId(Drafts.Sender(d, a).Address); var m = await Task.Run(() => Drafts.Build(d, a)).ConfigureAwait(false);
        if (d.Out != MailOut.Filing)
        {
            var was = d.Out; d.Out = MailOut.Going; try { await Drafts.Keep(d).ConfigureAwait(false); await c.Submit(m, d.Original is null ? null : Drafts.Envelope(d, a)).ConfigureAwait(false); }
            catch (Exception e) { d.Out = e is MailUnsureException ? MailOut.Unsure : was; await Quietly(Drafts.Keep(d)).ConfigureAwait(false); throw; }
            d.Out = MailOut.Filing; await Quietly(Drafts.Keep(d)).ConfigureAwait(false); // (from here on nothing may look like "not sent")
        }
        try { await c.FileSent(m, again, d.MessageId, d.IdField).ConfigureAwait(false); } catch (Exception e) { Log.Warn("Mail: couldn't file a copy in Sent: " + e.GetType().Name); return false; }
        await Drafts.Drop(d.Id).ConfigureAwait(false); return true;
    }
    internal static void Adopt(Draft d) { if (!_all.Contains(d)) _all.Add(d); Later(d); Tell(); Arm(); }

    /// <summary>A message that may have gone: if it's in Sent, it did.</summary>
    static async Task Look(Draft d)
    {
        if (d.MessageId is not { } id || !MailService.Online || MailBase.Set.Accounts.FirstOrDefault(a => a.Id == d.AccountId) is not { } a) return;
        try { if (!await MailService.Instance.For(a).InSent(id, d.IdField) || d.Out != MailOut.Unsure || !_all.Contains(d)) return; } catch (Exception e) { Log.Info("Mail outbox: " + e.GetType().Name); return; }
        _all.Remove(d); await Drafts.Drop(d.Id); Sent?.Invoke(d); Said?.Invoke("It was sent after all: it's in Sent", d, true); Tell(); Arm();
    }

    /// <summary>The app is quitting: what was only held for a change of mind goes out now. What doesn't make it in time is kept and goes with the next start.</summary>
    public static void Finish(int most = 12_000)
    {
        try { _busy?.Wait(most); } catch (AggregateException) { } if (!MailService.Online) return; var due = _all.Where(d => d is { Out: MailOut.Waiting, Later: false } && d != _now && !_again.ContainsKey(d.Id)).ToList(); if (due.Count == 0) return; var accounts = MailBase.Set.Accounts.ToList();
        var t = Task.Run(async () => { foreach (var d in due) if (accounts.FirstOrDefault(a => a.Id == d.AccountId) is { } a) try { await Deliver(d, a, false); } catch (Exception e) { Log.Warn("Mail outbox: " + e.GetType().Name); } }); try { t.Wait(most); } catch (AggregateException) { }
    }
}
