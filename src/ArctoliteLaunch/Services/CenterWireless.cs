using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;

namespace Arctolite.Services;

/// <summary>A Wi-Fi network in range.</summary>
public sealed record WifiNetwork(string Ssid, int Bars, bool Secured, bool Connected, bool Known);

/// <summary>The result of trying to join a network.</summary>
public enum WifiJoin { Connected, NeedsKey, Failed, NotAllowed }

/// <summary>
/// Wi-Fi networks for Arctolite Center through Windows.Devices.WiFi (scan, connect with a saved profile, disconnect).
/// Windows gives desktop apps no way to show its own password prompt for a new secured network, so for those Center
/// opens Windows' network list (ms-availablenetworks:), which asks for the key itself. Newer Windows versions also
/// want location access for Wi-Fi scanning: when it's refused, the same Windows list is opened instead.
/// </summary>
public static class CenterWifi
{
    static WiFiAdapter? _adapter;

    static async Task<WiFiAdapter?> Adapter()
    {
        if (_adapter is not null) return _adapter;
        try
        {
            if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed) return null;
            var all = await WiFiAdapter.FindAllAdaptersAsync();
            return _adapter = all.FirstOrDefault();
        }
        catch (Exception ex) { Log.Info("Wi-Fi adapter: " + ex.Message); return null; }
    }

    /// <summary>Networks in range (strongest first, the connected one on top), or null when Windows won't let us look.</summary>
    public static async Task<List<WifiNetwork>?> ScanAsync(bool rescan)
    {
        var a = await Adapter();
        if (a is null) return null;
        try
        {
            if (rescan)
            {
                var scan = a.ScanAsync().AsTask();
                await Task.WhenAny(scan, Task.Delay(TimeSpan.FromSeconds(8)));
            }
            string? connected = null;
            try { connected = (await a.NetworkAdapter.GetConnectedProfileAsync())?.WlanConnectionProfileDetails?.GetConnectedSsid(); } catch { }
            var known = KnownSsids();
            return a.NetworkReport.AvailableNetworks
                .Where(n => !string.IsNullOrWhiteSpace(n.Ssid))
                .GroupBy(n => n.Ssid)
                .Select(g => g.OrderByDescending(n => n.SignalBars).First())
                .Select(n => new WifiNetwork(n.Ssid, n.SignalBars,
                    n.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None),
                    n.Ssid == connected, known.Contains(n.Ssid)))
                .OrderByDescending(n => n.Connected).ThenByDescending(n => n.Bars).ThenBy(n => n.Ssid)
                .ToList();
        }
        catch (Exception ex) { Log.Info("Wi-Fi scan: " + ex.Message); return null; }
    }

    /// <summary>Networks with a saved profile (they join without asking for the key).</summary>
    static HashSet<string> KnownSsids()
    {
        var set = new HashSet<string>();
        try
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
                if (p.IsWlanConnectionProfile && p.ProfileName is { Length: > 0 } name) set.Add(name);
        }
        catch { }
        return set;
    }

    /// <summary>Joins a network with its saved profile (or an open network). <see cref="WifiJoin.NeedsKey"/>: let Windows ask.</summary>
    public static async Task<WifiJoin> ConnectAsync(string ssid)
    {
        var a = await Adapter();
        if (a is null) return WifiJoin.NotAllowed;
        try
        {
            var net = a.NetworkReport.AvailableNetworks.Where(n => n.Ssid == ssid).OrderByDescending(n => n.SignalBars).FirstOrDefault();
            if (net is null) return WifiJoin.Failed;
            var connect = a.ConnectAsync(net, WiFiReconnectionKind.Automatic).AsTask();
            if (await Task.WhenAny(connect, Task.Delay(TimeSpan.FromSeconds(25))) != connect) return WifiJoin.Failed;
            return connect.Result.ConnectionStatus switch
            {
                WiFiConnectionStatus.Success => WifiJoin.Connected,
                WiFiConnectionStatus.InvalidCredential => WifiJoin.NeedsKey,
                WiFiConnectionStatus.AccessRevoked => WifiJoin.NotAllowed,
                _ => net.SecuritySettings.NetworkAuthenticationType is NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None ? WifiJoin.Failed : WifiJoin.NeedsKey,
            };
        }
        catch (Exception ex) { Log.Info("Wi-Fi connect: " + ex.Message); return WifiJoin.Failed; }
    }

    public static async Task<bool> DisconnectAsync()
    {
        var a = await Adapter();
        if (a is null) return false;
        try { a.Disconnect(); return true; }
        catch (Exception ex) { Log.Info("Wi-Fi disconnect: " + ex.Message); return false; }
    }
}

/// <summary>A paired Bluetooth device.</summary>
public sealed record PairedDevice(string Id, string Name, bool Connected, bool LowEnergy, uint ClassOfDevice);

/// <summary>
/// Paired Bluetooth devices and whether they're connected (Windows.Devices.Bluetooth). Windows has no public API for a
/// desktop app to connect or disconnect a paired device (headphones, keyboards…), so Center opens the Bluetooth page
/// in Settings for that; a connected audio device can be picked as the sound output right in Center.
/// </summary>
public static class CenterBluetooth
{
    public static async Task<List<PairedDevice>> PairedAsync()
    {
        var list = new List<PairedDevice>();
        try
        {
            var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            foreach (var d in classic)
            {
                bool connected = false;
                uint cod = 0;
                try
                {
                    using var dev = await BluetoothDevice.FromIdAsync(d.Id);
                    if (dev is not null) { connected = dev.ConnectionStatus == BluetoothConnectionStatus.Connected; cod = dev.ClassOfDevice?.RawValue ?? 0; }
                }
                catch { }
                list.Add(new PairedDevice(d.Id, string.IsNullOrWhiteSpace(d.Name) ? "Bluetooth device" : d.Name, connected, false, cod));
            }
            var le = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true));
            foreach (var d in le)
            {
                if (list.Any(x => x.Name == d.Name)) continue; // the same device over classic Bluetooth
                bool connected = false;
                try
                {
                    using var dev = await BluetoothLEDevice.FromIdAsync(d.Id);
                    connected = dev?.ConnectionStatus == BluetoothConnectionStatus.Connected;
                }
                catch { }
                list.Add(new PairedDevice(d.Id, string.IsNullOrWhiteSpace(d.Name) ? "Bluetooth device" : d.Name, connected, true, 0));
            }
        }
        catch (Exception ex) { Log.Info("Bluetooth devices: " + ex.Message); }
        return list.OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
    }

    /// <summary>A Segoe Fluent glyph for the device's class (headphones, keyboard, mouse, phone…).</summary>
    public static string Glyph(PairedDevice d)
    {
        int major = (int)((d.ClassOfDevice >> 8) & 0x1F);
        int minor = (int)((d.ClassOfDevice >> 2) & 0x3F);
        return major switch
        {
            4 => minor is 1 or 2 or 6 ? "" /* headset / headphones */ : "", // audio
            5 => (minor & 0x10) != 0 ? "" /* keyboard */ : (minor & 0x20) != 0 ? "" /* mouse */ : "", // peripheral
            2 => "", // phone
            1 => "", // computer
            _ => "",
        };
    }
}
