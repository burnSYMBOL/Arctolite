using System.Globalization;
using Arctolite.Core.Power;
using Xunit;

namespace Arctolite.Tests;

public class ChargingTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly DateTime T0 = new(2026, 12, 8, 10, 0, 0);

    static ChargingReading R(double? rate, bool? ac = true, double rem = 30_000, double full = 60_000, double? sys = null, bool battery = true) =>
        new() { At = T0, BatteryPresent = battery, OnAc = ac, RemainingMWh = rem, FullMWh = full, BatteryRateMW = rate, SystemPowerMW = sys };

    // ── classification ──

    [Fact] public void Charging_when_rate_positive() => Assert.Equal(ChargeState.Charging, Charging.Classify(R(20_000)));
    [Fact] public void Discharging_when_rate_negative() => Assert.Equal(ChargeState.Discharging, Charging.Classify(R(-8_000, ac: false)));
    [Fact] public void Plugged_not_charging_when_idle_on_ac() => Assert.Equal(ChargeState.PluggedNotCharging, Charging.Classify(R(0, rem: 48_000)));
    [Fact] public void Full_when_idle_on_ac_at_top() => Assert.Equal(ChargeState.Full, Charging.Classify(R(10, rem: 59_900)));
    [Fact] public void Noise_is_not_charging() => Assert.Equal(ChargeState.Discharging, Charging.Classify(R(30, ac: false)));
    [Fact] public void No_battery() => Assert.Equal(ChargeState.NoBattery, Charging.Classify(R(null, battery: false)));
    [Fact] public void Unknown_without_rate_or_ac() => Assert.Equal(ChargeState.Unknown, Charging.Classify(R(null, ac: null)));

    // ── data-source selection ──

    [Fact]
    public void Meter_plus_charge_rate_is_the_adapter_estimate()
    {
        var r = R(25_000, sys: 12_000);
        var (src, w) = Charging.PickWatts(r, Charging.Classify(r));
        Assert.Equal(WattSource.AdapterEstimate, src);
        Assert.Equal(37, w, 3);
    }

    [Fact]
    public void Without_meter_only_the_battery_share_is_shown()
    {
        var r = R(25_000);
        var (src, w) = Charging.PickWatts(r, Charging.Classify(r));
        Assert.Equal(WattSource.BatteryOnly, src);
        Assert.Equal(25, w, 3);
    }

    [Fact]
    public void Full_with_meter_shows_system_draw_from_the_charger()
    {
        var r = R(0, rem: 60_000, sys: 9_000);
        var (src, w) = Charging.PickWatts(r, Charging.Classify(r));
        Assert.Equal(WattSource.AdapterEstimate, src);
        Assert.Equal(9, w, 3);
    }

    [Fact]
    public void Full_without_meter_has_no_watts()
    {
        var r = R(0, rem: 60_000);
        Assert.Equal(WattSource.None, Charging.PickWatts(r, Charging.Classify(r)).Source);
    }

    [Fact]
    public void On_battery_shows_the_drain()
    {
        var r = R(-11_500, ac: false, sys: 99_000);
        var (src, w) = Charging.PickWatts(r, Charging.Classify(r));
        Assert.Equal(WattSource.BatteryDischarge, src);
        Assert.Equal(11.5, w, 3);
    }

    [Fact]
    public void Desktop_with_meter_shows_system_use()
    {
        var r = R(null, ac: true, sys: 45_000, battery: false);
        Assert.Equal((WattSource.SystemOnly, 45.0), Charging.PickWatts(r, Charging.Classify(r)));
    }

    // ── taper and time to full ──

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(0.8, 1)]
    [InlineData(0.9, 0.55)]
    [InlineData(1.0, 0.1)]
    public void Taper_is_linear_from_80_to_100(double p, double f) => Assert.Equal(f, Charging.TaperFactor(p), 6);

    [Fact]
    public void Time_to_full_below_80_adds_taper()
    {
        // 60 Wh battery at 50 %, 30 W: 0.3·60/30 = 0.6 h to 80 %, then 60/(4.5·30)·ln(10) ≈ 1.0234 h.
        var t = Charging.TimeToFull(30_000, 60_000, 30_000)!.Value;
        Assert.Equal(0.6 + 60.0 / (4.5 * 30) * Math.Log(10), t.TotalHours, 4);
    }

    [Fact]
    public void Time_to_full_above_80_treats_rate_as_already_tapered()
    {
        // At 90 % the factor is 0.55, so 11 W measured means 20 W full speed.
        var t = Charging.TimeToFull(54_000, 60_000, 11_000)!.Value;
        Assert.Equal(60.0 / (4.5 * 20) * Math.Log(0.55 / 0.1), t.TotalHours, 4);
    }

    [Fact]
    public void Taper_makes_it_longer_than_linear()
    {
        var t = Charging.TimeToFull(30_000, 60_000, 30_000)!.Value;
        Assert.True(t.TotalHours > 1.0); // linear would be 30 Wh / 30 W = 1 h
    }

    [Fact] public void Full_battery_needs_no_time() => Assert.Equal(TimeSpan.Zero, Charging.TimeToFull(60_000, 60_000, 5_000));
    [Fact] public void No_rate_no_estimate() => Assert.Null(Charging.TimeToFull(30_000, 60_000, 0));
    [Fact] public void No_capacity_no_estimate() => Assert.Null(Charging.TimeToFull(30_000, 0, 20_000));
    [Fact] public void Trickle_is_not_an_estimate() => Assert.Null(Charging.TimeToFull(1_000, 60_000, 60));
    [Fact] public void Time_left_on_battery() => Assert.Equal(3, Charging.TimeLeft(30_000, 10_000)!.Value.TotalHours, 6);

    // ── smoothing ──

    [Fact]
    public void Smoother_starts_at_first_value_and_moves_by_time_constant()
    {
        var s = new RateSmoother { Tau = TimeSpan.FromSeconds(90) };
        Assert.Equal(30, s.Add(T0, 30, ChargeState.Charging));
        double v = s.Add(T0.AddSeconds(90), 60, ChargeState.Charging);
        Assert.Equal(30 + (1 - Math.Exp(-1)) * 30, v, 6);
    }

    [Fact]
    public void Smoother_restarts_on_state_change_and_long_gaps()
    {
        var s = new RateSmoother();
        s.Add(T0, 30, ChargeState.Charging);
        Assert.Equal(8, s.Add(T0.AddSeconds(5), 8, ChargeState.Discharging));
        Assert.Equal(20, s.Add(T0.AddMinutes(30), 20, ChargeState.Discharging));
    }

    [Fact]
    public void Smoother_damps_a_spike()
    {
        var s = new RateSmoother();
        for (int i = 0; i < 20; i++) s.Add(T0.AddSeconds(5 * i), 30, ChargeState.Charging);
        double v = s.Add(T0.AddSeconds(100), 90, ChargeState.Charging);
        Assert.InRange(v, 30, 36);
    }

    // ── formatting ──

    [Theory]
    [InlineData(42.4, "42 W")]
    [InlineData(65, "65 W")]
    [InlineData(7.46, "7.5 W")]
    [InlineData(-12.6, "13 W")]
    [InlineData(0.01, "0 W")]
    [InlineData(double.NaN, "0 W")]
    public void Watts(double w, string expected) => Assert.Equal(expected, Charging.FormatWatts(w, Inv));

    [Theory]
    [InlineData(72, "1 h 12 min")]
    [InlineData(45, "45 min")]
    [InlineData(180, "3 h")]
    [InlineData(0.5, "under a minute")]
    public void Durations(double minutes, string expected) => Assert.Equal(expected, Charging.FormatDuration(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Headlines_say_what_is_measured()
    {
        Assert.Equal("Charging at 42 W", Charging.Headline(ChargeState.Charging, WattSource.AdapterEstimate, 42, Inv));
        Assert.Equal("Battery charging at 18 W", Charging.Headline(ChargeState.Charging, WattSource.BatteryOnly, 18, Inv));
        Assert.Equal("On battery, using 9.5 W", Charging.Headline(ChargeState.Discharging, WattSource.BatteryDischarge, 9.5, Inv));
        Assert.Equal("Fully charged", Charging.Headline(ChargeState.Full, WattSource.None, 0, Inv));
        Assert.Equal("Plugged in, not charging", Charging.Headline(ChargeState.PluggedNotCharging, WattSource.None, 0, Inv));
    }

    [Fact]
    public void Time_lines()
    {
        Assert.Equal("Full in 1 h 12 min", Charging.TimeLine(ChargeState.Charging, TimeSpan.FromMinutes(72)));
        Assert.Equal("Fully charged", Charging.TimeLine(ChargeState.Full, null));
        Assert.Equal("2 h left", Charging.TimeLine(ChargeState.Discharging, TimeSpan.FromHours(2)));
        Assert.Null(Charging.TimeLine(ChargeState.Discharging, null));
    }

    [Fact]
    public void Contract_line() => Assert.Equal("Charger: 65 W USB-C (20 V · 3.25 A)", Charging.ContractLine(new UsbPdContract(20, 3.25), Inv));

    [Fact]
    public void Poll_intervals()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), Charging.PollInterval(true, true));
        Assert.Equal(TimeSpan.FromSeconds(5), Charging.PollInterval(true, false));
        Assert.Equal(TimeSpan.FromSeconds(30), Charging.PollInterval(false, true));
    }

    // ── EMI ──

    [Theory]
    [InlineData("RAPL_Package0_PSYS", true)]
    [InlineData("PSYS", true)]
    [InlineData("Platform", true)]
    [InlineData("RAPL_Package0_PKG", false)]
    [InlineData("RAPL_Package0_PP0", false)]
    [InlineData("RAPL_Package0_PP1", false)]
    [InlineData("RAPL_Package0_DRAM", false)]
    [InlineData("", false)]
    public void System_channel(string name, bool expected) => Assert.Equal(expected, EmiChannels.IsSystem(name));

    [Fact]
    public void Finds_psys_among_rapl_channels() =>
        Assert.Equal(2, EmiChannels.FindSystemChannel(new[] { "RAPL_Package0_PKG", "RAPL_Package0_PP0", "RAPL_Package0_PSYS" }));

    [Fact]
    public void Emi_average_power()
    {
        // 10 mWh over 1 s (10^7 ticks) = 36 W.
        Assert.Equal(36_000, EmiChannels.AveragePowerMW(0, 0, 10_000_000_000UL, 10_000_000UL)!.Value, 3);
        Assert.Null(EmiChannels.AveragePowerMW(5, 10, 4, 20));
        Assert.Null(EmiChannels.AveragePowerMW(0, 10, 4, 10));
    }

    // ── history ──

    [Fact]
    public void History_keeps_fifteen_minutes_and_scales()
    {
        var h = new WattHistory();
        for (int i = 0; i <= 20; i++) h.Add(T0.AddMinutes(i), i == 20 ? 40 : 20);
        Assert.Equal(16, h.Count); // minutes 5..20
        var pts = h.Points(T0.AddMinutes(20), 150, 44);
        Assert.Equal(150, pts[^1].X, 6);
        Assert.Equal(0, pts[0].X, 6);
        Assert.Equal(44 - 44 / 1.1, pts[^1].Y, 6);
    }

    [Fact]
    public void History_clears_when_clock_goes_back()
    {
        var h = new WattHistory();
        h.Add(T0, 10);
        h.Add(T0.AddMinutes(-5), 12);
        Assert.Equal(1, h.Count);
    }

    // ── 3.19.1: "says not charging when it is" (USB-C firmware with no/zero charge rate) ──

    [Fact]
    public void Report_status_charging_with_zero_rate_is_charging()
    {
        var r = R(0, rem: 40_000) with { ReportStatus = BatteryReportStatus.Charging };
        var d = Charging.Decide(r);
        Assert.Equal(ChargeState.Charging, d.State);
        Assert.Contains("Charging", d.Reason);
    }

    [Fact]
    public void Kernel_flag_or_power_status_flag_says_charging_when_rate_is_null()
    {
        Assert.Equal(ChargeState.Charging, Charging.Classify(R(null, rem: 40_000) with { KernelCharging = true }));
        Assert.Equal(ChargeState.Charging, Charging.Classify(R(null, rem: 40_000) with { StatusFlagCharging = true }));
        Assert.Equal(ChargeState.Charging, Charging.Classify(R(null, ac: null) with { ReportStatus = BatteryReportStatus.Charging }));
    }

    [Fact]
    public void Rising_capacity_on_ac_is_charging_even_without_flags()
    {
        var r = R(0, rem: 40_000) with { ReportStatus = BatteryReportStatus.Idle, KernelCharging = false, StatusFlagCharging = false };
        Assert.Equal(ChargeState.PluggedNotCharging, Charging.Decide(r, capacityRising: false).State);
        Assert.Equal(ChargeState.Charging, Charging.Decide(r, capacityRising: true).State);
        // On battery, a rising number is noise, not charging.
        Assert.Equal(ChargeState.Discharging, Charging.Decide(r with { OnAc = false }, capacityRising: true).State);
    }

    [Fact]
    public void Clear_negative_rate_wins_over_a_stale_charging_flag()
        => Assert.Equal(ChargeState.Discharging, Charging.Classify(R(-9_000, ac: false) with { StatusFlagCharging = true }));

    [Fact]
    public void Normalize_rate_handles_unknown_and_sign_conventions()
    {
        Assert.Null(Charging.NormalizeRate(unchecked((int)0x80000000), null, null));
        Assert.Null(Charging.NormalizeRate(2147483648.0, true, null));
        Assert.Null(Charging.NormalizeRate(null, true, null));
        Assert.Equal(-7_000, Charging.NormalizeRate(7_000, charging: null, discharging: true));
        Assert.Equal(15_000, Charging.NormalizeRate(-15_000, charging: true, discharging: null));
        Assert.Equal(15_000, Charging.NormalizeRate(15_000, charging: true, discharging: null));
    }

    [Fact]
    public void Charging_without_rate_uses_the_charge_level_estimate()
    {
        var r = R(0) with { ReportStatus = BatteryReportStatus.Charging };
        var (src, w) = Charging.PickWatts(r, ChargeState.Charging, derivedRateMW: 18_000);
        Assert.Equal(WattSource.ChargeLevelEstimate, src);
        Assert.Equal(18, w, 3);
        Assert.Equal("Charging at ≈ 18 W", Charging.Headline(ChargeState.Charging, src, w, Inv));
        Assert.Contains("estimated from charge level", Charging.SourceNote(src));
        // Not yet worked out: no watts, but still "Charging" with a note saying why.
        Assert.Equal(WattSource.None, Charging.PickWatts(r, ChargeState.Charging).Source);
        Assert.Equal("Charging", Charging.Headline(ChargeState.Charging, WattSource.None, 0));
        Assert.NotEmpty(Charging.PendingNote(ChargeState.Charging));
        // A measured rate always beats the estimate; with a meter the estimate fills the battery share.
        Assert.Equal(WattSource.BatteryOnly, Charging.PickWatts(R(25_000), ChargeState.Charging, 18_000).Source);
        var (msrc, mw) = Charging.PickWatts(R(0, sys: 10_000), ChargeState.Charging, 18_000);
        Assert.Equal(WattSource.AdapterEstimate, msrc);
        Assert.Equal(28, mw, 3);
    }

    /// <summary>Feeds a battery charging at <paramref name="watts"/>, reported in <paramref name="stepMWh"/> steps, polled every <paramref name="pollS"/> s.</summary>
    static CapacityTrend Feed(double watts, double stepMWh, int seconds, int pollS = 5, double start = 30_123, CapacityTrend? t = null, DateTime? from = null)
    {
        t ??= new CapacityTrend();
        var t0 = from ?? T0;
        for (int s = 0; s <= seconds; s += pollS)
        {
            double exact = start + watts * 1000 * s / 3600.0;
            t.Add(t0.AddSeconds(s), Math.Floor(exact / stepMWh) * stepMWh, onAc: true);
        }
        return t;
    }

    [Fact]
    public void Trend_rate_from_coarse_one_percent_steps()
    {
        // 50 Wh battery, 1 % = 500 mWh, 20 W in: a step every 90 s.
        var t = Feed(20, 500, 6 * 60);
        Assert.True(t.Rising);
        Assert.NotNull(t.RateMW);
        Assert.InRange(t.RateMW!.Value, 17_000, 23_000);
    }

    [Fact]
    public void Trend_rate_from_fine_grained_capacity()
    {
        var t = Feed(45, 1, 90);
        Assert.InRange(t.RateMW!.Value, 43_000, 47_000);
    }

    [Fact]
    public void Trend_needs_time_before_giving_a_rate()
    {
        var t = Feed(20, 500, 20);
        Assert.Null(t.RateMW);
        var none = Feed(0, 500, 300);
        Assert.False(none.Rising);
        Assert.Null(none.RateMW);
    }

    [Fact]
    public void Trend_decays_and_stops_rising_when_charging_stops()
    {
        var t = Feed(20, 500, 6 * 60);
        double before = t.RateMW!.Value;
        // Plateau (charge limit reached) for a few minutes: rate falls, then no longer "rising" after the window.
        var plateauFrom = T0.AddSeconds(6 * 60 + 5);
        double level = Math.Floor((30_123 + 20_000 * 360 / 3600.0) / 500) * 500;
        for (int s = 0; s <= 4 * 60; s += 5) t.Add(plateauFrom.AddSeconds(s), level, true);
        Assert.True(t.RateMW is null || t.RateMW < before * 0.6);
        for (int s = 4 * 60; s <= 12 * 60; s += 5) t.Add(plateauFrom.AddSeconds(s), level, true);
        Assert.False(t.Rising);
        Assert.Null(t.RateMW);
    }

    [Fact]
    public void Trend_ignores_jitter_and_restarts_on_unplug()
    {
        var t = new CapacityTrend();
        // A plateau jittering by one step is not charging.
        for (int s = 0; s <= 600; s += 5) t.Add(T0.AddSeconds(s), s / 5 % 2 == 0 ? 50_000 : 49_500, true);
        Assert.False(t.Rising);
        // Unplugging starts over.
        var c = Feed(20, 500, 300);
        Assert.True(c.Rising);
        c.Add(T0.AddSeconds(305), 33_000, onAc: false);
        Assert.False(c.Rising);
        Assert.Null(c.RateMW);
    }

    [Fact]
    public void Describe_lists_the_sources()
    {
        var r = R(0) with { ReportStatus = BatteryReportStatus.Charging, KernelCharging = true, StatusFlagCharging = false, RateSource = "report" };
        var d = r.Describe();
        Assert.Contains("report=Charging", d);
        Assert.Contains("kernelCharging=yes", d);
        Assert.Contains("flag8=no", d);
    }
}
