using System.Runtime.InteropServices;
using Arctolite.Core.Power;
using Arctolite.Platform;
using Microsoft.Win32.SafeHandles;

namespace Arctolite.Services;

/// <summary>
/// Reads the raw charging numbers from Windows for the Charging widget (3.19). Every call blocks briefly (WinRT,
/// kernel calls, a device IOCTL), so it is only ever called from a worker thread (<see cref="ChargingMonitor"/>).
/// <list type="bullet">
/// <item>Battery: <c>Windows.Devices.Power.Battery.AggregateBattery.GetReport()</c> (charge rate into the battery,
/// remaining and full capacity: Windows' own aggregate of every battery); falls back to
/// <c>CallNtPowerInformation(SystemBatteryState)</c> for anything it leaves out.</item>
/// <item>Plugged in: <c>GetSystemPowerStatus</c>.</item>
/// <item>Platform power: the Energy Meter Interface (EMI, <c>GUID_DEVICE_ENERGY_METER</c>), but only a channel that
/// meters the whole platform (Intel PSys). CPU package/core/GPU/DRAM rails are parts of the PC, not what the charger
/// delivers, so they're ignored. Power is the difference of two energy readings, so the first read gives none.</item>
/// <item>USB-C PD contract: Windows exposes the negotiated contract only to drivers (UCM/UCSI class extension); there
/// is no user-mode API, so it stays null (and the widget doesn't pretend).</item>
/// </list>
/// </summary>
static class ChargingReader
{
    public static ChargingReading Read()
    {
        var at = DateTime.Now;
        bool? onAc = null, flagCharging = null;
        int? pctHint = null;
        bool statusSaysBattery = false;
        try
        {
            if (Native.GetSystemPowerStatus(out var s))
            {
                onAc = s.ACLineStatus switch { 0 => false, 1 => true, _ => null };
                if (s.BatteryLifePercent <= 100) pctHint = s.BatteryLifePercent;
                // BatteryFlag 128 = no system battery, 255 = unknown; bit 8 = charging.
                statusSaysBattery = s.BatteryFlag is not (128 or 255);
                if (s.BatteryFlag != 255) flagCharging = (s.BatteryFlag & 8) != 0;
            }
        }
        catch (Exception ex) { Log.Info("Charging (power status): " + ex.Message); }

        bool present = statusSaysBattery;
        double? reportRate = null, remaining = null, full = null;
        var status = BatteryReportStatus.Unknown;
        string? reportError = null;
        try
        {
            var report = Windows.Devices.Power.Battery.AggregateBattery.GetReport();
            status = report.Status switch
            {
                Windows.System.Power.BatteryStatus.NotPresent => BatteryReportStatus.NotPresent,
                Windows.System.Power.BatteryStatus.Discharging => BatteryReportStatus.Discharging,
                Windows.System.Power.BatteryStatus.Idle => BatteryReportStatus.Idle,
                Windows.System.Power.BatteryStatus.Charging => BatteryReportStatus.Charging,
                _ => BatteryReportStatus.Unknown,
            };
            present = status != BatteryReportStatus.NotPresent;
            reportRate = report.ChargeRateInMilliwatts;
            remaining = report.RemainingCapacityInMilliwattHours;
            full = report.FullChargeCapacityInMilliwattHours;
        }
        catch (Exception ex)
        {
            reportError = ex.GetType().Name + ": " + ex.Message;
            Log.Info("Charging (battery report): " + ex.Message);
        }

        // Always read the kernel's battery state too: its Charging/Discharging flags settle the state when the report's
        // rate is missing or 0 (some USB-C firmware), and its rate is the fallback.
        bool? kCharging = null, kDischarging = null;
        double? kRate = null;
        try
        {
            if (SystemBatteryState() is { } b)
            {
                present |= b.BatteryPresent != 0;
                kCharging = b.Charging != 0;
                kDischarging = b.Discharging != 0;
                if (b.Rate != unchecked((int)0x80000000)) kRate = b.Rate;
                if (remaining is null && b.RemainingCapacity > 0) remaining = b.RemainingCapacity;
                if (full is null && b.MaxCapacity > 0) full = b.MaxCapacity;
                onAc ??= b.AcOnLine != 0;
            }
        }
        catch (Exception ex) { Log.Info("Charging (battery state): " + ex.Message); }

        bool? charging = status == BatteryReportStatus.Charging || kCharging == true || flagCharging == true ? true : null;
        bool? discharging = status == BatteryReportStatus.Discharging || kDischarging == true ? true : null;
        double? rate = Charging.NormalizeRate(reportRate, charging, discharging);
        string? rateSource = rate is null ? null : "report";
        // The report's rate missing or ~0 while the kernel has a real one: use the kernel's.
        if (rate is not { } rr || Math.Abs(rr) <= Charging.IdleMilliwatts)
        {
            var k = Charging.NormalizeRate(kRate, charging, discharging);
            if (k is { } kk && Math.Abs(kk) > Charging.IdleMilliwatts) { rate = kk; rateSource = "kernel"; }
        }

        double? sys = null;
        string? channel = null;
        try { (sys, channel) = Emi.ReadSystemPower(); }
        catch (Exception ex) { Log.Info("Charging (energy meter): " + ex.Message); }

        return new ChargingReading
        {
            At = at, BatteryPresent = present, OnAc = onAc, BatteryRateMW = rate, RemainingMWh = remaining, FullMWh = full,
            SystemPowerMW = sys, SystemChannel = channel, PercentHint = pctHint, Contract = null,
            ReportStatus = status, ReportError = reportError, KernelCharging = kCharging, KernelDischarging = kDischarging,
            KernelRateMW = kRate, StatusFlagCharging = flagCharging, RateSource = rateSource,
        };
    }

