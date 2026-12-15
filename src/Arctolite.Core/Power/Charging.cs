using System.Globalization;

namespace Arctolite.Core.Power;

/// <summary>What the battery is doing, worked out from one reading (see <see cref="Charging.Classify"/>).</summary>
public enum ChargeState { Unknown, NoBattery, Charging, Discharging, PluggedNotCharging, Full }

/// <summary>
/// Where the widget's watts come from, most to least complete. Shown to the user, because they mean different things:
/// only <see cref="AdapterEstimate"/> approximates what the charger delivers; <see cref="BatteryOnly"/> is just the part
/// going into the battery (the PC itself uses the rest).
/// </summary>
public enum WattSource
{
    None,
    /// <summary>Platform power (EMI system/PSys channel) + battery charge rate ≈ what the charger delivers.</summary>
    AdapterEstimate,
    /// <summary>Only the power going into the battery (Windows' battery charge rate).</summary>
    BatteryOnly,
    /// <summary>On battery: what the battery gives out (= what the PC uses).</summary>
    BatteryDischarge,
    /// <summary>No battery reading, but a platform power meter: what the PC uses.</summary>
    SystemOnly,
    /// <summary>
    /// 3.19.1: charging, but Windows reports no charge rate (null, 0 or "unknown" on some USB-C firmware), so the battery's
    /// share is worked out from how fast the remaining capacity rises (<see cref="CapacityTrend"/>). Shown as "≈ N W".
    /// </summary>
    ChargeLevelEstimate,
}

/// <summary>Windows.Devices.Power's BatteryReport.Status (Windows.System.Power.BatteryStatus), mirrored for Core.</summary>
public enum BatteryReportStatus { Unknown, NotPresent, Discharging, Idle, Charging }

/// <summary>What <see cref="Charging.Decide"/> concluded and which source settled it (logged on change, for support).</summary>
public readonly record struct ChargeDecision(ChargeState State, string Reason);

/// <summary>A USB Power Delivery contract (negotiated voltage × current). Windows has no user-mode API for it today, so
/// the reader leaves it null; kept so a future source shows up without UI changes.</summary>
public sealed record UsbPdContract(double Volts, double Amps)
{
    public double Watts => Volts * Amps;
}

/// <summary>One set of raw numbers from Windows (all optional: each source may be missing on a given PC).</summary>
public sealed record ChargingReading
{
    public DateTime At { get; init; }
    public bool BatteryPresent { get; init; }
    /// <summary>Plugged in (null: Windows didn't say).</summary>
    public bool? OnAc { get; init; }
    public double? RemainingMWh { get; init; }
    public double? FullMWh { get; init; }
    /// <summary>Power into the battery in mW: positive while charging, negative while discharging.</summary>
    public double? BatteryRateMW { get; init; }
    /// <summary>The platform's own power (EMI system/PSys channel) in mW, when such a meter exists.</summary>
    public double? SystemPowerMW { get; init; }
    /// <summary>The EMI channel that gave <see cref="SystemPowerMW"/> (diagnostics).</summary>
    public string? SystemChannel { get; init; }
    public UsbPdContract? Contract { get; init; }
    /// <summary>Charge level when the capacities are missing (0–100).</summary>
    public int? PercentHint { get; init; }
    /// <summary>AggregateBattery report's Status (Unknown when the WinRT call failed).</summary>
    public BatteryReportStatus ReportStatus { get; init; }
    /// <summary>CallNtPowerInformation(SystemBatteryState).Charging (the BATTERY_CHARGING flag), null when unread.</summary>
    public bool? KernelCharging { get; init; }
    /// <summary>CallNtPowerInformation(SystemBatteryState).Discharging, null when unread.</summary>
    public bool? KernelDischarging { get; init; }
    /// <summary>The kernel's own rate in mW (null when unread or BATTERY_UNKNOWN_RATE) — diagnostics and fallback.</summary>
    public double? KernelRateMW { get; init; }
    /// <summary>GetSystemPowerStatus BatteryFlag bit 8 ("charging"), null when unread or unknown (255).</summary>
    public bool? StatusFlagCharging { get; init; }
    /// <summary>Which API gave <see cref="BatteryRateMW"/> ("report", "kernel" or null) — diagnostics.</summary>
    public string? RateSource { get; init; }
    /// <summary>The WinRT battery report's error, if it threw (diagnostics).</summary>
    public string? ReportError { get; init; }

