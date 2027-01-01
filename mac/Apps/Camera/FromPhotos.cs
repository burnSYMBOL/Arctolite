namespace Arctolite.UI.Photos;

/// <summary>The little of Photos' library that its video player asks for, so the player can be shared without the rest.</summary>
static class PhotoLibrary
{
    public static string Length(double seconds) { var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds))); return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss"); }
    public static string CopyFolder(string path) => Path.GetDirectoryName(path)!;
    public static string UniqueName(string folder, string name) { string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name), n = name; for (int i = 2; Path.Exists(Path.Combine(folder, n)); i++) n = $"{stem} ({i}){ext}"; return n; }
}
