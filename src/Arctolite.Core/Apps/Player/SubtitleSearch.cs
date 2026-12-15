using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Player;

/// <summary>
/// "Search the web for subtitles": no subtitle site offers a keyless, documented API with terms that allow an app
/// to use it (OpenSubtitles.com needs an API key; its old XML-RPC API needs a registered user agent), so the player
/// opens a web search for the video instead, and you load the file you downloaded (picker or drag and drop).
/// </summary>
public static class SubtitleSearch
{
    static readonly Regex Year = new(@"(?<![0-9])(19[2-9]\d|20[0-4]\d)(?![0-9])", RegexOptions.CultureInvariant);

    /// <summary>"Show S01E02 subtitles English" or "Film Title 2019 subtitles English".</summary>
    public static string WebQuery(string videoPath, string languageCode = "en")
    {
        var lang = LanguageName(languageCode);
        if (EpisodeParser.Parse(videoPath) is { Show.Length: > 0 } ep)
            return $"{ep.Show} {ep.Code} subtitles {lang}".Trim();
        var raw = Path.GetFileNameWithoutExtension(videoPath) ?? "";
        var year = Year.Match(raw.Replace('.', ' ').Replace('_', ' '));
        var name = EpisodeParser.Clean(raw);
        if (year.Success)
        {
            int at = name.IndexOf(year.Value, StringComparison.Ordinal);
            if (at > 0) name = name[..at].Trim(' ', '(', '-');
        }
        if (name.Length == 0) name = raw;
        return $"{name}{(year.Success ? " " + year.Value : "")} subtitles {lang} srt".Trim();
    }

    /// <summary>A DuckDuckGo search (no account, no tracking parameters).</summary>
    public static string SearchUrl(string query) => "https://duckduckgo.com/?q=" + Uri.EscapeDataString(query);

    /// <summary>The first language of a list like "en,es" as an English name ("English"); the code itself when unknown.</summary>
    public static string LanguageName(string codes)
    {
        var code = (codes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "en";
        try
        {
            var name = CultureInfo.GetCultureInfo(code).EnglishName.Split(' ')[0];
            return name.Length == 0 || name.Equals(code.Split('-')[0], StringComparison.OrdinalIgnoreCase) ? code : name; // unknown codes echo back
        }
        catch { return code; }
    }

    /// <summary>The key a per-file subtitle delay is saved under.</summary>
    public static string DelayKey(string videoPath) => (videoPath ?? "").ToLowerInvariant();
}
