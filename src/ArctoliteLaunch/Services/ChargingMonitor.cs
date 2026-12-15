using Arctolite.Core.Power;

namespace Arctolite.Services;

/// <summary>
/// The Charging widget's live numbers (3.19). No timer of its own: a widget on screen calls <see cref="Touch"/> from
/// Home's once-a-second widget tick (which only runs while Home and the widget can be seen), and a read is started on
/// a worker thread when one is due (<see cref="Charging.PollInterval"/>: 3–5 s on AC, 30 s on battery) or when Windows
/// says something changed (the aggregate battery's ReportUpdated, PowerWatch's AC/DC events). The battery event is
/// only subscribed while a widget has touched it in the last few seconds, so nothing runs while Home is hidden.
/// </summary>
public static class ChargingMonitor
{
    /// <summary>Everything the widget draws, worked out from the latest reading.</summary>
    public sealed record View(ChargingReading Reading, ChargeState State, WattSource Source, double Watts, TimeSpan? Estimate, int? Percent, int Version);

    static readonly object Gate = new();
    static readonly WattHistory History = new();
    static readonly RateSmoother Smoother = new();
    static readonly CapacityTrend Trend = new();
    static string? _loggedKey;
    static ChargeState? _loggedState;
    static long _loggedAt = long.MinValue / 2;
    static View? _current;
    static long _lastTouch, _lastRead;
    static int _busy, _version;
    static volatile bool _dirty = true;
    static bool _powerHooked, _batteryHooked;
    static Windows.Devices.Power.Battery? _aggregate;
    const long Linger = 8_000;

    /// <summary>The latest numbers (null until the first read finishes).</summary>
    public static View? Current { get { lock (Gate) return _current; } }

    /// <summary>Sparkline points for a chart of this size (last 15 minutes).</summary>
    public static IReadOnlyList<(double X, double Y)> Graph(double width, double height)
    {
        lock (Gate) return History.Points(DateTime.Now, width, height);
    }

    /// <summary>A widget on screen wants fresh numbers: reads on a worker thread when one is due. Cheap; call every tick.</summary>
    public static void Touch()
    {
        long now = Environment.TickCount64;
        Interlocked.Exchange(ref _lastTouch, now);
        HookPower();
        var v = Current;
        bool onAc = v?.Reading.OnAc ?? true;
        long due = (long)Charging.PollInterval(onAc, ChargingReader.HasMeter).TotalMilliseconds;
        if (!_dirty && now - Interlocked.Read(ref _lastRead) < due) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        _dirty = false;
        Interlocked.Exchange(ref _lastRead, now);
        Task.Run(ReadOnce);
    }

    static async Task ReadOnce()
    {
        try
        {
            HookBattery();
            var r = ChargingReader.Read();
            // The meter's power is the difference of two readings: the very first read has none, so take a second one
            // a moment later rather than showing "battery only" for a few seconds.
            if (ChargingReader.HasMeter && r.SystemPowerMW is null)
            {
                await Task.Delay(1000).ConfigureAwait(false);
                r = ChargingReader.Read();
            }
            string? logLine = null;
            lock (Gate)
            {
                // State from every source in order, then (charging but no rate from Windows) the rate from how fast
                // the remaining capacity rises.
                Trend.Add(r.At, r.RemainingMWh, r.OnAc);
                var decision = Charging.Decide(r, Trend.Rising);
                var state = decision.State;
                double? derived = state == ChargeState.Charging && !(r.BatteryRateMW > Charging.IdleMilliwatts) ? Trend.RateMW : null;
                var (source, watts) = Charging.PickWatts(r, state, derived);
                TimeSpan? estimate = null;
                double rate = r.BatteryRateMW ?? 0;
                double chargeRate = rate > Charging.IdleMilliwatts ? rate : derived ?? 0;
                if (state == ChargeState.Charging && chargeRate > 0 && r.RemainingMWh is { } rem && r.FullMWh is { } full)
                    estimate = Charging.TimeToFull(rem, full, Smoother.Add(r.At, chargeRate, state));
                else if (state == ChargeState.Discharging && r.RemainingMWh is { } left && rate < 0)
                    estimate = Charging.TimeLeft(left, Smoother.Add(r.At, -rate, state));
                else if (state != ChargeState.Charging)
                    Smoother.Reset();
                if (source != WattSource.None) History.Add(r.At, watts);
                _current = new View(r, state, source, watts, estimate, r.Percent, ++_version);

                // Once per change of state/reason/source (not every read), so a user can send the log if it's wrong.
                string key = $"{state}|{source}|" + new string(decision.Reason.Where(c => !char.IsDigit(c)).ToArray());
                // Rate-limited too: a rate hovering at the idle threshold would otherwise flip the reason every read.
                long nowMs = Environment.TickCount64;
                if (key != _loggedKey && nowMs - _loggedAt > (state != _loggedState ? 10_000 : 60_000))
                {
                    _loggedKey = key;
                    _loggedState = state;
                    _loggedAt = nowMs;
                    logLine = ($"Charging widget: {state} ({decision.Reason}); watts {source}" + (derived is { } dv ? $" ≈{Math.Round(dv)} mW from charge level" : "")
                        + "; " + r.Describe());
                }
            }
            if (logLine is not null) Log.Note(logLine); // outside the lock (file write)
        }
        catch (Exception ex) { Log.Info("Charging monitor: " + ex.Message); }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    static bool Wanted => Environment.TickCount64 - Interlocked.Read(ref _lastTouch) < Linger;

    static void HookPower()
    {
        if (_powerHooked) return;
        _powerHooked = true;
        // Plugged in or unplugged: read again at the next tick (only acted on while a widget is ticking).
        try { PowerWatch.Changed += () => _dirty = true; }
        catch (Exception ex) { Log.Info("Charging monitor (power events): " + ex.Message); }
    }

    /// <summary>Worker thread only (WinRT). Subscribes while wanted; the handler lets go once nobody is looking.</summary>
    static void HookBattery()
    {
        lock (Gate)
        {
            if (_batteryHooked) return;
            try
            {
                _aggregate = Windows.Devices.Power.Battery.AggregateBattery;
                _aggregate.ReportUpdated += OnReport;
                _batteryHooked = true;
            }
            catch (Exception ex) { Log.Info("Charging monitor (battery events): " + ex.Message); _batteryHooked = true; /* don't retry every read */ }
        }
    }

    static void OnReport(Windows.Devices.Power.Battery sender, object args)
    {
        if (!Wanted)
        {
            // Home or the widget is hidden: stop listening until a widget asks again.
            lock (Gate)
            {
                try { if (_aggregate is not null) _aggregate.ReportUpdated -= OnReport; } catch { }
                _aggregate = null;
                _batteryHooked = false;
            }
            return;
        }
        _dirty = true; // picked up by the next widget tick (within a second), which reads on a worker thread
    }
}