    /// <summary>Whether an EMI platform meter was found (decides the poll interval). False until the first read.</summary>
    public static bool HasMeter => Emi.HasMeter;

    // ───────── CallNtPowerInformation(SystemBatteryState) ─────────

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_BATTERY_STATE
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare1, Spare2, Spare3, Tag;
        public uint MaxCapacity, RemainingCapacity;
        public int Rate;
        public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }

    [DllImport("powrprof.dll")]
    static extern uint CallNtPowerInformation(int level, IntPtr input, uint inputLength, out SYSTEM_BATTERY_STATE output, uint outputLength);

    static SYSTEM_BATTERY_STATE? SystemBatteryState()
    {
        const int SystemBatteryStateLevel = 5;
        uint st = CallNtPowerInformation(SystemBatteryStateLevel, IntPtr.Zero, 0, out var b, (uint)Marshal.SizeOf<SYSTEM_BATTERY_STATE>());
        return st == 0 ? b : null;
    }

    // ───────── Energy Meter Interface ─────────

    /// <summary>
    /// EMI (emi.h): enumerate GUID_DEVICE_ENERGY_METER interfaces, read each one's metadata (V1: one channel named by
    /// the metered hardware; V2: named channels), keep the first platform-wide channel, then read its energy counter
    /// each time and turn consecutive readings into average power. Probed once per run; failures (no meter, access
    /// denied) just mean "no platform power".
    /// </summary>
    static class Emi
    {
        static readonly Guid EnergyMeter = new("45BD8344-7ED6-49cf-A440-C276C933B053");
        const uint IoctlVersion = 0x224000, IoctlMetadataSize = 0x224004, IoctlMetadata = 0x224008, IoctlMeasurement = 0x22400C;
        const ushort V1 = 1, V2 = 2;

        static readonly object Gate = new();
        static bool _probed;
        static string? _path, _name;
        static int _channel, _channels;
        static ushort _version;
        static (ulong energy, ulong time)? _last;

        public static bool HasMeter { get { lock (Gate) return _path is not null; } }

        public static (double? mw, string? name) ReadSystemPower()
        {
            lock (Gate)
            {
                if (!_probed) { _probed = true; Probe(); }
                if (_path is null) return (null, null);
                var m = Measure(_path, _version, _channels, _channel);
                if (m is null) return (null, _name);
                var prev = _last;
                _last = m;
                // No earlier reading, or one from long ago (the widget was hidden): an average over that gap isn't
                // "now", so start again (the monitor takes a second reading a moment later).
                if (prev is not { } p || m.Value.time - p.time > 60UL * 10_000_000) return (null, _name);
                return (EmiChannels.AveragePowerMW(p.energy, p.time, m.Value.energy, m.Value.time), _name);
            }
        }

        static void Probe()
        {
            foreach (var path in Interfaces())
            {
                try
                {
                    using var h = Open(path);
                    if (h is null) continue;
                    var ver = new byte[2];
                    if (!Ioctl(h, IoctlVersion, ver)) continue;
                    ushort version = BitConverter.ToUInt16(ver, 0);
                    var sizeBuf = new byte[4];
                    if (!Ioctl(h, IoctlMetadataSize, sizeBuf)) continue;
                    int size = (int)BitConverter.ToUInt32(sizeBuf, 0);
                    if (size <= 0 || size > 1 << 20) continue;
                    var meta = new byte[size];
                    if (!Ioctl(h, IoctlMetadata, meta)) continue;
                    var names = new List<string>();
                    if (version == V1)
                    {
                        // MeasurementUnit (4), HardwareOEM[16], HardwareModel[16], HardwareRevision (2), NameSize (2), Name.
                        if (BitConverter.ToInt32(meta, 0) != 0 || size < 72) continue; // only picowatt-hours
                        int len = BitConverter.ToUInt16(meta, 70);
                        names.Add(Str(meta, 72, len));
                    }
                    else if (version == V2) // a later layout is unknown: skipped (no platform power), never misread
                    {
                        // HardwareOEM[16], HardwareModel[16], HardwareRevision (2), ChannelCount (2), then channels:
                        // MeasurementUnit (4), ChannelNameSize (2), ChannelName (bytes), packed back to back.
                        if (size < 68) continue;
                        int count = BitConverter.ToUInt16(meta, 66), off = 68;
                        for (int i = 0; i < count && off + 6 <= size; i++)
                        {
                            int unit = BitConverter.ToInt32(meta, off);
                            int len = BitConverter.ToUInt16(meta, off + 4);
                            names.Add(unit == 0 ? Str(meta, off + 6, len) : "");
                            off += 6 + len;
                        }
                    }
                    Log.Info($"Energy meter v{version}: " + string.Join(", ", names));
                    int idx = EmiChannels.FindSystemChannel(names);
                    if (idx < 0) continue;
                    _path = path; _version = version; _channels = names.Count; _channel = idx; _name = names[idx];
                    Log.Note("Charging widget: platform power from energy meter channel " + _name);
                    return;
                }
                catch (Exception ex) { Log.Info("Energy meter probe: " + ex.Message); }
            }
        }

        static (ulong energy, ulong time)? Measure(string path, ushort version, int channels, int channel)
        {
            using var h = Open(path);
            if (h is null) return null;
            int n = version == V1 ? 1 : Math.Max(1, channels);
            var buf = new byte[16 * n];
            if (!Ioctl(h, IoctlMeasurement, buf)) return null;
            int off = 16 * (version == V1 ? 0 : channel);
            return (BitConverter.ToUInt64(buf, off), BitConverter.ToUInt64(buf, off + 8));
        }

        static string Str(byte[] b, int off, int bytes)
        {
            if (off < 0 || off >= b.Length) return "";
            bytes = Math.Min(bytes, b.Length - off);
            return System.Text.Encoding.Unicode.GetString(b, off, Math.Max(0, bytes)).TrimEnd('\0');
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid classGuid, string? deviceId, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid classGuid, string? deviceId, char[] buffer, uint length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, uint inSize, byte[] outBuf, uint outSize, out uint returned, IntPtr overlapped);

        static IEnumerable<string> Interfaces()
        {
            var g = EnergyMeter;
            if (CM_Get_Device_Interface_List_SizeW(out uint len, ref g, null, 0) != 0 || len <= 1) return Array.Empty<string>();
            var buf = new char[len];
            if (CM_Get_Device_Interface_ListW(ref g, null, buf, len, 0) != 0) return Array.Empty<string>();
            return new string(buf).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }

        static SafeFileHandle? Open(string path)
        {
            const uint GenericRead = 0x80000000, ShareReadWrite = 3, OpenExisting = 3;
            var h = CreateFileW(path, GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (!h.IsInvalid) return h;
            h.Dispose();
            return null;
        }

        static bool Ioctl(SafeFileHandle h, uint code, byte[] output) =>
            DeviceIoControl(h, code, IntPtr.Zero, 0, output, (uint)output.Length, out _, IntPtr.Zero);
    }
}
