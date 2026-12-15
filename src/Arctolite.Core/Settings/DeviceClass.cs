namespace Arctolite.Core.Settings;

/// <summary>
/// 3.18: how much this PC can take. Light PCs (old GPU or software rendering, little memory, few cores) get only
/// invisible savings: fewer accent glows turning at once, more start-up work deferred, idle models unloaded sooner.
/// Never saved (detected each start); see <see cref="DeviceClassSetting"/> for the saved override.
/// </summary>
public enum DeviceClass
{
    Standard = 0,
    Light = 1,
}

/// <summary>Settings › Advanced › Device class. Saved on disk: append only.</summary>
public enum DeviceClassSetting
{
    /// <summary>Detected at start (<see cref="DeviceClassRules.Detect"/>).</summary>
    Auto = 0,
    Standard = 1,
    Light = 2,
}

/// <summary>
/// What start-up measured about the PC (plain values). <paramref name="RenderTier"/>: WPF's RenderCapability.Tier
/// (0–2, -1 unknown); <paramref name="InstalledRamBytes"/>: physically installed memory (0 unknown);
/// <paramref name="TotalRamBytes"/>: memory Windows can use (0 unknown).
/// </summary>
public readonly record struct DeviceFacts(int RenderTier, bool SoftwareRendering, ulong InstalledRamBytes, ulong TotalRamBytes, int LogicalCores);

/// <summary>The device-class decision (unit-tested).</summary>
public static class DeviceClassRules
{
    const ulong GiB = 1024UL * 1024 * 1024;
    /// <summary>Installed memory below this is Light ("less than 8 GB").</summary>
    public const ulong LightInstalledBelow = 8 * GiB;
    /// <summary>
    /// When only the usable total is known: below this is Light. Lower than 8 GiB because Windows reports an "8 GB" PC
    /// as 7.6–7.9 GB usable (memory reserved by firmware and the GPU), which mustn't count as weak.
    /// </summary>
    public const ulong LightUsableBelow = 7 * GiB;
    /// <summary>This many logical processors or fewer is Light.</summary>
    public const int LightCoresAtMost = 4;

    /// <summary>Why this PC counts as Light (empty: Standard).</summary>
    public static IReadOnlyList<string> LightReasons(DeviceFacts f)
    {
        var r = new List<string>();
        if (f.SoftwareRendering) r.Add("software rendering");
        else if (f.RenderTier is >= 0 and < 2) r.Add($"graphics tier {f.RenderTier}");
        if (f.InstalledRamBytes > 0 ? f.InstalledRamBytes < LightInstalledBelow : f.TotalRamBytes is > 0 and < LightUsableBelow)
            r.Add($"{(f.InstalledRamBytes > 0 ? f.InstalledRamBytes : f.TotalRamBytes) / (double)GiB:0.#} GB memory");
        if (f.LogicalCores is > 0 and <= LightCoresAtMost) r.Add($"{f.LogicalCores} logical processors");
        return r;
    }

    public static DeviceClass Detect(DeviceFacts f) => LightReasons(f).Count > 0 ? DeviceClass.Light : DeviceClass.Standard;

    /// <summary>The class in use: the override, or what was detected.</summary>
    public static DeviceClass Resolve(DeviceClassSetting setting, DeviceClass detected) => setting switch
    {
        DeviceClassSetting.Standard => DeviceClass.Standard,
        DeviceClassSetting.Light => DeviceClass.Light,
        _ => detected,
    };

    /// <summary>One line for the log and Settings.</summary>
    public static string Describe(DeviceFacts f, DeviceClassSetting setting)
    {
        var detected = Detect(f);
        var reasons = LightReasons(f);
        var used = Resolve(setting, detected);
        string facts = $"tier {f.RenderTier}{(f.SoftwareRendering ? " (software)" : "")}, " +
                       $"{(f.InstalledRamBytes > 0 ? f.InstalledRamBytes : f.TotalRamBytes) / (double)GiB:0.#} GB, {f.LogicalCores} logical processors";
        return $"Device class: {used}" + (setting == DeviceClassSetting.Auto ? " (detected" : $" (set in Settings; detected {detected}")
             + (reasons.Count > 0 ? ": " + string.Join(", ", reasons) : "") + $") — {facts}";
    }
}

/// <summary>
/// The device class this process runs with, readable from anywhere (thread-safe). Set once at start-up from the
/// detected facts and Settings › Advanced › Device class; the knobs below are what Light changes. Other parts (e.g.
/// unloading idle AI/speech models) read <see cref="Current"/> or <see cref="IdleUnloadScale"/>.
/// </summary>
public static class DeviceProfile
{
    static volatile int _current; // DeviceClass
    static volatile int _detected;
    static DeviceFacts? _facts;
    static volatile int _setting;

    /// <summary>Raised after <see cref="Current"/> changed (the setting was changed, or detection ran).</summary>
    public static event Action? Changed;

    public static DeviceClass Current => (DeviceClass)_current;
    public static DeviceClass Detected => (DeviceClass)_detected;
    public static DeviceClassSetting Setting => (DeviceClassSetting)_setting;
    public static DeviceFacts? Facts => _facts;
    public static bool IsLight => Current == DeviceClass.Light;

    /// <summary>Start-up: what was measured (null: couldn't tell, counts as Standard) and the saved override.</summary>
    public static void Set(DeviceFacts? facts, DeviceClassSetting setting)
    {
        _facts = facts;
        _detected = (int)(facts is { } f ? DeviceClassRules.Detect(f) : DeviceClass.Standard);
        Apply(setting);
    }

    /// <summary>The override changed (Settings › Advanced).</summary>
    public static void Apply(DeviceClassSetting setting)
    {
        if (!Enum.IsDefined(setting)) setting = DeviceClassSetting.Auto;
        _setting = (int)setting;
        int before = _current;
        _current = (int)DeviceClassRules.Resolve(setting, Detected);
        if (before != _current) Changed?.Invoke();
    }

    /// <summary>At most this many accent glows turn per window (the rest stay still): 12, or 6 on a Light PC.</summary>
    public static int MaxAnimatedGlowsPerWindow => IsLight ? 6 : 12;

    /// <summary>Start-up work after the first frame waits this much longer (1, or 1.5 on a Light PC).</summary>
    public static double StartupDelayScale => IsLight ? 1.5 : 1;

    /// <summary>Multiply idle-unload timeouts (models, voices, caches) by this: 1, or 0.5 on a Light PC (sooner).</summary>
    public static double IdleUnloadScale => IsLight ? 0.5 : 1;

    /// <summary>Tests only: back to Standard with nothing detected.</summary>
    public static void ResetForTests() { _facts = null; _detected = 0; _setting = 0; _current = 0; }
}
