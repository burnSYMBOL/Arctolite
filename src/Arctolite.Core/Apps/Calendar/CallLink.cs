using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>Finds the video call of an event in its link, place or notes.</summary>
public static class CallLink
{
    static readonly (string Name, Regex Rx)[] Kinds = new[]
    {
        ("Zoom", @"[\w.-]*\bzoom\.us/(?:j|my|w|s)/"), ("Google Meet", @"meet\.google\.com/[a-z]"), ("Teams", @"teams\.(?:microsoft|live)\.com/(?:l/meetup-join|meet)/"), ("Webex", @"[\w.-]*\bwebex\.com/(?:meet|join|[\w.-]+/j\.php|webappng|wbxmjs)"),
        ("FaceTime", @"facetime\.apple\.com/join"), ("Jitsi", @"meet\.jit\.si/"), ("Whereby", @"[\w.-]*\bwhereby\.com/"), ("GoTo", @"(?:meet\.goto\.com|(?:global\.)?gotomeeting\.com/join|app\.goto\.com/meeting)/?"), ("Slack", @"app\.slack\.com/huddle/"),
    }.Select(k => (k.Item1, new Regex(@"https://" + k.Item2 + @"[^\s<>""')\]]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)))).ToArray();

    public static (string Name, string Url)? Find(CalEvent e)
    {
        foreach (var text in new[] { e.Url, e.Location, e.Notes })
        {
            if (text is null || !text.Contains("https://", StringComparison.OrdinalIgnoreCase)) continue; var t = text.Length > 20000 ? text[..20000] : text;
            try { foreach (var (name, rx) in Kinds) if (rx.Match(t) is { Success: true } m) return (name, m.Value.TrimEnd('.', ',', ';')); } catch (RegexMatchTimeoutException) { }
        }
        return null;
    }
}
