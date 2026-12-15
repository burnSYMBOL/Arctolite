using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Bible;

// NO UI here: compiled into the tests.

/// <summary>
/// A well-known translation that can't be downloaded because it's under copyright: why, and where to read the
/// current passage instead (BibleGateway and YouVersion are the publishers' own licensed readers).
/// </summary>
public sealed record BibleElsewhereEntry(string Abbreviation, string Name, string Publisher, string Why, int? YouVersionId, string GatewayVersion);

/// <summary>Copyrighted translations: listed honestly, never downloaded, never scraped.</summary>
public static class BibleElsewhere
{
    const string Copyright = "is copyrighted by its publisher and isn't licensed for apps like this one to download or store.";

    public static IReadOnlyList<BibleElsewhereEntry> All { get; } = new BibleElsewhereEntry[]
    {
        new("NKJV", "New King James Version", "Thomas Nelson", "The NKJV " + Copyright, 114, "NKJV"),
        new("NIV", "New International Version", "Biblica", "The NIV " + Copyright, 111, "NIV"),
        new("ESV", "English Standard Version", "Crossway", "The ESV " + Copyright + " You can read it here through Crossway's free ESV API with your own key (see \"ESV (online)\").", 59, "ESV"),
        new("NLT", "New Living Translation", "Tyndale House", "The NLT " + Copyright + " Tyndale's NLT API stops answering on 1 January 2027, so Arctolite doesn't offer it.", 116, "NLT"),
        new("NASB", "New American Standard Bible (2020)", "The Lockman Foundation", "The NASB " + Copyright, 2692, "NASB"),
        new("CSB", "Christian Standard Bible", "Holman Bible Publishers", "The CSB " + Copyright, 1713, "CSB"),
        new("NET", "New English Translation", "Biblical Studies Press", "The NET Bible is free to read online, but its licence doesn't allow redistributing the whole text.", 107, "NET"),
        new("NRSVue", "New Revised Standard Version, Updated Edition", "National Council of Churches", "The NRSVue " + Copyright, null, "NRSVUE"),
        new("AMP", "Amplified Bible", "The Lockman Foundation", "The Amplified Bible " + Copyright, 1588, "AMP"),
        new("MSG", "The Message", "NavPress", "The Message " + Copyright, 97, "MSG"),
    };

    /// <summary>BibleGateway's page for a passage in a version ("https://www.biblegateway.com/passage/?search=John%203%3A16&amp;version=NKJV").</summary>
    public static string GatewayUrl(BibleElsewhereEntry e, BibleReference r) =>
        "https://www.biblegateway.com/passage/?search=" + Uri.EscapeDataString(Plain(r)) + "&version=" + Uri.EscapeDataString(e.GatewayVersion);

    /// <summary>"John 3", "John 3:16", "John 3:16-18", "John 3:16-4:2" (ASCII, for other sites' search boxes).</summary>
    public static string Plain(BibleReference r)
    {
        var s = r.BookInfo.Name + " " + r.Chapter.ToString(CultureInfo.InvariantCulture);
        if (r.WholeChapter && r.EndChapter is null) return s;
        s += ":" + r.FirstVerse.ToString(CultureInfo.InvariantCulture);
        if (r.EndChapter is { } ec && ec != r.Chapter) return s + "-" + ec.ToString(CultureInfo.InvariantCulture) + ":" + r.LastVerse.ToString(CultureInfo.InvariantCulture);
        return r.LastVerse != r.FirstVerse ? s + "-" + r.LastVerse.ToString(CultureInfo.InvariantCulture) : s;
    }

    /// <summary>YouVersion's page (bible.com/bible/114/JHN.3.16-17.NKJV); null when its version number isn't known.</summary>
    public static string? YouVersionUrl(BibleElsewhereEntry e, BibleReference r)
    {
        if (e.YouVersionId is not { } id) return null;
        var code = r.BookInfo.Code;
        var verses = r.Verse is null ? "" : "." + r.FirstVerse.ToString(CultureInfo.InvariantCulture)
            + (r.EndChapter is null && r.LastVerse != r.FirstVerse ? "-" + r.LastVerse.ToString(CultureInfo.InvariantCulture) : "");
        return $"https://www.bible.com/bible/{id}/{code}.{r.Chapter.ToString(CultureInfo.InvariantCulture)}{verses}.{e.Abbreviation.ToUpperInvariant()}";
    }
}

/// <summary>An online passage failed: the message says what to do (wrong key, too many requests, offline…).</summary>
public sealed class BibleOnlineException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The ESV through Crossway's free ESV API (api.esv.org), with the reader's own key, for non-commercial use. Its
/// conditions, which this follows: at most 500 verses (or half a book) per request — one chapter at a time here;
/// at most 500 verses kept locally — <see cref="EsvCache"/>, memory only, never written to disk; the ESV copyright
/// notice and a link to www.esv.org wherever the text is shown; the key is the user's own and never shared.
/// </summary>
public static class EsvApi
{
    public const string SignUpUrl = "https://api.esv.org/account/create-application/";
    public const string TermsUrl = "https://api.esv.org/";
    public const string SiteUrl = "https://www.esv.org";
    public const string Copyright = "Scripture quotations are from the ESV® Bible (The Holy Bible, English Standard Version®), © 2001 by Crossway, a publishing ministry of Good News Publishers. Used by permission. All rights reserved.";
    public const int MaxVersesPerRequest = 500;