    /// <summary>One line of every raw value, for the log when the decision changes (no personal data).</summary>
    public string Describe() => string.Create(CultureInfo.InvariantCulture,
        $"ac={Fmt(OnAc)} report={ReportStatus}{(ReportError is null ? "" : " (error: " + ReportError + ")")} rate={Fmt(BatteryRateMW)}mW from {RateSource ?? "none"} "
        + $"kernelRate={Fmt(KernelRateMW)}mW kernelCharging={Fmt(KernelCharging)} kernelDischarging={Fmt(KernelDischarging)} flag8={Fmt(StatusFlagCharging)} "
        + $"remaining={Fmt(RemainingMWh)}mWh full={Fmt(FullMWh)}mWh pct={Fmt(Percent)} sys={Fmt(SystemPowerMW)}mW");

    static string Fmt(bool? b) => b is { } v ? (v ? "yes" : "no") : "?";
    static string Fmt(double? d) => d is { } v ? Math.Round(v).ToString(CultureInfo.InvariantCulture) : "?";
    static string Fmt(int? d) => d is { } v ? v.ToString(CultureInfo.InvariantCulture) : "?";

    public int? Percent => RemainingMWh is { } r && FullMWh is { } f && f > 0
        ? (int)Math.Round(Math.Clamp(100 * r / f, 0, 100))
        : PercentHint is { } p ? Math.Clamp(p, 0, 100) : null;
}

/// <summary>
/// The charging widget's rules (pure, unit-tested): classify a reading, pick the honest wattage, estimate the time to
/// full (smoothed, with a constant-voltage taper above 80 %) or the time left on battery, and format it all.
/// </summary>
public static class Charging
{
    /// <summary>Below this (mW) the battery is neither charging nor discharging (sensor noise).</summary>
    public const double IdleMilliwatts = 50;
    /// <summary>Above this charge, lithium cells switch to constant voltage and the charge rate falls.</summary>
    public const double TaperStart = 0.8;
    /// <summary>At 100 % the rate has fallen to this share of the full-speed rate (linear from <see cref="TaperStart"/>).</summary>
    public const double TaperEnd = 0.1;
    /// <summary>Estimates longer than this aren't shown (a trickle or a charge limit, not a real "time to full").</summary>
    public static readonly TimeSpan MaxEstimate = TimeSpan.FromHours(24);

    /// <summary>What the battery is doing (single reading, no capacity history).</summary>
    public static ChargeState Classify(ChargingReading r) => Decide(r).State;

    /// <summary>
    /// What the battery is doing, from every source in order (3.19.1: some USB-C firmware reports Status "Charging" with
    /// a charge rate of 0/null, which used to read as "Plugged in, not charging"):
    /// a clear charge rate → the battery report's Status → the kernel's BATTERY_CHARGING flag → GetSystemPowerStatus
    /// flag 8 → plugged in with the remaining capacity rising (<paramref name="capacityRising"/>). "Plugged in, not
    /// charging" only when plugged in and none of those says charging.
    /// </summary>
    public static ChargeDecision Decide(ChargingReading r, bool capacityRising = false)
    {
        if (!r.BatteryPresent) return new(ChargeState.NoBattery, "no battery");
        if (r.BatteryRateMW is { } rate)
        {
            if (rate > IdleMilliwatts) return new(ChargeState.Charging, $"charge rate +{Math.Round(rate)} mW ({r.RateSource ?? "?"})");
            if (rate < -IdleMilliwatts) return new(ChargeState.Discharging, $"charge rate {Math.Round(rate)} mW ({r.RateSource ?? "?"})");
        }
        if (r.ReportStatus == BatteryReportStatus.Charging) return new(ChargeState.Charging, "battery report status Charging");
        if (r.KernelCharging == true) return new(ChargeState.Charging, "kernel BATTERY_CHARGING flag");
        if (r.StatusFlagCharging == true) return new(ChargeState.Charging, "power status charging flag (8)");
        if (r.OnAc != false && capacityRising) return new(ChargeState.Charging, "charge level rising" + (r.OnAc == true ? " on AC" : ""));
        if (r.OnAc == true)
            return r.Percent is >= 99
                ? new(ChargeState.Full, "plugged in at the top")
                : new(ChargeState.PluggedNotCharging, "plugged in; no source says charging and the charge level isn't rising");
        if (r.OnAc == false) return new(ChargeState.Discharging, "AC offline");
        if (r.ReportStatus == BatteryReportStatus.Discharging || r.KernelDischarging == true)
            return new(ChargeState.Discharging, "discharging flag");
        return new(ChargeState.Unknown, "no usable source");
    }

