using Arctolite.UI.Apps.Camera;

namespace Arctolite;

static class Program
{
    static CameraWindow? _w;
    internal static Window Window() => _w = new CameraWindow();
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--check")) return SelfCheck.Run();
        MacApp.Settings = () => _w?.ShowSettings();
        MacApp.Menus = m => _w?.FillMenuBar(m);
        // The live test: a picture in the camera's place, so that no camera is touched.
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } && Environment.GetEnvironmentVariable("ARCTOLITE_CAMERA_PICTURE") is { Length: > 0 } pic) CameraEngine.StandIn = [new("test", "Test picture", 0, pic)];
        return MacApp.Run("camera", args, Window);
    }
}
