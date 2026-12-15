using System.Text;

namespace Arctolite.Core.Discovery;

/// <summary>Minimal parser for Valve's KeyValues text format (libraryfolders.vdf, appmanifest_*.acf).</summary>
public sealed class VdfNode
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? this[string key] => Values.TryGetValue(key, out var v) ? v : null;
    public VdfNode? Child(string key) => Children.TryGetValue(key, out var c) ? c : null;

    public static VdfNode Parse(string text)
    {
        int i = 0;
        var root = new VdfNode();
        ParseInto(root, text, ref i, topLevel: true);
        return root;
    }

    static void ParseInto(VdfNode node, string s, ref int i, bool topLevel)
    {
        while (true)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return;
            if (s[i] == '}') { i++; if (!topLevel) return; continue; }
            var key = ReadToken(s, ref i);
            if (key is null) return;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '{')
            {
                i++;
                var child = new VdfNode();
                ParseInto(child, s, ref i, topLevel: false);
                node.Children[key] = child;
            }
            else
            {
                var val = ReadToken(s, ref i);
                if (val is null) return;
                node.Values[key] = val;
            }
        }
    }

    static void SkipWs(string s, ref int i)
    {
        while (i < s.Length)
        {
            if (char.IsWhiteSpace(s[i])) { i++; continue; }
            if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            break;
        }
    }

    static string? ReadToken(string s, ref int i)
    {
        SkipWs(s, ref i);
        if (i >= s.Length) return null;
        var sb = new StringBuilder();
        if (s[i] == '"')
        {
            i++;
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                    sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                }
                else sb.Append(s[i]);
                i++;
            }
            i++; // closing quote
            return sb.ToString();
        }
        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '{' && s[i] != '}') sb.Append(s[i++]);
        return sb.ToString();
    }
}