    /// <summary>
    /// Fixes the sign of a charge rate where firmware reports magnitudes only: positive while a source says
    /// discharging becomes negative and vice versa. Null for Windows' BATTERY_UNKNOWN_RATE (0x80000000) or non-finite.
    /// </summary>
    public static double? NormalizeRate(double? rate, bool? charging, bool? discharging)
    {
        if (rate is not { } x || !double.IsFinite(x) || x == int.MinValue || x == 0x80000000u) return null;
        if (discharging == true && charging != true && x > 0) return -x;
        if (charging == true && discharging != true && x < 0) return -x;
        return x;
    }

    /// <summary>
    /// The wattage to show and what it is. Plugged in with a platform meter: platform power + charge rate (≈ the
    /// charger's output). Plugged in without one: only the battery's share (or nothing when it isn't charging). On
    /// battery: the battery's discharge rate.
    /// </summary>
    public static (WattSource Source, double Watts) PickWatts(ChargingReading r, ChargeState state, double? derivedRateMW = null)
    {
        double? measured = r.BatteryRateMW is { } m && m > IdleMilliwatts ? m : null;
        double? derived = derivedRateMW is { } d0 && d0 > IdleMilliwatts && double.IsFinite(d0) ? d0 : null;
        double rateW = (measured ?? 0) / 1000;
        double? sysW = r.SystemPowerMW is { } s && s >= 0 && double.IsFinite(s) ? s / 1000 : null;
        switch (state)
        {
            case ChargeState.Charging:
                if (sysW is { } a) return (WattSource.AdapterEstimate, a + (measured ?? derived ?? 0) / 1000);
                if (measured is { } mw) return (WattSource.BatteryOnly, mw / 1000);
                if (derived is { } dw) return (WattSource.ChargeLevelEstimate, dw / 1000);
                return (WattSource.None, 0);
            case ChargeState.Full:
            case ChargeState.PluggedNotCharging:
                if (sysW is { } b) return (WattSource.AdapterEstimate, b + Math.Max(0, rateW));
                return (WattSource.None, 0);
            case ChargeState.Discharging:
                if (r.BatteryRateMW is { } d && d < -IdleMilliwatts) return (WattSource.BatteryDischarge, -d / 1000);
                if (sysW is { } c) return (WattSource.SystemOnly, c);
                return (WattSource.None, 0);
            case ChargeState.NoBattery:
                if (sysW is { } e) return (WattSource.SystemOnly, e);
                return (WattSource.None, 0);
            default:
                return (WattSource.None, 0);
        }
    }

    /// <summary>The share of the full-speed rate the battery accepts at charge level <paramref name="p"/> (0–1).</summary>
    public static double TaperFactor(double p)
    {
        p = Math.Clamp(p, 0, 1);
        if (p <= TaperStart) return 1;
        return 1 - (1 - TaperEnd) * (p - TaperStart) / (1 - TaperStart);
    }

    /// <summary>
    /// Time until full at <paramref name="rateMW"/> (the current, smoothed charge rate), with the rate falling linearly
    /// from 80 % to 10 % of full speed at 100 %. If the battery is already above 80 % the measured rate is taken as
    /// already tapered. Null when it can't be told (no rate, no capacity) or would be over a day.
    /// </summary>
    public static TimeSpan? TimeToFull(double remainingMWh, double fullMWh, double rateMW)
    {
        if (!(fullMWh > 0) || !(rateMW > IdleMilliwatts) || !double.IsFinite(remainingMWh)) return null;
        double p0 = Math.Clamp(remainingMWh / fullMWh, 0, 1);
        if (p0 >= 1) return TimeSpan.Zero;
        double fullSpeed = rateMW / TaperFactor(p0); // the rate below 80 %
        double hours = 0, from = p0;
        if (p0 < TaperStart)
        {
            hours += (TaperStart - p0) * fullMWh / fullSpeed;
            from = TaperStart;
        }
        // ∫ full·dp / (fullSpeed·f(p)) with f linear: (full / (k·fullSpeed)) · ln(f(from) / f(1)).
        double k = (1 - TaperEnd) / (1 - TaperStart);
        hours += fullMWh / (k * fullSpeed) * Math.Log(TaperFactor(from) / TaperEnd);
        if (!double.IsFinite(hours) || hours < 0) return null;
        var t = TimeSpan.FromHours(hours);
        return t > MaxEstimate ? null : t;
    }

