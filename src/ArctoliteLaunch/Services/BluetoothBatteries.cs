using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace Arctolite.Services;

/// <summary>A connected Bluetooth device and its battery level.</summary>
public sealed record BluetoothBattery(string Name, int Percent, BluetoothBatteries.DeviceKind Kind);

/// <summary>
/// Battery levels of connected Bluetooth devices, as Windows shows them in Settings › Bluetooth &amp; devices.
/// Windows keeps the level as a device property on the device's PnP nodes — the Bluetooth battery key
/// {104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2 (hands-free headsets and most classic devices) or
/// System.Devices.BatteryLifePercent — found through the device's container. Bluetooth LE devices that don't
/// report it there are asked directly through the GATT Battery Service (0x180F) as a fallback.
/// </summary>
public static class BluetoothBatteries
{
    public enum DeviceKind { Headphones, Mouse, Keyboard, Controller, Pen, Speaker, Phone, Other }

    const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    const string BatteryLifeKey = "{49CD1F76-5626-4B17-A4E8-18B4AA1A2213} 10"; // System.Devices.BatteryLifePercent
    const string ContainerKey = "System.Devices.Aep.ContainerId";
    const string ConnectedKey = "System.Devices.Aep.IsConnected";

    /// <summary>Every connected device that reports a battery level (runs off the UI thread; never throws).</summary>
    public static async Task<IReadOnlyList<BluetoothBattery>> ScanAsync()
    {
        var found = new Dictionary<string, BluetoothBattery>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var classic = await Find(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            var le = await Find(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            foreach (var (d, isLe) in classic.Select(d => (d, false)).Concat(le.Select(d => (d, true))))
            {
                var name = string.IsNullOrWhiteSpace(d.Name) ? "Bluetooth device" : d.Name.Trim();
                if (found.ContainsKey(name)) continue;
                int? pct = await FromContainer(d);
                if (pct is null && isLe) pct = await FromGatt(d.Id);
                if (pct is { } p and >= 0 and <= 100) found[name] = new BluetoothBattery(name, p, KindOf(name));
            }
        }
        catch (Exception ex) { Log.Info("Bluetooth batteries: " + ex.Message); }
        return found.Values.OrderBy(b => b.Kind).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static async Task<IReadOnlyList<DeviceInformation>> Find(string aqs)
    {
        try { return (await DeviceInformation.FindAllAsync(aqs, new[] { ContainerKey, ConnectedKey })).ToList(); }
        catch (Exception ex)
        {
            Log.Info("Bluetooth device list: " + ex.Message);
            try { return (await DeviceInformation.FindAllAsync(aqs)).ToList(); } catch { return Array.Empty<DeviceInformation>(); }
        }
    }

    /// <summary>The battery level Windows keeps on any PnP node in the device's container.</summary>
    static async Task<int?> FromContainer(DeviceInformation d)
    {
        if (!d.Properties.TryGetValue(ContainerKey, out var c) || c is not Guid container || container == Guid.Empty) return null;
        var aqs = $"System.Devices.ContainerId:=\"{{{container}}}\"";
        foreach (var keys in new[] { new[] { BatteryKey, BatteryLifeKey }, new[] { BatteryKey } })
        {
            try
            {
                var nodes = await DeviceInformation.FindAllAsync(aqs, keys, DeviceInformationKind.Device);
                foreach (var n in nodes)
                    foreach (var k in keys)
                        if (n.Properties.TryGetValue(k, out var v) && v is not null && ToPercent(v) is { } p) return p;
                return null;
            }
            catch (Exception ex) { Log.Info("Bluetooth battery property: " + ex.Message); } // try again with fewer keys
        }
        return null;
    }

    static int? ToPercent(object v)
    {
        try { var i = Convert.ToInt32(v); return i is >= 0 and <= 100 ? i : null; }
        catch { return null; }
    }

    /// <summary>Bluetooth LE: read the Battery Level characteristic (0x2A19) of the Battery Service (0x180F), from the cache first.</summary>
    static async Task<int?> FromGatt(string id)
    {
        BluetoothLEDevice? dev = null;
        try
        {
            dev = await BluetoothLEDevice.FromIdAsync(id);
            if (dev is null) return null;
            var services = await dev.GetGattServicesForUuidAsync(GattServiceUuids.Battery, BluetoothCacheMode.Cached);
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0) return null;
            var svc = services.Services[0];
            try
            {
                var chars = await svc.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, BluetoothCacheMode.Cached);
                if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0) return null;
                var read = await chars.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Uncached);
                if (read.Status != GattCommunicationStatus.Success || read.Value is null || read.Value.Length < 1) return null;
                using var reader = DataReader.FromBuffer(read.Value);
                return reader.ReadByte();
            }
            finally { svc.Dispose(); }
        }
        catch (Exception ex) { Log.Info("Bluetooth GATT battery: " + ex.Message); return null; } // HID devices often keep it to themselves
        finally { dev?.Dispose(); }
    }

    public static DeviceKind KindOf(string name)
    {
        var n = name.ToLowerInvariant();
        bool Has(params string[] w) => w.Any(n.Contains);
        if (Has("bud", "pods", "headphone", "headset", "earphone", "wh-", "wf-", "beats", "jabra", "bose qc", "hands-free", "ear")) return DeviceKind.Headphones;
        if (Has("mouse", "mx master", "mx anywhere", "trackball", "trackpad")) return DeviceKind.Mouse;
        if (Has("keyboard", "keys", "mx mechanical")) return DeviceKind.Keyboard;
        if (Has("controller", "xbox", "dualsense", "dualshock", "gamepad", "joy-con", "pro controller", "8bitdo")) return DeviceKind.Controller;
        if (Has("pen", "stylus")) return DeviceKind.Pen;
        if (Has("speaker", "soundbar", "boom", "flip", "charge", "soundlink")) return DeviceKind.Speaker;
        if (Has("phone", "iphone", "galaxy", "pixel")) return DeviceKind.Phone;
        return DeviceKind.Other;
    }

    /// <summary>A Segoe Fluent Icons glyph for the kind of device.</summary>
    public static string Glyph(DeviceKind k) => k switch
    {
        DeviceKind.Headphones => "",
        DeviceKind.Mouse => "",
        DeviceKind.Keyboard => "",
        DeviceKind.Controller => "",
        DeviceKind.Pen => "",
        DeviceKind.Speaker => "",
        DeviceKind.Phone => "",
        _ => "",
    };
}
