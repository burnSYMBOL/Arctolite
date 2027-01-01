using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Player;

/// <summary>A film, song or link that was played.</summary>
public sealed class PlayedItem { public string Path { get; set; } = ""; public string Title { get; set; } = ""; public DateTime When { get; set; } }

/// <summary>What only the Mac's player saves (more.json; settings.json stays the same as on Windows).</summary>
public sealed class PlayerMore
{
    /// <summary>Keys you chose yourself: a command's name and its keys ("Meta+U", several with a space between).</summary>
    public Dictionary<string, string> Keys { get; set; } = new();
    public List<PlayedItem> History { get; set; } = new();
    public bool KeepHistory { get; set; } = true;
    public bool SidewaysSeeks { get; set; } = true;
    public bool TurnRotates { get; set; } = true;
    /// <summary>Two fingers up and down: 0 volume, 1 nothing.</summary>
    public int Scroll { get; set; }
    public bool MusicWindowOnTop { get; set; } = true;
    /// <summary>The tallest picture asked for from web pages (0: the best there is).</summary>
    public int WebHeight { get; set; } = 1080;
    /// <summary>The subtitles' font (empty: VLC's own choice).</summary>
    public string SubtitleFont { get; set; } = "";
    public bool SubtitleBold { get; set; }
    public double SecondSize { get; set; } = 1;
    public bool SecondBelow { get; set; }
    /// <summary>VLC's name for the sound output (empty: the one macOS uses).</summary>
    public string Output { get; set; } = "";

    static readonly SharedFile<PlayerMore> File_ = new(PlayerApp.Info, "more.json", m => { m.Keys ??= new(); m.History ??= new(); m.History.RemoveAll(h => h is null || string.IsNullOrEmpty(h.Path)); m.Output ??= ""; m.SubtitleFont ??= ""; if (m.SecondSize is not (>= 0.5 and <= 2.5)) m.SecondSize = 1; });
    public static PlayerMore Value => File_.Value;
    public static void Save() => File_.Save();
}