    /// <summary>Time left on battery at <paramref name="drainMW"/> (positive, smoothed). Null when unknown or over a day.</summary>
    public static TimeSpan? TimeLeft(double remainingMWh, double drainMW)
    {
        if (!(drainMW > IdleMilliwatts) || !(remainingMWh >= 0)) return null;
        var t = TimeSpan.FromHours(remainingMWh / drainMW);
        return t > MaxEstimate ? null : t;
    }

    /// <summary>"42 W", "7.5 W", "0 W".</summary>
    public static string FormatWatts(double watts, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        double w = Math.Abs(watts);
        if (!double.IsFinite(w) || w < 0.05) return "0 W";
        return w < 10 ? w.ToString("0.0", culture) + " W" : Math.Round(w).ToString("0", culture) + " W";
    }

    /// <summary>"1 h 12 min", "45 min", "3 h", "under a minute".</summary>
    public static string FormatDuration(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return "under a minute";
        int mins = (int)Math.Round(t.TotalMinutes);
        int h = mins / 60, m = mins % 60;
        if (h == 0) return $"{m} min";
        return m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    /// <summary>The big line: "Charging at 42 W", "Battery charging at 18 W", "Using 9.5 W", "Fully charged"…</summary>
    public static string Headline(ChargeState state, WattSource source, double watts, CultureInfo? culture = null)
    {
        string w = FormatWatts(watts, culture);
        return (state, source) switch
        {
            (_, WattSource.AdapterEstimate) when state == ChargeState.Charging => $"Charging at {w}",
            (_, WattSource.AdapterEstimate) => $"Plugged in, using {w}",
            (_, WattSource.BatteryOnly) => $"Battery charging at {w}",
            (_, WattSource.ChargeLevelEstimate) => $"Charging at ≈ {w}",
            (_, WattSource.BatteryDischarge) => $"On battery, using {w}",
            (_, WattSource.SystemOnly) => $"Using {w}",
            (ChargeState.Full, _) => "Fully charged",
            (ChargeState.PluggedNotCharging, _) => "Plugged in, not charging",
            (ChargeState.Charging, _) => "Charging",
            (ChargeState.Discharging, _) => "On battery",
            (ChargeState.NoBattery, _) => "No battery",
            _ => "Battery status unknown",
        };
    }

    /// <summary>What the number measures, in plain words (shown under it, so nobody mistakes the battery's share for the charger's watts).</summary>
    public static string SourceNote(WattSource source) => source switch
    {
        WattSource.AdapterEstimate => "Estimated charger power: the PC's own use plus what goes into the battery",
        WattSource.BatteryOnly => "Power going into the battery only; the PC uses more on top",
        WattSource.BatteryDischarge => "What the battery is giving out",
        WattSource.SystemOnly => "What the PC is using",
        WattSource.ChargeLevelEstimate => "≈ estimated from charge level: Windows isn't reporting a charge rate (battery share only)",
        _ => "Windows isn't reporting a charge rate",
    };

    /// <summary>The note while charging with no watts yet (no rate from Windows, charge-level estimate still warming up).</summary>
    public static string PendingNote(ChargeState state) => state == ChargeState.Charging
        ? "Windows isn't reporting a charge rate; estimating it from the charge level (about a minute)"
        : "";

    /// <summary>The time line: "Full in 1 h 12 min", "Fully charged", "3 h 5 min left", or null when unknown.</summary>
    public static string? TimeLine(ChargeState state, TimeSpan? estimate) => state switch
    {
        ChargeState.Full => "Fully charged",
        ChargeState.Charging when estimate is { } t => t == TimeSpan.Zero ? "Fully charged" : "Full in " + FormatDuration(t),
        ChargeState.Charging => "Working out the time to full…",
        ChargeState.Discharging when estimate is { } t => FormatDuration(t) + " left",
        ChargeState.PluggedNotCharging => "Not charging (charge limit or charger too weak)",
        _ => null,
    };

    /// <summary>"Charger: 65 W USB-C (20 V · 3.25 A)".</summary>
    public static string ContractLine(UsbPdContract c, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return $"Charger: {Math.Round(c.Watts).ToString("0", culture)} W USB-C ({c.Volts.ToString("0.##", culture)} V · {c.Amps.ToString("0.##", culture)} A)";
    }

    /// <summary>
    /// How often to read while the widget is on screen: 3 s with a platform meter on AC (its power is a difference of
    /// two energy readings), 5 s on AC, 30 s on battery (Windows' ReportUpdated event covers changes in between).
    /// </summary>
    public static TimeSpan PollInterval(bool onAc, bool hasMeter) =>
        !onAc ? TimeSpan.FromSeconds(30) : hasMeter ? TimeSpan.FromSeconds(3) : TimeSpan.FromSeconds(5);
}

/// <summary>
/// An exponential moving average over time (time constant <see cref="Tau"/>, default 90 s) for the charge or drain
/// rate behind the time estimates, so "Full in …" doesn't jump with every reading. Starts over when the state changes
/// (plugged in / unplugged) or after a long gap (the widget was hidden).
/// </summary>
public sealed class RateSmoother
{
    public TimeSpan Tau { get; init; } = TimeSpan.FromSeconds(90);
    public TimeSpan MaxGap { get; init; } = TimeSpan.FromMinutes(5);
    double _value;
    DateTime _at;
    ChargeState _state;
    bool _has;

