using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>Pictures belonging to reminders: the app's own copies in its folder; the originals are never touched.</summary>
static class Pictures
{
    public static readonly string[] Kinds = ["png", "jpg", "jpeg", "heic", "gif", "tiff", "webp", "bmp"];
    static string Dir => Path.Combine(AppHost.DataDir(RemindersApp.Info), "Pictures");
    public static string At(string name) => Path.Combine(Dir, Path.GetFileName(name));
    /// <summary>Copies a picture in; null when it isn't one or can't be read.</summary>
    public static async Task<string?> Add(string file) { try { return await Task.Run(() => Ui.Decode(file, 64) is { } b ? With(b, () => { Directory.CreateDirectory(Dir); var n = Guid.NewGuid().ToString("N") + Path.GetExtension(file).ToLowerInvariant(); File.Copy(file, At(n)); return n; }) : null); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Picture: " + e.GetType().Name); return null; } }
    static T With<T>(IDisposable d, Func<T> f) { using (d) return f(); }
    public static string? Add(Bitmap b) { try { Directory.CreateDirectory(Dir); var n = Guid.NewGuid().ToString("N") + ".png"; b.Save(At(n)); return n; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
    static readonly Dictionary<string, WeakReference<Bitmap>> Small = new();
    /// <summary>A small picture for a list or sheet, filled in when it has been read.</summary>
    public static Control Thumb(string name, double size, Action? click = null)
    {
        var img = new Image { Width = size, Height = size, Stretch = Stretch.UniformToFill }; var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Skin.GlassFill, Child = img, Margin = new Thickness(0, 4, 8, 0) }; AutomationProperties.SetName(b, "Picture"); if (click is not null) { b.Cursor = Cursors.Hand; b.OnClick(click); }
        if (Small.TryGetValue(name, out var w) && w.TryGetTarget(out var had)) img.Source = had; else _ = Load(); return b;
        async Task Load() { var p = await Task.Run(() => Ui.Decode(At(name), 240)); if (p is null) { b.Child = Ui.Icon("sf:photo", size * 0.4, Skin.SubText); return; } Small[name] = new(p); img.Source = p; }
    }
    /// <summary>Its pictures go to the Trash, unless another reminder has them too.</summary>
    public static void Forget(Reminder r, RemindersData d) { foreach (var n in r.Pictures ?? []) if (d.Items.Concat(d.Deleted ?? []).All(x => x == r || x.Pictures?.Contains(n) != true) && File.Exists(At(n))) Mac.Trash(At(n)); }
}
