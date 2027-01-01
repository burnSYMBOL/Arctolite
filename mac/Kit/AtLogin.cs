using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Opening the app when you log in (macOS' own list, System Settings › General › Login Items). Only when the person switches it on.</summary>
public static unsafe class AtLogin
{
    /// <summary>For the checks: what "macOS" has.</summary>
    internal static bool? Pretend { get; set; }
    static nint Me() { Mac.Load("ServiceManagement"); var c = Mac.C("SMAppService"); return c == 0 ? 0 : Mac.Send(c, Mac.S("mainAppService")); }
    public static bool On => Pretend ?? (!Mac.Quiet && Mac.Pool(() => Me() is var m and not 0 && Mac.Send(m, Mac.S("status")) == 1));
    /// <summary>False: macOS didn't allow it (it can be switched on in Login Items).</summary>
    public static bool Set(bool on)
    {
        if (Pretend is not null) { Pretend = on; return true; } if (Mac.Quiet) return false;
        return Mac.Pool(() => { var m = Me(); if (m == 0) return false; nint err = 0; bool ok = (byte)Mac.Send(m, Mac.S(on ? "registerAndReturnError:" : "unregisterAndReturnError:"), (nint)(&err)) != 0; if (!ok) Log.Note("Open at login: " + (err == 0 ? "?" : Mac.Text(Mac.Send(err, Mac.S("localizedDescription"))))); return ok; });
    }
    public static void OpenSettings() => Mac.OpenUrl("x-apple.systempreferences:com.apple.LoginItems-Settings.extension");
}
