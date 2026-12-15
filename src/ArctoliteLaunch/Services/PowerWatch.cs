using Arctolite.Core.Power;
using Arctolite.Platform;
using Windows.Networking.Connectivity;

namespace Arctolite.Services;

/// <summary>
/// The PC's power source, battery saver and metered-connection state as <see cref="PowerFacts"/> for the 3.18 power
/// policies (ticker stretching, background refresh, EcoQoS). Event-driven: Presence's power-setting notifications
/// (AC/DC, saver) and NetworkInformation.NetworkStatusChanged; nothing polls. Reading <see cref="Facts"/> never blocks
/// (battery state is one cheap kernel call, re-read at most every 30 s or when Windows says it changed; the network
/// cost is read on a worker thread). Anything unknown reads as "on AC, unmetered": the 3.17 behaviour.
/// </summary>
public static class PowerWatch
{
    static readonly object Gate = new();
    static bool _installed, _onBattery, _saverFlag, _metered, _batteryRead;
    static long _batteryAt;
    static PowerFacts _last = PowerFacts.Default;

    /// <summary>Raised (on any thread) when a fact changes.</summary>
    public static event Action? Changed;

    public static PowerFacts Facts
    {
        get
        {
            Ensure();
            ReadBatteryIfOld();
            bool compat = false;
            try { compat = UI.CompositedWindow.Compatibility || UI.Seen.Presence.Compatibility; } catch { }
            bool saver = _saverFlag;
            try { saver |= UI.Seen.Presence.EnergySaver; } catch { }
            return new PowerFacts { OnBattery = _onBattery, EnergySaver = saver, Metered = _metered, Compatibility = compat };
        }
    }

    static void Ensure()
    {
        lock (Gate)
        {
            if (_installed) return;
            _installed = true;
        }
        try
        {
            UI.Seen.Presence.SystemChanged += () => { _batteryAt = 0; Recheck(); };
            UI.Seen.Presence.EnergySaverChanged += (_, _) => Recheck();
        }
        catch (Exception ex) { Log.Info("Power watch (power events): " + ex.Message); }
        // WinRT network APIs off the UI thread (the first ticker starts during the launcher's start-up).
        Task.Run(() =>
        {
            try { NetworkInformation.NetworkStatusChanged += _ => ReadNetwork(); }
            catch (Exception ex) { Log.Info("Power watch (network events): " + ex.Message); }
            ReadNetwork();
        });
    }

    static void ReadBatteryIfOld()
    {
        long now = Environment.TickCount64;
        if (_batteryRead && now - _batteryAt < 30_000) return;
        _batteryAt = now;
        _batteryRead = true;
        try
        {
            if (Native.GetSystemPowerStatus(out var s))
            {
                // ACLineStatus 0 = offline (battery), 1 = online, 255 = unknown (treated as AC).
                _onBattery = s.ACLineStatus == 0;
                _saverFlag = s.SystemStatusFlag == 1;
            }
        }
        catch { }
    }

    static void ReadNetwork()
    {
        bool metered = false;
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            if (p is not null)
            {
                var cost = p.GetConnectionCost();
                metered = cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming || cost.OverDataLimit || cost.ApproachingDataLimit;
            }
        }
        catch { }
        _metered = metered;
        Recheck();
    }

    static void Recheck()
    {
        PowerFacts now;
        try { now = Facts; } catch { return; }
        bool changed;
        lock (Gate) { changed = now != _last; _last = now; }
        if (!changed) return;
        Log.Note($"Power: {(now.OnBattery ? "battery" : "AC")}{(now.EnergySaver ? ", saver" : "")}{(now.Metered ? ", metered" : "")}");
        try { Changed?.Invoke(); } catch (Exception ex) { Log.Warn("Power watch listener: " + ex.Message); }
    }
}