    public double? Value => _has ? _value : null;

    public double Add(DateTime at, double value, ChargeState state)
    {
        if (!double.IsFinite(value)) return _value;
        if (!_has || state != _state || at < _at || at - _at > MaxGap)
        {
            _has = true;
            _value = value;
        }
        else
        {
            double dt = (at - _at).TotalSeconds;
            double alpha = 1 - Math.Exp(-dt / Math.Max(1, Tau.TotalSeconds));
            _value += alpha * (value - _value);
        }
        _at = at;
        _state = state;
        return _value;
    }

    public void Reset() => _has = false;
}

/// <summary>
/// 3.19.1: the battery's charge rate worked out from its remaining capacity over time, for firmware that reports
/// "charging" with no (or a zero) rate. Capacity often comes in coarse steps (e.g. 1 % ≈ 500 mWh), so the rate is taken
/// between the moments the value <em>changed</em> (step edges), which is exact whatever the poll phase; with one step so
/// far it is the rise since the first sample (needs ≥ 60 s). When no step comes for longer than the usual step interval
/// the rate decays (charging slowed or stopped). Starts over on plug/unplug, a drop, a long gap or the clock going back.
/// </summary>
public sealed class CapacityTrend
{
    public TimeSpan MinSpan { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan SingleStepSpan { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Edges older than this are forgotten (so "rising" means rising recently).</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan MaxGap { get; init; } = TimeSpan.FromMinutes(5);
    /// <summary>Faster than this isn't a laptop battery (bad data).</summary>
    public const double MaxPlausibleMW = 250_000;

    (DateTime At, double MWh)? _base, _last;
    readonly List<(DateTime At, double MWh)> _edges = new();
    DateTime? _lastDrop;
    bool? _onAc;

    public void Reset()
    {
        _base = _last = null;
        _edges.Clear();
        _lastDrop = null;
    }

    public void Add(DateTime at, double? remainingMWh, bool? onAc)
    {
        if (remainingMWh is not { } v || !double.IsFinite(v) || v < 0) return;
        if (_last is not { } last || onAc != _onAc || at < last.At || at - last.At > MaxGap)
        {
            Reset();
            _onAc = onAc;
            _base = _last = (at, v);
            return;
        }
        if (v < last.MWh)
        {
            // Going down: not charging (or jitter at a plateau). Start over from here, and remember it so a single
            // step back up isn't taken as "rising".
            _edges.Clear();
            _base = (at, v);
            _lastDrop = at;
        }
        else if (v > last.MWh) _edges.Add((at, v));
        _last = (at, v);
        while (_edges.Count > 0 && at - _edges[0].At > Window)
        {
            _base = _edges[0];
            _edges.RemoveAt(0);
        }
        if (_lastDrop is { } d && at - d > Window) _lastDrop = null;
    }

    /// <summary>The remaining capacity has gone up recently (two steps, or one with no drop in the window).</summary>
    public bool Rising => _edges.Count >= 2 || (_edges.Count == 1 && _lastDrop is null);

    /// <summary>The charge rate in mW as of the last sample, or null when it can't be told yet.</summary>
    public double? RateMW
    {
        get
        {
            if (!Rising || _base is not { } b || _last is not { } now) return null;
            double? rate = null;
            if (_edges.Count >= 2)
            {
                var (t0, v0) = _edges[0];
                var (tn, vn) = _edges[^1];
                var dt = tn - t0;
                if (dt >= MinSpan)
                {
                    rate = (vn - v0) / dt.TotalHours;
                    var interval = dt / (_edges.Count - 1);
                    var since = now.At - tn;
                    if (since > interval) rate = Math.Min(rate.Value, (vn - v0) / (_edges.Count - 1) / since.TotalHours);
                }
            }
            if (rate is null)
            {
                var span = now.At - b.At;
                if (span < (_edges.Count >= 2 ? MinSpan : SingleStepSpan)) return null;
                rate = (now.MWh - b.MWh) / span.TotalHours;
            }
            return rate is { } x && double.IsFinite(x) && x > Charging.IdleMilliwatts && x < MaxPlausibleMW ? x : null;
        }
    }
}

/// <summary>The last <see cref="Window"/> of watt readings for the widget's sparkline (oldest first).</summary>
public sealed class WattHistory
{
    readonly List<(DateTime At, double Watts)> _items = new();
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(15);
    public const int MaxPoints = 1200;

    public int Count => _items.Count;

    public void Add(DateTime at, double watts)
    {
        if (!double.IsFinite(watts)) return;
        if (_items.Count > 0 && at < _items[^1].At) _items.Clear(); // the clock went back
        _items.Add((at, Math.Max(0, watts)));
        Trim(at);
        if (_items.Count > MaxPoints) _items.RemoveRange(0, _items.Count - MaxPoints);
    }

    public void Clear() => _items.Clear();

    void Trim(DateTime now)
    {
        var from = now - Window;
        int drop = 0;
        while (drop < _items.Count && _items[drop].At < from) drop++;
        if (drop > 0) _items.RemoveRange(0, drop);
    }

    /// <summary>
    /// Points for a <paramref name="width"/>×<paramref name="height"/> chart, the right edge being <paramref name="now"/>
    /// and the left edge <see cref="Window"/> ago; the top is the larger of the highest reading and
    /// <paramref name="minTop"/> watts (so a flat line doesn't fill the chart).
    /// </summary>
    public IReadOnlyList<(double X, double Y)> Points(DateTime now, double width, double height, double minTop = 10)
    {
        Trim(now);
        var pts = new List<(double, double)>(_items.Count);
        if (_items.Count == 0 || width <= 0 || height <= 0) return pts;
        double top = Math.Max(minTop, _items.Max(i => i.Watts)) * 1.1;
        double span = Window.TotalSeconds;
        foreach (var (at, w) in _items)
        {
            double x = width * (1 - Math.Clamp((now - at).TotalSeconds / span, 0, 1));
            double y = height - height * Math.Clamp(w / top, 0, 1);
            pts.Add((x, y));
        }
        return pts;
    }

    public double Max => _items.Count == 0 ? 0 : _items.Max(i => i.Watts);
}

/// <summary>
/// Picks the EMI channel that measures the whole platform (Intel PSys) out of an energy meter's channel names. Package,
/// core, graphics and memory rails (RAPL PKG/PP0/PP1/DRAM) are only parts of the PC, so they never count.
/// </summary>
public static class EmiChannels
{
    public static int FindSystemChannel(IReadOnlyList<string> names)
    {
        for (int i = 0; i < names.Count; i++)
            if (IsSystem(names[i])) return i;
        return -1;
    }

    public static bool IsSystem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.ToUpperInvariant();
        // Parts of the PC, never the whole platform.
        foreach (var part in new[] { "PKG", "PACKAGE_ENERGY", "PP0", "PP1", "DRAM", "CORE", "GFX", "GPU", "UNCORE", "CPU", "SOC" })
            if (n.EndsWith(part, StringComparison.Ordinal) || n.Contains("_" + part + "_", StringComparison.Ordinal)) return false;
        return n.Contains("PSYS", StringComparison.Ordinal) || n.Contains("PLATFORM", StringComparison.Ordinal)
            || n.EndsWith("_SYS", StringComparison.Ordinal) || n == "SYS" || n == "SYSTEM" || n.EndsWith("_SYSTEM", StringComparison.Ordinal);
    }

    /// <summary>Average power in mW between two readings of an energy counter (picowatt-hours, 100 ns ticks); null if unusable.</summary>
    public static double? AveragePowerMW(ulong energyPWh0, ulong time0, ulong energyPWh1, ulong time1)
    {
        if (time1 <= time0 || energyPWh1 < energyPWh0) return null;
        double hours = (time1 - time0) / 1e7 / 3600;
        if (hours < 0.2 / 3600) return null; // under 0.2 s: too noisy
        double mWh = (energyPWh1 - energyPWh0) / 1e9; // pWh → mWh
        double mw = mWh / hours;
        return double.IsFinite(mw) && mw < 1_000_000 ? mw : null;
    }
}
