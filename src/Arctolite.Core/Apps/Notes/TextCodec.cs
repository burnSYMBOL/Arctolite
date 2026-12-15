using System.Text;

namespace Arctolite.Core.Apps.Notes;

/// <summary>How a text file's lines end.</summary>
public enum LineEnding { CrLf, Lf, Cr }

/// <summary>What <see cref="TextCodec.Decode"/> found out about a file: its text, encoding and line endings.</summary>
public sealed record DecodedText(string Text, string EncodingName, bool Bom, LineEnding Eol, bool MixedEol);

/// <summary>
/// Reading and writing text files the way a code editor does: the encoding comes from the byte-order mark, or is
/// UTF-8 when the bytes are valid UTF-8, or Windows-1252 (Western) otherwise; line endings are detected from the
/// text. Saving writes the same encoding (and BOM) back, with the chosen line endings.
/// </summary>
public static class TextCodec
{
    /// <summary>The encodings the editor offers in its status bar, by display name.</summary>
    public static readonly IReadOnlyList<string> EncodingNames = new[] { "UTF-8", "UTF-8 with BOM", "UTF-16 LE", "UTF-16 BE", "Western (Windows 1252)" };

    static bool _registered;

    static void EnsureCodePages()
    {
        if (_registered) return;
        _registered = true;
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    /// <summary>The .NET encoding for a display name (UTF-8 without BOM when it's unknown).</summary>
    public static Encoding Get(string name, out bool bom)
    {
        bom = false;
        switch (name)
        {
            case "UTF-8 with BOM": bom = true; return new UTF8Encoding(false);
            case "UTF-16 LE": bom = true; return new UnicodeEncoding(false, false);
            case "UTF-16 BE": bom = true; return new UnicodeEncoding(true, false);
            case "Western (Windows 1252)":
                EnsureCodePages();
                try { return Encoding.GetEncoding(1252); } catch { return Encoding.Latin1; }
            default: return new UTF8Encoding(false);
        }
    }

    /// <summary>Turns a file's bytes into text, detecting the encoding and the line endings.</summary>
    public static DecodedText Decode(byte[] bytes)
    {
        string name;
        string text;
        bool bom = false;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            name = "UTF-8 with BOM"; bom = true;
            text = new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            name = "UTF-16 LE"; bom = true;
            text = new UnicodeEncoding(false, false).GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            name = "UTF-16 BE"; bom = true;
            text = new UnicodeEncoding(true, false).GetString(bytes, 2, bytes.Length - 2);
        }
        else
        {
            try
            {
                text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
                name = "UTF-8";
            }
            catch (DecoderFallbackException)
            {
                name = "Western (Windows 1252)";
                text = Get(name, out _).GetString(bytes);
            }
        }
        var (eol, mixed) = DetectEol(text);
        return new DecodedText(text, name, bom, eol, mixed);
    }

    /// <summary>The most common line ending in the text (Windows' CRLF when there are no line breaks at all).</summary>
    public static (LineEnding eol, bool mixed) DetectEol(string text)
    {
        int crlf = 0, lf = 0, cr = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                else cr++;
            }
            else if (c == '\n') lf++;
        }
        int kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
        if (crlf == 0 && lf == 0 && cr == 0) return (LineEnding.CrLf, false);
        var eol = crlf >= lf && crlf >= cr ? LineEnding.CrLf : lf >= cr ? LineEnding.Lf : LineEnding.Cr;
        return (eol, kinds > 1);
    }

    public static string EolText(LineEnding eol) => eol switch { LineEnding.Lf => "\n", LineEnding.Cr => "\r", _ => "\r\n" };
    public static string EolName(LineEnding eol) => eol switch { LineEnding.Lf => "LF", LineEnding.Cr => "CR", _ => "CRLF" };

    /// <summary>Makes every line break in <paramref name="text"/> the given ending.</summary>
    public static string NormalizeEol(string text, LineEnding eol)
    {
        var target = EolText(eol);
        var sb = new StringBuilder(text.Length + 16);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                sb.Append(target);
            }
            else if (c == '\n') sb.Append(target);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The bytes to write for a file: the text with its line endings and encoding (and BOM when it has one).</summary>
    public static byte[] Encode(string text, string encodingName, LineEnding eol)
    {
        var enc = Get(encodingName, out bool bom);
        var body = enc.GetBytes(NormalizeEol(text, eol));
        if (!bom) return body;
        var pre = encodingName switch
        {
            "UTF-8 with BOM" => new byte[] { 0xEF, 0xBB, 0xBF },
            "UTF-16 LE" => new byte[] { 0xFF, 0xFE },
            "UTF-16 BE" => new byte[] { 0xFE, 0xFF },
            _ => Array.Empty<byte>(),
        };
        var all = new byte[pre.Length + body.Length];
        pre.CopyTo(all, 0);
        body.CopyTo(all, pre.Length);
        return all;
    }

    /// <summary>True when the bytes look like a binary file (a NUL byte in the first 8 KB of a file without a UTF-16 BOM).</summary>
    public static bool LooksBinary(byte[] bytes)
    {
        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))) return false;
        int n = Math.Min(bytes.Length, 8192);
        for (int i = 0; i < n; i++) if (bytes[i] == 0) return true;
        return false;
    }
}
