namespace Arctolite.Media;

/// <summary>The packed VLC engine (see the project file). LGPL-2.1-or-later, © VideoLAN and the VLC authors.</summary>
public static class LibVlcPayload
{
    public const string Version = "3.0.24";
    public static Stream? Open() => typeof(LibVlcPayload).Assembly.GetManifestResourceStream("libvlc.zip");
}