    /// <summary>The request for one chapter (or part of one): plain text with verse numbers, no headings or footnotes.</summary>
    public static HttpRequestMessage Request(BibleReference r, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new BibleOnlineException("Add your ESV API key first.");
        if (r.EndChapter is not null && r.EndChapter != r.Chapter) throw new BibleOnlineException("The ESV is read one chapter at a time.");
        int first = r.FirstVerse, last = r.WholeChapter ? r.BookInfo.Verses(r.Chapter) : r.LastVerse;
        if (last - first + 1 > MaxVersesPerRequest) throw new BibleOnlineException("That's more than the ESV API allows in one request.");
        var q = BibleElsewhere.Plain(r);
        var url = "https://api.esv.org/v3/passage/text/?q=" + Uri.EscapeDataString(q)
            + "&include-passage-references=false&include-verse-numbers=true&include-first-verse-numbers=true"
            + "&include-footnotes=false&include-footnote-body=false&include-headings=false&include-short-copyright=false"
            + "&include-copyright=false&include-selahs=true&indent-paragraphs=0&indent-poetry=false";
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Token", key.Trim());
        return req;
    }

    static readonly Regex VerseMark = new(@"\[(\d+)\]", RegexOptions.CultureInvariant);

    /// <summary>
    /// The verses of an answer: {"canonical": "John 3", "parsed": [[43003001, 43003036]], "passages": ["[1] Now… [2] …"]}.
    /// Verse numbers come from the "[n]" marks; the chapter from "parsed".
    /// </summary>
    public static List<Verse> Parse(string json)
    {
        using var d = JsonDocument.Parse(json);
        var root = d.RootElement;
        if (!root.TryGetProperty("passages", out var passages) || passages.ValueKind != JsonValueKind.Array || passages.GetArrayLength() == 0)
            throw new BibleOnlineException("The ESV API didn't find that passage.");
        int start = 0;
        if (root.TryGetProperty("parsed", out var parsed) && parsed.ValueKind == JsonValueKind.Array && parsed.GetArrayLength() > 0
            && parsed[0].ValueKind == JsonValueKind.Array && parsed[0].GetArrayLength() > 0 && parsed[0][0].TryGetInt32(out var s)) start = s;
        if (start <= 0) throw new BibleOnlineException("The ESV API's answer didn't say which passage it was.");
        int book = start / 1_000_000, chapter = start / 1000 % 1000;
        var text = string.Join("\n", passages.EnumerateArray().Select(p => p.GetString() ?? ""));
        var verses = new List<Verse>();
        var marks = VerseMark.Matches(text);
        for (int i = 0; i < marks.Count; i++)
        {
            int from = marks[i].Index + marks[i].Length, to = i + 1 < marks.Count ? marks[i + 1].Index : text.Length;
            var raw = text[from..to];
            bool para = i == 0 || text[..marks[i].Index].TrimEnd(' ').EndsWith('\n');
            var clean = Regex.Replace(raw, @"\s+", " ").Trim();
            clean = Regex.Replace(clean, @"\s*\(ESV\)\s*$", "");
            if (clean.Length == 0) continue;
            verses.Add(new Verse(book, chapter, int.Parse(marks[i].Groups[1].Value, CultureInfo.InvariantCulture), clean, Array.Empty<(int, int)>(), para));
        }
        if (verses.Count == 0) throw new BibleOnlineException("The ESV API's answer had no verses.");
        return verses;
    }

    /// <summary>What an HTTP status from the ESV API means for the reader.</summary>
    public static string Problem(int status) => status switch
    {
        401 or 403 => "The ESV API didn't accept your key. Check it in Bible › Translations › ESV (online).",
        429 => "The ESV API's limit was reached (60 a minute, 1,000 an hour, 5,000 a day). Try again later.",
        _ => $"The ESV API answered {status}.",
    };
}

/// <summary>
/// The ESV verses kept while the app runs: memory only, never more than <see cref="Limit"/> (the API's 500-verse
/// rule); the least recently read chapters go first.
/// </summary>
public sealed class EsvCache
{
    public const int Limit = 500;
    readonly LinkedList<(int Book, int Chapter, List<Verse> Verses)> _chapters = new();

    public int Count => _chapters.Sum(c => c.Verses.Count);

    public List<Verse>? Get(int book, int chapter)
    {
        for (var n = _chapters.First; n is not null; n = n.Next)
            if (n.Value.Book == book && n.Value.Chapter == chapter)
            {
                _chapters.Remove(n);
                _chapters.AddFirst(n);
                return n.Value.Verses;
            }
        return null;
    }

    public void Put(int book, int chapter, List<Verse> verses)
    {
        for (var n = _chapters.First; n is not null; n = n.Next)
            if (n.Value.Book == book && n.Value.Chapter == chapter) { _chapters.Remove(n); break; }
        if (verses.Count > Limit) return;
        _chapters.AddFirst((book, chapter, verses));
        while (Count > Limit && _chapters.Last is not null) _chapters.RemoveLast();
    }

    public void Clear() => _chapters.Clear();
}
