using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Weather;

/// <summary>What macOS says about the app's use of the location.</summary>
public enum WhereLeave { NotAsked, Refused, Allowed }

/// <summary>
/// The Mac's own location (CoreLocation), once, when somebody asks for it. macOS asks the person the first time; one
/// rough fix is taken (about a kilometre, all a forecast needs) and the location service is let go at once.
/// </summary>
static partial class Whereabouts
{
    [StructLayout(LayoutKind.Sequential)] struct Spot { public double Lat, Lon; }
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial Spot SendSpot(nint o, nint s);
    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial void SendAccuracy(nint o, nint s, double v);
    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint super, string name, nint extra);
    [LibraryImport("/usr/lib/libobjc.A.dylib")] private static partial void objc_registerClassPair(nint c);
    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addMethod(nint c, nint sel, nint imp, string types);

    /// <summary>For the checks: answers instead of the Mac's location (which they never use).</summary>
    internal static Func<Task<(double, double)>>? Pretend { get; set; }
    internal static WhereLeave PretendLeave { get; set; }

    static nint _manager, _delegate, _class; static TaskCompletionSource<(double, double)>? _wait; static bool _asked;

    static int Status() => (int)Mac.Send(_manager, Mac.S("authorizationStatus"));
    static WhereLeave Read(int s) => s switch { 0 => WhereLeave.NotAsked, 1 or 2 => WhereLeave.Refused, _ => WhereLeave.Allowed };
    /// <summary>Whether the app may use it. Asks nobody.</summary>
    public static WhereLeave Leave { get { if (Mac.Quiet) return PretendLeave; Make(); return Read(Status()); } }

    static unsafe nint Class()
    {
        if (_class != 0) return _class; Mac.Load("CoreLocation"); var k = objc_allocateClassPair(Mac.C("NSObject"), "ArctoliteWhereabouts", 0);
        class_addMethod(k, Mac.S("locationManagerDidChangeAuthorization:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&OnLeave, "v@:@");
        class_addMethod(k, Mac.S("locationManager:didUpdateLocations:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void>)&OnFound, "v@:@@");
        class_addMethod(k, Mac.S("locationManager:didFailWithError:"), (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, nint, void>)&OnFailed, "v@:@@");
        objc_registerClassPair(k); return _class = k;
    }
    static void Make() => Mac.Pool(() =>
    {
        if (_manager != 0) return 0; var k = Class(); _delegate = Mac.Send(Mac.Send(k, Mac.S("alloc")), Mac.S("init"));
        _manager = Mac.Send(Mac.Send(Mac.C("CLLocationManager"), Mac.S("alloc")), Mac.S("init")); SendAccuracy(_manager, Mac.S("setDesiredAccuracy:"), 1000); Mac.Send(_manager, Mac.S("setDelegate:"), _delegate); return 0;
    });

    /// <summary>Where the Mac is. Only after a click: the first time, macOS asks. Call on the UI thread.</summary>
    public static async Task<(double Lat, double Lon)> Find()
    {
        if (Pretend is { } p) return await p(); if (Mac.Quiet) throw new WeatherException(Refused);
        Make(); if (_wait is { Task.IsCompleted: false } running) return await running.Task;
        var leave = Read(Status()); if (leave == WhereLeave.Refused) throw new WeatherException(Refused);
        var w = _wait = new(TaskCreationOptions.RunContinuationsAsynchronously); _asked = leave == WhereLeave.NotAsked;
        if (_asked) Mac.Send(_manager, Mac.S("requestWhenInUseAuthorization")); else Mac.Send(_manager, Mac.S("requestLocation"));
        // The question may stay open as long as the person likes; an answer about the place shouldn't take long.
        try { return await w.Task.WaitAsync(_asked ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(30)); }
        catch (TimeoutException) { throw new WeatherException("Your Mac couldn't tell where it is just now. Add your town by name instead, or try again."); }
        finally { Mac.Send(_manager, Mac.S("stopUpdatingLocation")); if (_wait == w) _wait = null; }
    }

    public const string Refused = "Arctolite Weather may not use this Mac's location, and that's fine: add your town by name and everything works. To allow it after all, turn on Weather in System Settings › Privacy & Security › Location Services.";
    public static void OpenSettings() => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_LocationServices");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnLeave(nint self, nint sel, nint manager)
    {
        if (_wait is not { } w || !_asked) return; var l = Read(Status()); if (l == WhereLeave.NotAsked) return;
        _asked = false; if (l == WhereLeave.Refused) w.TrySetException(new WeatherException(Refused)); else Mac.Send(_manager, Mac.S("requestLocation"));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnFound(nint self, nint sel, nint manager, nint list)
    {
        var last = Mac.Send(list, Mac.S("lastObject")); if (last == 0) return; var s = SendSpot(last, Mac.S("coordinate")); _wait?.TrySetResult((s.Lat, s.Lon));
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])] static void OnFailed(nint self, nint sel, nint manager, nint error)
    {
        long code = (long)Mac.Send(error, Mac.S("code")); // 0: not known yet; 1: refused
        _wait?.TrySetException(new WeatherException(code == 1 ? Refused : "Your Mac couldn't tell where it is just now (it needs Wi-Fi for that). Add your town by name instead, or try again."));
    }

    /// <summary>The self-test: everything named above exists in this macOS, and a coordinate comes through. Doesn't ask for the location.</summary>
    public static bool Check() => Mac.Pool(() =>
    {
        var d = Class(); var m = Mac.C("CLLocationManager"); if (d == 0 || m == 0) return false;
        foreach (var s in new[] { "requestWhenInUseAuthorization", "requestLocation", "stopUpdatingLocation", "authorizationStatus", "setDesiredAccuracy:", "setDelegate:" }) if ((Mac.Send(m, Mac.S("instancesRespondToSelector:"), Mac.S(s)) & 0xFF) == 0) return false;
        var l = Mac.SendDD(Mac.Send(Mac.C("CLLocation"), Mac.S("alloc")), Mac.S("initWithLatitude:longitude:"), 12.5, -34.25); var p = SendSpot(l, Mac.S("coordinate")); Mac.Send(l, Mac.S("release")); return p.Lat == 12.5 && p.Lon == -34.25;
    });
}
