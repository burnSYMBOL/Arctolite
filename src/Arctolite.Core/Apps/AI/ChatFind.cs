using System.Globalization;

namespace Arctolite.Core.Apps.AI;

/// <summary>Finding words in a chat the way people expect: capitals and accents don't matter, and a straight ' finds a curly ’.</summary>
public static class ChatFind
{
    /// <summary>Where the words are next, from <paramref name="from"/> on (-1: nowhere), and how much of the text they take.</summary>
    public static int Next(string text, string words, int from, out int length)
    {
        length = 0; if (words.Length == 0 || from >= text.Length) return -1; text = text.Replace('’', '\''); words = words.Replace('’', '\'');
        int at = CultureInfo.InvariantCulture.CompareInfo.IndexOf(text.AsSpan(from), words, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace, out length); return at < 0 || length == 0 ? -1 : at + from;
    }
}
