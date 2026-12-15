using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>A paper / book / package found by a tool, for compact text and a card.</summary>
public sealed record FoundItem(string Title, string Url, string Line, string? Detail = null);

static class Listing
{
    /// <summary>A numbered list: compact text for the model and a Markdown card.</summary>
    public static (string Text, string Markdown) Render(string heading, IReadOnlyList<FoundItem> items, string credit)
    {
        var text = new StringBuilder(heading).Append('\n');
        var md = new StringBuilder("**").Append(heading).Append("**\n\n");
        int i = 0;
        foreach (var it in items)
        {
            i++;
            text.Append($"{i}. {it.Title} — {it.Line}{(it.Detail is null ? "" : ". " + ToolText.Clip(it.Detail, 260))} <{it.Url}>\n");
            md.Append($"{i}. [{Escape(it.Title)}]({it.Url}) — {it.Line}\n");
        }
        md.Append('\n').Append(credit);
        return (ToolText.Clip(text.ToString()), md.ToString());
    }

    public static string Escape(string s) => s.Replace("[", "\\[").Replace("]", "\\]");
}

// ==================================================================================================== OpenAlex

public sealed partial class ResearchTool : WebTool
{
    public override string Key => "research";
    public override string Name => "Scientific research";
    public override string Category => "Science";
    public override string Description => "Finds peer-reviewed papers and studies (OpenAlex): titles, authors, year, journal, citations and abstracts.";
    public override string Example => "research on intermittent fasting and longevity";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "research on " + input;
    public override string Busy => "Searching scientific literature…";

    [GeneratedRegex(@"^(?:find\s+|show\s+me\s+|search\s+(?:for\s+)?|any\s+|list\s+|what\s+(?:does|do)\s+)?(?:the\s+)?(?:latest\s+|recent\s+|new\s+|top\s+|most\s+cited\s+)?(?:scientific\s+|academic\s+|peer[-\s]reviewed\s+|published\s+)?(?:(?:research|scientific|academic|journal)\s+)?(?:research|studies|study|papers|paper|articles|literature|publications|evidence|meta-analys[ie]s|systematic\s+reviews?)\s+(?:say\s+)?(?:on|about|into|regarding|for|of|that\s+(?:show|prove|link))\s+(?<q>.{3,120})$|\bopenalex\b\s*:?\s*(?<q>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public static string? Query(string question)
    {
        var m = Words().Match(Regex.Replace(question.Trim().TrimEnd('?', '.'), @"\s+", " "));
        return m.Success ? m.Groups["q"].Value.Trim() : null;
    }

    public override double Match(string question) => question.Length < 200 && Query(question) is not null ? (Regex.IsMatch(question, @"\bopenalex\b|peer[-\s]reviewed|scientific|academic|studies|meta-analys", RegexOptions.IgnoreCase) ? 0.9 : 0.8) : 0;

    public static string Url(string q) =>
        "https://api.openalex.org/works?search=" + ToolHttp.Q(q) + "&per-page=5&select=id,doi,display_name,publication_year,cited_by_count,authorships,primary_location,abstract_inverted_index,type";

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Query(question) is not { } q) return null;
        var json = await ToolHttp.GetStringAsync(ctx, Url(q), ct).ConfigureAwait(false);
        return json is null ? null : Build(json, q);
    }

    /// <summary>OpenAlex stores abstracts as word → positions; this puts them back in order.</summary>
    public static string Abstract(JsonElement inverted)
    {
        if (inverted.ValueKind != JsonValueKind.Object) return "";
        var words = new SortedDictionary<int, string>();
        foreach (var p in inverted.EnumerateObject())
            foreach (var pos in p.Value.Items())
                if (pos.TryGetInt32(out var i)) words[i] = p.Name;
        return string.Join(" ", words.Values);
    }

    public ToolOutput? Build(string json, string q)
    {
        using var doc = JsonDocument.Parse(json);
        var items = new List<FoundItem>();
        foreach (var w in doc.RootElement.Items("results"))
        {
            var title = ToolText.StripTags(w.Str("display_name"));
            if (title.Length == 0) continue;
            var authors = w.Items("authorships").Select(a => a.Prop("author").Str("display_name")).Where(x => x is not null).ToList();
            var by = authors.Count == 0 ? "" : authors.Count > 3 ? $"{authors[0]} et al." : string.Join(", ", authors);
            var venue = w.Prop("primary_location").Prop("source").Str("display_name");
            var year = w.Str("publication_year");
            var cites = w.Dbl("cited_by_count");
            var url = w.Str("doi") ?? w.Str("id") ?? "";
            var line = string.Join(", ", new[] { by, venue, year, double.IsFinite(cites) ? $"cited {cites:#,0} times" : null }.Where(x => !string.IsNullOrEmpty(x)));
            items.Add(new FoundItem(title, url, line, Abstract(w.Prop("abstract_inverted_index")) is { Length: > 0 } ab ? ab : null));
        }
        if (items.Count == 0) return null;
        var (text, md) = Listing.Render($"Research on \"{q}\" (OpenAlex)", items, "Source: OpenAlex");
        return Source("Research: " + q, text, md, "https://openalex.org/works?search=" + ToolHttp.Q(q));
    }
}

// ==================================================================================================== arXiv

public sealed partial class ArxivTool : WebTool
{
    public override string Key => "arxiv";
    public override string Name => "arXiv papers";
    public override string Category => "Science";
    public override string Description => "Searches arXiv preprints (physics, maths, computer science, AI…), newest or most relevant first.";
    public override string Example => "latest arxiv papers on diffusion models";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "arxiv " + input;
    public override string Busy => "Searching arXiv…";

    [GeneratedRegex(@"\b(?:arxiv|arxiv\.org|pre-?prints?)\b", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\b(?:\d{4}\.\d{4,5}(?:v\d+)?)\b")] private static partial Regex Id();

    public override double Match(string question) => question.Length < 200 && Words().IsMatch(question) && !Explaining.IsMatch(question) ? 0.93 : 0;

    public static string? Query(string question)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.'), @"\s+", " ");
        q = Regex.Replace(q, @"\b(?:find|show\s+me|search|list|get|any|what\s+are\s+(?:the\s+)?|on|the|latest|recent|newest|new|top|arxiv(?:\.org)?|pre-?prints?|papers?|articles?|about|for|regarding|in|from)\b", " ", RegexOptions.IgnoreCase);
        q = Regex.Replace(q, @"\s+", " ").Trim(' ', ':', ',');
        return q.Length >= 2 ? q : null;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        string url;
        if (Id().Match(question) is { Success: true } id) url = "https://export.arxiv.org/api/query?id_list=" + id.Value;
        else
        {
            if (Query(question) is not { } q) return null;
            bool newest = Regex.IsMatch(question, @"\b(?:latest|recent|newest|new)\b", RegexOptions.IgnoreCase);
            var terms = string.Join(" AND ", q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8).Select(t => "all:" + t));
            url = $"https://export.arxiv.org/api/query?search_query={ToolHttp.Q(terms)}&start=0&max_results=5&sortBy={(newest ? "submittedDate" : "relevance")}&sortOrder=descending";
        }
        var xml = await ToolHttp.GetStringAsync(ctx, url, ct, "application/atom+xml").ConfigureAwait(false);
        return xml is null ? null : Build(xml, Query(question) ?? "");
    }

    static readonly XNamespace A = "http://www.w3.org/2005/Atom";
    static readonly XNamespace Ax = "http://arxiv.org/schemas/atom";

    public ToolOutput? Build(string xml, string q)
    {
        var doc = XDocument.Parse(xml);
        var items = new List<FoundItem>();
        foreach (var e in doc.Root?.Elements(A + "entry") ?? Enumerable.Empty<XElement>())
        {
            var title = Regex.Replace(e.Element(A + "title")?.Value ?? "", @"\s+", " ").Trim();
            if (title.Length == 0 || title == "Error") continue;
            var url = e.Elements(A + "link").FirstOrDefault(l => (string?)l.Attribute("rel") == "alternate")?.Attribute("href")?.Value ?? e.Element(A + "id")?.Value ?? "";
            var authors = e.Elements(A + "author").Select(a => a.Element(A + "name")?.Value).Where(x => x is not null).ToList();
            var by = authors.Count > 3 ? $"{authors[0]} et al." : string.Join(", ", authors);
            var published = DateTime.TryParse(e.Element(A + "published")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
            var cat = e.Element(Ax + "primary_category")?.Attribute("term")?.Value;
            var summary = Regex.Replace(e.Element(A + "summary")?.Value ?? "", @"\s+", " ").Trim();
            items.Add(new FoundItem(title, url.Replace("http://", "https://"), string.Join(", ", new[] { by, published, cat }.Where(x => !string.IsNullOrEmpty(x))), summary.Length > 0 ? summary : null));
        }
        if (items.Count == 0) return null;
        var (text, md) = Listing.Render(q.Length > 0 ? $"arXiv preprints on \"{q}\"" : "arXiv preprint", items, "Preprints aren't peer-reviewed. Thank you to arXiv for use of its open access interoperability.");
        return Source("arXiv: " + q, text, md, q.Length > 0 ? "https://arxiv.org/search/?query=" + ToolHttp.Q(q) + "&searchtype=all" : items[0].Url);
    }
}

// ==================================================================================================== Crossref citations

public sealed partial class CitationTool : WebTool
{
    public override string Key => "cite";
    public override string Name => "Citations";
    public override string Category => "Science";
    public override string Description => "Looks up a DOI or a paper title on Crossref and formats the citation (APA, MLA, Chicago, BibTeX).";
    public override string Example => "cite doi 10.1038/nature14539 in APA";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "cite " + input;
    public override string Busy => "Looking up the citation…";

    [GeneratedRegex(@"\b10\.\d{4,9}/[^\s""<>]+")] private static partial Regex Doi();
    [GeneratedRegex(@"^(?:please\s+)?(?:cite|citation\s+(?:for|of)|(?:apa|mla|chicago|bibtex|harvard)\s+(?:citation|reference)\s+(?:for|of)|reference\s+for|bibtex\s+(?:for|of))\s+(?:the\s+)?(?:paper\s+|article\s+|study\s+)?[""“]?(?<t>.{8,200}?)[""”]?(?:\s+in\s+(?:apa|mla|chicago|bibtex|harvard)(?:\s+(?:style|format))?)?$", RegexOptions.IgnoreCase)] private static partial Regex ByTitle();

    public override double Match(string question)
    {
        if (question.Length > 400 || Regex.IsMatch(question, @"^\s*(?:how\s+(?:do|to|should)|what\s+is\s+(?:a|the)\s+|why)\b", RegexOptions.IgnoreCase)) return 0;
        if (Doi().IsMatch(question)) return Regex.IsMatch(question, @"\b(?:cite|citation|reference|bibtex|apa|mla|doi|paper|look\s*up)\b", RegexOptions.IgnoreCase) ? 0.95 : 0.85;
        return ByTitle().IsMatch(question.Trim().TrimEnd('?', '.')) ? 0.88 : 0;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        string? json;
        var doi = Doi().Match(question);
        if (doi.Success)
            json = await ToolHttp.GetStringAsync(ctx, "https://api.crossref.org/works/" + Uri.EscapeDataString(doi.Value.TrimEnd('.', ',', ')')), ct).ConfigureAwait(false);
        else
        {
            var t = ByTitle().Match(question.Trim().TrimEnd('?', '.'));
            if (!t.Success) return null;
            json = await ToolHttp.GetStringAsync(ctx, "https://api.crossref.org/works?rows=1&query.bibliographic=" + ToolHttp.Q(t.Groups["t"].Value), ct).ConfigureAwait(false);
        }
        return json is null ? null : Build(json, question);
    }

    public sealed record Work(string Title, List<(string Given, string Family)> Authors, string? Journal, int? Year, string? Volume, string? Issue, string? Pages, string Doi, string? Publisher, string Type);

    public static Work? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var m = doc.RootElement.Prop("message");
        if (m.Prop("items").ValueKind == JsonValueKind.Array) m = m.Items("items").FirstOrDefault();
        if (m.ValueKind != JsonValueKind.Object) return null;
        var title = ToolText.StripTags(m.Items("title").Select(x => x.GetString()).FirstOrDefault());
        var doi = m.Str("DOI");
        if (string.IsNullOrEmpty(title) || doi is null) return null;
        var authors = m.Items("author").Select(a => (a.Str("given") ?? "", a.Str("family") ?? a.Str("name") ?? "")).Where(a => a.Item2.Length > 0).ToList();
        int? year = null;
        foreach (var k in new[] { "published-print", "published-online", "published", "issued", "created" })
        {
            var parts = m.Prop(k).Items("date-parts").FirstOrDefault();
            if (parts.ValueKind == JsonValueKind.Array && parts.GetArrayLength() > 0 && parts[0].TryGetInt32(out var y)) { year = y; break; }
        }
        return new Work(title, authors, m.Items("container-title").Select(x => x.GetString()).FirstOrDefault(), year, m.Str("volume"), m.Str("issue"), m.Str("page"), doi, m.Str("publisher"), m.Str("type") ?? "");
    }

    static string Initials(string given) => string.Join(" ", given.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries).Select(g => g[0] + "."));

    public static string Apa(Work w)
    {
        var a = w.Authors.Select(x => $"{x.Family}, {Initials(x.Given)}".TrimEnd(',', ' ')).ToList();
        string authors = a.Count switch { 0 => "", 1 => a[0], <= 20 => string.Join(", ", a.Take(a.Count - 1)) + ", & " + a[^1], _ => string.Join(", ", a.Take(19)) + ", … " + a[^1] };
        var sb = new StringBuilder();
        if (authors.Length > 0) sb.Append(authors).Append(' ');
        sb.Append($"({(w.Year?.ToString(CultureInfo.InvariantCulture) ?? "n.d.")}). {w.Title}.");
        if (w.Journal is not null) sb.Append($" *{w.Journal}*");
        if (w.Volume is not null) sb.Append($", *{w.Volume}*");
        if (w.Issue is not null) sb.Append($"({w.Issue})");
        if (w.Pages is not null) sb.Append($", {w.Pages.Replace('-', '–')}");
        if (w.Journal is not null) sb.Append('.');
        sb.Append($" https://doi.org/{w.Doi}");
        return sb.ToString();
    }

    public static string Mla(Work w)
    {
        string authors = w.Authors.Count switch
        {
            0 => "", 1 => $"{w.Authors[0].Family}, {w.Authors[0].Given}. ", 2 => $"{w.Authors[0].Family}, {w.Authors[0].Given}, and {w.Authors[1].Given} {w.Authors[1].Family}. ",
            _ => $"{w.Authors[0].Family}, {w.Authors[0].Given}, et al. ",
        };
        var parts = new List<string>();
        if (w.Journal is not null) parts.Add($"*{w.Journal}*");
        if (w.Volume is not null) parts.Add($"vol. {w.Volume}");
        if (w.Issue is not null) parts.Add($"no. {w.Issue}");
        if (w.Year is not null) parts.Add(w.Year.Value.ToString(CultureInfo.InvariantCulture));
        if (w.Pages is not null) parts.Add($"pp. {w.Pages.Replace('-', '–')}");
        parts.Add($"https://doi.org/{w.Doi}");
        return $"{authors}“{w.Title}.” {string.Join(", ", parts)}.";
    }

    public static string Chicago(Work w)
    {
        string authors = w.Authors.Count switch
        {
            0 => "", 1 => $"{w.Authors[0].Family}, {w.Authors[0].Given}. ",
            _ => $"{w.Authors[0].Family}, {w.Authors[0].Given}, " + string.Join(", ", w.Authors.Skip(1).Take(w.Authors.Count > 10 ? 6 : 9).Select(a => $"{a.Given} {a.Family}")) + (w.Authors.Count > 10 ? ", et al. " : ". "),
        };
        if (w.Authors.Count is > 1 and <= 10) authors = authors[..authors.LastIndexOf(", ", StringComparison.Ordinal)] + ", and " + authors[(authors.LastIndexOf(", ", StringComparison.Ordinal) + 2)..];
        return $"{authors}“{w.Title}.” {(w.Journal is null ? "" : $"*{w.Journal}* ")}{w.Volume}{(w.Issue is null ? "" : $", no. {w.Issue}")} ({w.Year}){(w.Pages is null ? "" : $": {w.Pages.Replace('-', '–')}")}. https://doi.org/{w.Doi}.";
    }

    public static string BibTeX(Work w)
    {
        var key = (w.Authors.FirstOrDefault().Family ?? "ref").ToLowerInvariant().Replace(" ", "") + (w.Year?.ToString(CultureInfo.InvariantCulture) ?? "") + (Regex.Match(w.Title, @"[A-Za-z]{4,}").Value.ToLowerInvariant());
        var kind = w.Type switch { "journal-article" => "article", "book" => "book", "book-chapter" => "incollection", "proceedings-article" => "inproceedings", _ => "misc" };
        var sb = new StringBuilder($"@{kind}{{{Regex.Replace(key, @"[^a-z0-9]", "")},\n");
        void F(string k, string? v) { if (!string.IsNullOrEmpty(v)) sb.Append($"  {k} = {{{v}}},\n"); }
        F("title", w.Title);
        F("author", string.Join(" and ", w.Authors.Select(a => $"{a.Family}, {a.Given}".TrimEnd(',', ' '))));
        F(kind == "inproceedings" ? "booktitle" : "journal", w.Journal);
        F("year", w.Year?.ToString(CultureInfo.InvariantCulture));
        F("volume", w.Volume); F("number", w.Issue); F("pages", w.Pages?.Replace("-", "--")); F("publisher", w.Publisher); F("doi", w.Doi);
        return sb.ToString().TrimEnd(',', '\n') + "\n}";
    }

    public ToolOutput? Build(string json, string question)
    {
        if (Parse(json) is not { } w) return null;
        var style = Regex.Match(question, @"\b(apa|mla|chicago|bibtex|harvard)\b", RegexOptions.IgnoreCase).Value.ToLowerInvariant();
        var apa = Apa(w);
        string main = style switch { "mla" => Mla(w), "chicago" => Chicago(w), "bibtex" => BibTeX(w), _ => apa };
        var label = style switch { "mla" => "MLA", "chicago" => "Chicago", "bibtex" => "BibTeX", "harvard" => "APA (close to Harvard)", _ => "APA 7" };
        var md = $"**{label}**\n\n" + (style == "bibtex" ? ToolText.Code(main, "bibtex") : main) + (style == "bibtex" ? "\n\n**APA 7**\n\n" + apa : "\n\n**BibTeX**\n" + ToolText.Code(BibTeX(w), "bibtex")) + "\n\nMetadata: Crossref";
        var text = $"{label} citation: {main.Replace("*", "")}\nTitle: {w.Title}. Authors: {string.Join(", ", w.Authors.Take(8).Select(a => (a.Given + " " + a.Family).Trim()))}{(w.Authors.Count > 8 ? " et al." : "")}. {w.Journal} {w.Year}. DOI {w.Doi}.";
        return Instant("Citation", text, md, "https://doi.org/" + w.Doi);
    }
}

// ==================================================================================================== Open Library

public sealed partial class BooksTool : WebTool
{
    public override string Key => "books";
    public override string Name => "Books";
    public override string Category => "Reference";
    public override string Description => "Finds books by title, author, subject or ISBN on Open Library: authors, first published, editions, subjects.";
    public override string Example => "books by Ursula K. Le Guin";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "open library " + input;
    public override string Busy => "Searching Open Library…";

    [GeneratedRegex(@"^(?:(?:list\s+|find\s+|show\s+me\s+|what\s+are\s+(?:some\s+)?|the\s+)?(?:books?|novels?)\s+(?:written\s+)?by\s+(?<author>.+)|who\s+(?:wrote|is\s+the\s+author\s+of)\s+(?:the\s+book\s+|the\s+novel\s+)?(?<title>.+)|(?:find\s+|look\s+up\s+)?(?:the\s+)?book\s+(?:called\s+|titled\s+|named\s+)?[""“](?<title>.+)[""”]|(?:find\s+|look\s+up\s+)?(?:books?|novels?)\s+(?:about|on)\s+(?<subject>.+)|(?:when\s+was\s+)(?<title>.+?)\s+(?:published|written)|open\s*library\s+(?<q>.+))$", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\bisbn(?:-1[03])?:?\s*(?<isbn>(?:97[89][\s-]?)?(?:\d[\s-]?){9}[\dXx])\b|\b(?<isbn>97[89]\d{10})\b", RegexOptions.IgnoreCase)] private static partial Regex Isbn();

    public override double Match(string question)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.'), @"\s+", " ");
        if (q.Length > 160) return 0;
        if (Isbn().IsMatch(q)) return 0.93;
        var m = Words().Match(q);
        if (!m.Success) return 0;
        if (m.Groups["title"].Success && q.StartsWith("who wrote", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(m.Groups["title"].Value, @"\b(?:song|lyrics|constitution|declaration|bible|law|code|letter|email|this)\b", RegexOptions.IgnoreCase)) return 0;
        return m.Groups["subject"].Success ? 0.75 : 0.88;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.'), @"\s+", " ");
        const string fields = "&fields=key,title,author_name,first_publish_year,edition_count,subject,number_of_pages_median,isbn&limit=5";
        string url, heading;
        var isbn = Isbn().Match(q);
        var m = Words().Match(q);
        if (isbn.Success) { var n = Regex.Replace(isbn.Groups["isbn"].Value, @"[\s-]", ""); url = "https://openlibrary.org/search.json?isbn=" + n + fields; heading = "ISBN " + n; }
        else if (m.Groups["author"].Success) { url = "https://openlibrary.org/search.json?sort=editions&author=" + ToolHttp.Q(m.Groups["author"].Value) + fields; heading = "Books by " + m.Groups["author"].Value; }
        else if (m.Groups["title"].Success) { url = "https://openlibrary.org/search.json?title=" + ToolHttp.Q(m.Groups["title"].Value.Trim('"', '“', '”')) + fields; heading = m.Groups["title"].Value.Trim('"', '“', '”'); }
        else if (m.Groups["subject"].Success) { url = "https://openlibrary.org/search.json?sort=editions&q=" + ToolHttp.Q(m.Groups["subject"].Value) + fields; heading = "Books about " + m.Groups["subject"].Value; }
        else if (m.Groups["q"].Success) { url = "https://openlibrary.org/search.json?q=" + ToolHttp.Q(m.Groups["q"].Value) + fields; heading = m.Groups["q"].Value; }
        else return null;
        var json = await ToolHttp.GetStringAsync(ctx, url, ct).ConfigureAwait(false);
        return json is null ? null : Build(json, heading);
    }

    public ToolOutput? Build(string json, string heading)
    {
        using var doc = JsonDocument.Parse(json);
        var items = new List<FoundItem>();
        foreach (var d in doc.RootElement.Items("docs").Take(5))
        {
            var title = d.Str("title");
            if (string.IsNullOrEmpty(title)) continue;
            var authors = string.Join(", ", d.Items("author_name").Take(3).Select(x => x.GetString()));
            var year = d.Str("first_publish_year");
            var eds = d.Dbl("edition_count");
            var pages = d.Dbl("number_of_pages_median");
            var subjects = string.Join(", ", d.Items("subject").Take(5).Select(x => x.GetString()));
            var line = string.Join(", ", new[] { authors, year is null ? null : "first published " + year, double.IsFinite(eds) ? $"{eds:#,0} editions" : null, double.IsFinite(pages) ? $"~{pages:0} pages" : null }.Where(x => !string.IsNullOrEmpty(x)));
            items.Add(new FoundItem(title, "https://openlibrary.org" + d.Str("key"), line, subjects.Length > 0 ? "Subjects: " + subjects : null));
        }
        if (items.Count == 0) return null;
        var (text, md) = Listing.Render(heading + " (Open Library)", items, "Source: Open Library");
        return Source(heading, text, md, items[0].Url);
    }
}

// ==================================================================================================== GitHub

public sealed partial class GitHubTool : WebTool
{
    public override string Key => "github";
    public override string Name => "GitHub repositories";
    public override string Category => "Developer";
    public override string Description => "A GitHub repository's description, stars, language, licence, latest release and activity, or a repository search.";
    public override string Example => "github repo dotnet/runtime";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : Regex.IsMatch(input, @"^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$") ? "github repo " + input : "search github for " + input;
    public override string Busy => "Asking GitHub…";

    [GeneratedRegex(@"github\.com/(?<o>[A-Za-z0-9-]{1,39})/(?<r>[A-Za-z0-9._-]{1,100})", RegexOptions.IgnoreCase)] private static partial Regex RepoUrl();
    [GeneratedRegex(@"\b(?:github|gh)\s+(?:repo(?:sitory)?\s+|project\s+)?(?<o>[A-Za-z0-9-]{1,39})/(?<r>[A-Za-z0-9._-]{1,100})\b|\b(?<o>[A-Za-z0-9-]{1,39})/(?<r>[A-Za-z0-9._-]{1,100})\s+(?:on\s+github|github\s+(?:repo|stars))\b|\b(?:stars|releases?|latest\s+release|license|issues)\s+(?:of|for|on)\s+(?<o>[A-Za-z0-9-]{1,39})/(?<r>[A-Za-z0-9._-]{1,100})\b", RegexOptions.IgnoreCase)] private static partial Regex Repo();
    [GeneratedRegex(@"^(?:search\s+github\s+for|github\s+(?:repos?|repositories|projects)\s+(?:for|about|on)|(?:find|search\s+for)\s+(?:a\s+)?(?:github\s+)?(?:repos?|repositories)\s+(?:for|about|on|that)|github\s+search)\s+(?<q>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Search();

    public override double Match(string question)
    {
        if (question.Length > 200 || Regex.IsMatch(question, @"^\s*(?:how\s+(?:do|to)|what\s+is\s+(?:a\s+)?(?:git|github)\b)", RegexOptions.IgnoreCase)) return 0;
        if (Repo().IsMatch(question) || RepoUrl().IsMatch(question) && Regex.IsMatch(question, @"\b(?:stars|repo|about|what|info|release|license|tell)\b", RegexOptions.IgnoreCase)) return 0.93;
        return Search().IsMatch(question.Trim().TrimEnd('?', '.')) ? 0.9 : 0;
    }

    static readonly (string, string)[] Headers = { ("Accept", "application/vnd.github+json"), ("X-GitHub-Api-Version", "2022-11-28") };

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var m = Repo().Match(question);
        if (!m.Success) m = RepoUrl().Match(question);
        if (m.Success)
        {
            var full = $"{m.Groups["o"].Value}/{m.Groups["r"].Value.TrimEnd('.')}".Replace(".git", "");
            var json = await ToolCache.GetAsync("gh:" + full, TimeSpan.FromHours(1), () => ToolHttp.GetStringAsync(ctx, "https://api.github.com/repos/" + full, ct, "application/vnd.github+json", Headers)).ConfigureAwait(false);
            if (json is null) return null;
            string? release = null;
            try { release = await ToolCache.GetAsync("ghr:" + full, TimeSpan.FromHours(1), () => ToolHttp.GetStringAsync(ctx, $"https://api.github.com/repos/{full}/releases/latest", ct, "application/vnd.github+json", Headers)).ConfigureAwait(false); }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            return BuildRepo(json, release);
        }
        var s = Search().Match(question.Trim().TrimEnd('?', '.'));
        if (!s.Success) return null;
        var q = s.Groups["q"].Value;
        var res = await ToolCache.GetAsync("ghs:" + q, TimeSpan.FromHours(1), () => ToolHttp.GetStringAsync(ctx, "https://api.github.com/search/repositories?per_page=5&q=" + ToolHttp.Q(q), ct, "application/vnd.github+json", Headers)).ConfigureAwait(false);
        return res is null ? null : BuildSearch(res, q);
    }

    static string Ago(string? iso)
    {
        if (!DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) return "";
        return d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }

    public ToolOutput? BuildRepo(string json, string? releaseJson)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var full = r.Str("full_name");
        if (full is null) return null;
        string? release = null;
        if (releaseJson is not null)
        {
            using var rd = JsonDocument.Parse(releaseJson);
            if (rd.RootElement.Str("tag_name") is { } tag) release = $"{tag} ({Ago(rd.RootElement.Str("published_at"))})";
        }
        var rows = new List<(string, string)>
        {
            ("Description", r.Str("description") ?? ""), ("Stars", r.Dbl("stargazers_count").ToString("#,0", CultureInfo.InvariantCulture)), ("Forks", r.Dbl("forks_count").ToString("#,0", CultureInfo.InvariantCulture)),
            ("Open issues", r.Dbl("open_issues_count").ToString("#,0", CultureInfo.InvariantCulture)), ("Language", r.Str("language") ?? ""), ("Licence", r.Prop("license").Str("spdx_id") ?? r.Prop("license").Str("name") ?? ""),
            ("Latest release", release ?? ""), ("Last push", Ago(r.Str("pushed_at"))), ("Created", Ago(r.Str("created_at"))), ("Homepage", r.Str("homepage") ?? ""),
            ("Topics", string.Join(", ", r.Items("topics").Take(8).Select(x => x.GetString()))), ("Archived", r.Str("archived") == "true" ? "yes" : ""),
        };
        rows.RemoveAll(x => string.IsNullOrWhiteSpace(x.Item2));
        var url = r.Str("html_url") ?? "https://github.com/" + full;
        return Source(full + " — GitHub", $"GitHub repository {full}:\n" + ToolText.Lines(rows), $"**[{full}]({url})**\n\n" + ToolText.Table(rows, "", ""), url);
    }

    public ToolOutput? BuildSearch(string json, string q)
    {
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.Items("items").Take(5).Select(r => new FoundItem(r.Str("full_name") ?? "", r.Str("html_url") ?? "",
            $"★ {r.Dbl("stargazers_count"):#,0}{(r.Str("language") is { } l ? ", " + l : "")}, updated {Ago(r.Str("pushed_at"))}", r.Str("description"))).Where(x => x.Title.Length > 0).ToList();
        if (items.Count == 0) return null;
        var (text, md) = Listing.Render($"GitHub repositories for \"{q}\"", items, "Source: GitHub");
        return Source("GitHub: " + q, text, md, "https://github.com/search?type=repositories&q=" + ToolHttp.Q(q));
    }
}

// ==================================================================================================== PyPI and npm

public sealed partial class PyPiTool : WebTool
{
    public override string Key => "pypi";
    public override string Name => "Python packages";
    public override string Category => "Developer";
    public override string Description => "A Python package's latest version, summary, licence, Python requirement and links (PyPI).";
    public override string Example => "pypi requests";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "pypi " + input.Split(' ')[0];
    public override string Busy => "Asking PyPI…";

    [GeneratedRegex(@"\b(?:pypi|pip\s+install|pip3\s+install)\s+(?:package\s+)?(?<p>[A-Za-z0-9][A-Za-z0-9._-]{0,80})|\bpython\s+(?:package|library|module|lib)\s+(?<p>[A-Za-z0-9][A-Za-z0-9._-]{0,80})|\b(?<p>[A-Za-z0-9][A-Za-z0-9._-]{0,80})\s+(?:on\s+pypi|python\s+package|pypi\s+package)\b|\blatest\s+version\s+of\s+(?<p>[A-Za-z0-9][A-Za-z0-9._-]{0,80})\s+(?:on\s+pypi|python\s+package|for\s+python)", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public static string? Package(string q)
    {
        var m = Words().Match(q);
        if (!m.Success) return null;
        var p = m.Groups["p"].Value.Trim('.', '-');
        return p.Length == 0 || p.Equals("package", StringComparison.OrdinalIgnoreCase) || p.Equals("for", StringComparison.OrdinalIgnoreCase) ? null : p;
    }

    public override double Match(string question) => question.Length < 160 && !Explaining.IsMatch(question) && Package(question) is not null ? 0.92 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Package(question) is not { } p) return null;
        var json = await ToolHttp.GetStringAsync(ctx, $"https://pypi.org/pypi/{Uri.EscapeDataString(p)}/json", ct).ConfigureAwait(false);
        return json is null ? Source("PyPI: " + p, $"There is no package called \"{p}\" on PyPI.", $"No package called **{p}** on PyPI.", "https://pypi.org/search/?q=" + ToolHttp.Q(p)) : Build(json);
    }

    public ToolOutput? Build(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var info = doc.RootElement.Prop("info");
        var name = info.Str("name");
        if (name is null) return null;
        var released = doc.RootElement.Items("urls").Select(u => u.Str("upload_time_iso_8601") ?? u.Str("upload_time")).FirstOrDefault();
        var license = info.Str("license_expression") ?? info.Str("license");
        if (license is { Length: > 60 }) license = license[..60] + "…";
        var urls = info.Prop("project_urls");
        var home = urls.ValueKind == JsonValueKind.Object ? urls.EnumerateObject().Select(p => p.Value.GetString()).FirstOrDefault(u => u is not null) : info.Str("home_page");
        var rows = new List<(string, string)>
        {
            ("Summary", info.Str("summary") ?? ""), ("Latest version", info.Str("version") ?? ""), ("Released", DateTime.TryParse(released, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : ""),
            ("Requires Python", info.Str("requires_python") ?? ""), ("Licence", license ?? ""), ("Author", info.Str("author") ?? info.Str("author_email") ?? ""),
            ("Releases", doc.RootElement.Prop("releases").ValueKind == JsonValueKind.Object ? doc.RootElement.Prop("releases").EnumerateObject().Count().ToString(CultureInfo.InvariantCulture) : ""),
            ("Homepage", home ?? ""), ("Install", $"pip install {name}"),
        };
        rows.RemoveAll(r => string.IsNullOrWhiteSpace(r.Item2));
        var url = info.Str("package_url") ?? $"https://pypi.org/project/{name}/";
        return Source(name + " — PyPI", $"Python package {name}:\n" + ToolText.Lines(rows), $"**[{name}]({url})** {info.Str("version")}\n\n" + ToolText.Table(rows, "", ""), url);
    }
}

public sealed partial class NpmTool : WebTool
{
    public override string Key => "npm";
    public override string Name => "JavaScript packages";
    public override string Category => "Developer";
    public override string Description => "An npm package's latest version, description, licence, weekly downloads and links (npm registry).";
    public override string Example => "npm package react";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "npm package " + input.Split(' ')[0];
    public override string Busy => "Asking npm…";

    [GeneratedRegex(@"\b(?:npm|yarn\s+add|pnpm\s+add|npm\s+install|npm\s+i)\s+(?:package\s+|install\s+|i\s+)?(?<p>@?[a-z0-9][a-z0-9._-]{0,80}(?:/[a-z0-9][a-z0-9._-]{0,80})?)|\b(?:node|javascript|js|typescript)\s+(?:package|library|module)\s+(?<p>@?[a-z0-9][a-z0-9._-]{0,80}(?:/[a-z0-9._-]+)?)|\b(?<p>@?[a-z0-9][a-z0-9._-]{0,80}(?:/[a-z0-9._-]+)?)\s+(?:on\s+npm|npm\s+package)\b", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public static string? Package(string q)
    {
        var m = Words().Match(q);
        if (!m.Success) return null;
        var p = m.Groups["p"].Value.ToLowerInvariant();
        return p is "package" or "install" or "for" or "run" or "start" or "test" or "init" or "i" or "ci" or "update" ? null : p;
    }

    public override double Match(string question) => question.Length < 160 && !Explaining.IsMatch(question) && !Regex.IsMatch(question, @"\bnpm\s+(?:run|start|test|init|ci|update|audit|error|err)\b", RegexOptions.IgnoreCase) && Package(question) is not null ? 0.92 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Package(question) is not { } p) return null;
        var enc = p.Replace("/", "%2F");
        var json = await ToolHttp.GetStringAsync(ctx, $"https://registry.npmjs.org/{enc}/latest", ct).ConfigureAwait(false);
        if (json is null) return Source("npm: " + p, $"There is no package called \"{p}\" on npm.", $"No package called **{p}** on npm.", "https://www.npmjs.com/search?q=" + ToolHttp.Q(p));
        string? downloads = null;
        try { downloads = await ToolHttp.GetStringAsync(ctx, $"https://api.npmjs.org/downloads/point/last-week/{p}", ct).ConfigureAwait(false); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        return Build(json, downloads);
    }

    public ToolOutput? Build(string json, string? downloadsJson)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var name = r.Str("name");
        if (name is null) return null;
        double dl = double.NaN;
        if (downloadsJson is not null) { using var dd = JsonDocument.Parse(downloadsJson); dl = dd.RootElement.Dbl("downloads"); }
        var repo = r.Prop("repository").ValueKind == JsonValueKind.Object ? r.Prop("repository").Str("url") : r.Str("repository");
        repo = repo?.Replace("git+", "").Replace("git://", "https://").Replace(".git", "");
        var deps = r.Prop("dependencies").ValueKind == JsonValueKind.Object ? r.Prop("dependencies").EnumerateObject().Count() : 0;
        var rows = new List<(string, string)>
        {
            ("Description", r.Str("description") ?? ""), ("Latest version", r.Str("version") ?? ""), ("Licence", r.Str("license") ?? r.Prop("license").Str("type") ?? ""),
            ("Weekly downloads", double.IsFinite(dl) ? dl.ToString("#,0", CultureInfo.InvariantCulture) : ""), ("Dependencies", deps.ToString(CultureInfo.InvariantCulture)),
            ("Homepage", r.Str("homepage") ?? ""), ("Repository", repo ?? ""), ("Node", r.Prop("engines").Str("node") ?? ""), ("Install", $"npm install {name}"),
        };
        rows.RemoveAll(x => string.IsNullOrWhiteSpace(x.Item2));
        var url = $"https://www.npmjs.com/package/{name}";
        return Source(name + " — npm", $"npm package {name}:\n" + ToolText.Lines(rows), $"**[{name}]({url})** {r.Str("version")}\n\n" + ToolText.Table(rows, "", ""), url);
    }
}

// ==================================================================================================== earthquakes

public sealed partial class EarthquakeTool : WebTool
{
    public override string Key => "quake";
    public override string Name => "Earthquakes";
    public override string Category => "Science";
    public override string Description => "Recent earthquakes worldwide or near a place, from the US Geological Survey's live feeds.";
    public override string Example => "earthquakes near Japan this week";
    public override string? AsQuestion(string input) => input.Length == 0 ? "recent earthquakes" : "recent earthquakes near " + input;
    public override string Busy => "Checking recent earthquakes…";

    [GeneratedRegex(@"\b(?:earthquakes?|quakes?|tremors?|seismic\s+activity)\b", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\b(?:prepare|preparedness|kit|insurance|proof|safe\s+during|what\s+to\s+do|scale|measured|predict|fault\s+lines?\s+(?:are|is)|biggest\s+ever|largest\s+ever|history|movie|film|game|song)\b", RegexOptions.IgnoreCase)] private static partial Regex NotNow();

    public override double Match(string question) =>
        question.Length < 160 && Words().IsMatch(question) && !Explaining.IsMatch(question) && !NotNow().IsMatch(question) ? 0.9 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var placeName = Places.PlaceIn(question);
        if (placeName is not null && Regex.IsMatch(placeName, @"^(?:the\s+)?(?:last|past|this|recent)\b", RegexOptions.IgnoreCase)) placeName = null;
        bool today = Regex.IsMatch(question, @"\b(?:today|now|right\s+now|just\s+now|last\s+(?:hour|24\s+hours))\b", RegexOptions.IgnoreCase);
        bool month = Regex.IsMatch(question, @"\b(?:month|30\s+days)\b", RegexOptions.IgnoreCase);
        string feed = placeName is not null ? (month ? "2.5_month" : "2.5_week") : today ? "2.5_day" : month ? "significant_month" : "4.5_week";
        GeoPlace? place = null;
        if (placeName is not null)
        {
            try { place = await Places.GeocodeAsync(placeName, ctx, ct).ConfigureAwait(false); }
            catch (Exception) when (!ct.IsCancellationRequested) { }
        }
        var json = await ToolCache.GetAsync("usgs:" + feed, TimeSpan.FromMinutes(5), () => ToolHttp.GetStringAsync(ctx, $"https://earthquake.usgs.gov/earthquakes/feed/v1.0/summary/{feed}.geojson", ct)).ConfigureAwait(false);
        return json is null ? null : Build(json, placeName, place, ctx.Now);
    }

    public sealed record Quake(double Magnitude, string Place, DateTimeOffset Time, double Lat, double Lon, double DepthKm, string Url, bool Tsunami, string? Alert);

    public static List<Quake> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Quake>();
        foreach (var f in doc.RootElement.Items("features"))
        {
            var p = f.Prop("properties");
            var c = f.Prop("geometry").Items("coordinates").Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : double.NaN).ToList();
            double mag = p.Dbl("mag"), t = p.Dbl("time");
            if (!double.IsFinite(mag) || !double.IsFinite(t) || c.Count < 3) continue;
            list.Add(new Quake(mag, p.Str("place") ?? p.Str("title") ?? "", DateTimeOffset.FromUnixTimeMilliseconds((long)t), c[1], c[0], c[2], p.Str("url") ?? "", p.Dbl("tsunami") == 1, p.Str("alert")));
        }
        return list;
    }

    public ToolOutput? Build(string json, string? placeName, GeoPlace? place, DateTimeOffset now)
    {
        var all = Parse(json);
        string heading;
        IEnumerable<Quake> pick;
        if (placeName is not null)
        {
            var word = placeName.Split(',')[0].Trim();
            pick = all.Where(q => q.Place.Contains(word, StringComparison.OrdinalIgnoreCase) || place is not null && PlaceTool.Km(place.Latitude, place.Longitude, q.Lat, q.Lon) <= 500);
            heading = $"Recent earthquakes (M2.5+) near {place?.Label ?? placeName}";
        }
        else { pick = all; heading = "Recent earthquakes worldwide"; }
        var list = pick.OrderByDescending(q => q.Time).Take(8).ToList();
        var biggest = pick.OrderByDescending(q => q.Magnitude).FirstOrDefault();
        if (list.Count == 0)
            return Source(heading, $"{heading}: none recorded in this USGS feed.", $"**{heading}**\n\nNone recorded in the period.\n\nSource: USGS", "https://earthquake.usgs.gov/earthquakes/map/");
        string Ago(DateTimeOffset t) { var d = now - t; return d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h ago" : $"{(int)d.TotalDays} d ago"; }
        var text = new StringBuilder(heading + $" ({pick.Count()} in the feed):\n");
        var md = new StringBuilder($"**{heading}**\n\n| Mag | Where | When (UTC) | Depth |\n|---|---|---|---|\n");
        foreach (var q in list)
        {
            var flags = (q.Tsunami ? " · tsunami flag" : "") + (q.Alert is { Length: > 0 } a ? $" · {a} alert" : "");
            text.Append($"M{q.Magnitude:0.0} {q.Place}, {q.Time.UtcDateTime:d MMM HH:mm} UTC ({Ago(q.Time)}), depth {q.DepthKm:0} km{flags}\n");
            md.Append($"| **{q.Magnitude:0.0}** | [{ToolText.Cell(q.Place)}]({q.Url}) | {q.Time.UtcDateTime:d MMM HH:mm} ({Ago(q.Time)}) | {q.DepthKm:0} km{flags} |\n");
        }
        if (biggest is not null) text.Append($"Largest: M{biggest.Magnitude:0.0} {biggest.Place} on {biggest.Time.UtcDateTime:d MMM}.");
        md.Append("\nSource: U.S. Geological Survey");
        return Source(heading, text.ToString(), md.ToString(), "https://earthquake.usgs.gov/earthquakes/map/");
    }
}

// ==================================================================================================== NASA images

public sealed partial class NasaTool : WebTool
{
    public override string Key => "nasa";
    public override string Name => "NASA images";
    public override string Category => "Science";
    public override string Description => "Pictures from NASA's Image and Video Library (galaxies, planets, missions…), with their descriptions.";
    public override string Example => "nasa images of the crab nebula";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "nasa images of " + input;
    public override string Busy => "Searching NASA's image library…";

    [GeneratedRegex(@"\b(?:nasa|hubble|webb|jwst)\s+(?:images?|photos?|pictures?|pics?)\s+(?:of|from|showing)?\s*(?<q>.+)$|\b(?:images?|photos?|pictures?|pics?)\s+(?:of|from)\s+(?<q>.+?)\s+(?:from|by)\s+(?:nasa|hubble|webb|jwst)\b|\b(?:space|telescope)\s+(?:images?|photos?|pictures?)\s+of\s+(?<q>.+)$|^nasa\s+(?<q>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public static string? Query(string q)
    {
        var m = Words().Match(Regex.Replace(q.Trim().TrimEnd('?', '.'), @"\s+", " "));
        if (!m.Success) return null;
        var s = m.Groups["q"].Value.Trim();
        s = Regex.Replace(s, @"^(?:the\s+)", "", RegexOptions.IgnoreCase);
        return s.Length >= 2 ? s : null;
    }

    public override double Match(string question) => question.Length < 160 && Query(question) is not null ? 0.9 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Query(question) is not { } q) return null;
        var json = await ToolHttp.GetStringAsync(ctx, "https://images-api.nasa.gov/search?media_type=image&page_size=6&q=" + ToolHttp.Q(q), ct).ConfigureAwait(false);
        return json is null ? null : Build(json, q);
    }

    public ToolOutput? Build(string json, string q)
    {
        using var doc = JsonDocument.Parse(json);
        var text = new StringBuilder($"NASA Image and Video Library results for \"{q}\":\n");
        var md = new StringBuilder($"**NASA images: {q}**\n\n");
        int n = 0;
        string? first = null;
        foreach (var item in doc.RootElement.Prop("collection").Items("items").Take(6))
        {
            var data = item.Items("data").FirstOrDefault();
            var id = data.Str("nasa_id");
            var title = data.Str("title");
            if (id is null || title is null) continue;
            var thumb = item.Items("links").FirstOrDefault(l => l.Str("rel") == "preview").Str("href") ?? item.Items("links").FirstOrDefault().Str("href");
            var page = "https://images.nasa.gov/details/" + Uri.EscapeDataString(id);
            first ??= page;
            var date = DateTime.TryParse(data.Str("date_created"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) ? d.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
            var desc = ToolText.StripTags(data.Str("description"));
            n++;
            text.Append($"{n}. {title} ({date}{(data.Str("center") is { } c ? ", " + c : "")}): {ToolText.Clip(desc, 200)} <{page}>\n");
            md.Append(thumb is not null ? $"[![{Listing.Escape(title)}]({thumb})]({page})\n" : "").Append($"[{Listing.Escape(title)}]({page}) · {date}\n\n");
        }
        if (n == 0) return null;
        md.Append("Images: NASA (generally free to use; see each image's credit)");
        return Source("NASA images: " + q, ToolText.Clip(text.ToString()), md.ToString(), "https://images.nasa.gov/search?q=" + ToolHttp.Q(q) + "&media=image");
    }
}

// ==================================================================================================== news feeds

public sealed partial class NewsTool : WebTool
{
    public override string Key => "news";
    public override string Name => "News headlines";
    public override string Category => "Reference";
    public override string Description => "The latest headlines from well-known RSS feeds by topic (world, tech, science, business, sport, gaming), or from a feed address you give.";
    public override string Example => "latest tech news";
    public override string? AsQuestion(string input) => input.Length == 0 ? "latest news" : input.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "read this feed " + input : input + " news";
    public override string Busy => "Reading the news feeds…";

    readonly HttpClient? _pages;
    /// <summary><paramref name="pageClient"/>: the client for feed addresses the user typed (default: public addresses only, through NetGuard).</summary>
    public NewsTool(HttpClient? pageClient = null) => _pages = pageClient;

    static readonly Dictionary<string, (string Title, string Url)[]> Topics = new()
    {
        ["world"] = new[] { ("BBC News – World", "https://feeds.bbci.co.uk/news/world/rss.xml"), ("NPR News", "https://feeds.npr.org/1001/rss.xml") },
        ["top"] = new[] { ("BBC News", "https://feeds.bbci.co.uk/news/rss.xml"), ("NPR News", "https://feeds.npr.org/1001/rss.xml") },
        ["tech"] = new[] { ("Ars Technica", "https://feeds.arstechnica.com/arstechnica/index"), ("The Verge", "https://www.theverge.com/rss/index.xml") },
        ["science"] = new[] { ("ScienceDaily", "https://www.sciencedaily.com/rss/all.xml"), ("Phys.org", "https://phys.org/rss-feed/") },
        ["business"] = new[] { ("BBC News – Business", "https://feeds.bbci.co.uk/news/business/rss.xml"), ("NPR Business", "https://feeds.npr.org/1006/rss.xml") },
        ["sport"] = new[] { ("BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml") },
        ["gaming"] = new[] { ("Polygon", "https://www.polygon.com/rss/index.xml"), ("Eurogamer", "https://www.eurogamer.net/feed") },
        ["health"] = new[] { ("BBC News – Health", "https://feeds.bbci.co.uk/news/health/rss.xml"), ("NPR Health", "https://feeds.npr.org/1128/rss.xml") },
        ["hacker news"] = new[] { ("Hacker News", "https://hnrss.org/frontpage") },
    };

    [GeneratedRegex(@"^(?:what(?:'s|\s+is|\s+are)\s+(?:the\s+)?|show\s+me\s+(?:the\s+)?|give\s+me\s+(?:the\s+)?|get\s+(?:the\s+)?|any\s+)?(?:latest\s+|today'?s\s+|top\s+|recent\s+|breaking\s+|current\s+)?(?<t>world|international|global|tech|technology|science|business|financial|sports?|gaming|video\s+game|health|hacker\s+news)?\s*(?:news|headlines|stories)(?:\s+(?:headlines|today|right\s+now|this\s+morning))?(?:\s+(?:in|on|about|from)\s+(?<t2>world|tech|technology|science|business|sports?|gaming|health|hacker\s+news))?$", RegexOptions.IgnoreCase)] private static partial Regex Headlines();
    [GeneratedRegex(@"\b(?:read|show|open|check|parse|latest\s+(?:from|items|posts\s+from)|what's\s+new\s+(?:in|on))\b.*?(?<u>https?://\S+)|(?<u>https?://\S+(?:rss|feed|atom|\.xml)\S*)", RegexOptions.IgnoreCase)] private static partial Regex FeedUrl();

    public override double Match(string question)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.', '!'), @"\s+", " ");
        if (q.Length > 300) return 0;
        if (FeedUrl().Match(q) is { Success: true } f && Regex.IsMatch(q, @"\b(?:feed|rss|atom|news|headlines|posts|items)\b", RegexOptions.IgnoreCase)) return 0.92;
        return Headlines().IsMatch(q) ? 0.88 : 0;
    }

    static string TopicKey(string t) => t.ToLowerInvariant() switch
    {
        "" => "top", "international" or "global" => "world", "technology" => "tech", "financial" => "business", "sports" => "sport", "video game" => "gaming", var x => x,
    };

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var q = Regex.Replace(question.Trim().TrimEnd('?', '.', '!'), @"\s+", " ");
        var f = FeedUrl().Match(q);
        if (f.Success)
        {
            var url = f.Groups["u"].Value.TrimEnd(')', ',', '.');
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
            var http = _pages ?? ctx.Pages ?? SiteMetadataTool.Guarded;
            var body = await ToolHttp.GetStringAsync(ctx with { Http = http }, uri.ToString(), ct, "application/rss+xml, application/atom+xml, application/xml;q=0.9, */*;q=0.5").ConfigureAwait(false);
            if (body is null) return null;
            var feed = News.FeedParser.Parse(body, uri);
            return Build(new[] { (feed.Title.Length > 0 ? feed.Title : uri.Host, feed, uri.ToString()) }, feed.Title.Length > 0 ? feed.Title : uri.Host, feed.SiteUrl ?? uri.ToString());
        }
        var m = Headlines().Match(q);
        if (!m.Success) return null;
        var topic = TopicKey(m.Groups["t"].Success && m.Groups["t"].Value.Length > 0 ? m.Groups["t"].Value : m.Groups["t2"].Value);
        if (!Topics.TryGetValue(topic, out var feeds)) return null;
        var tasks = feeds.Select(async x =>
        {
            try
            {
                var body = await ToolCache.GetAsync("feed:" + x.Url, TimeSpan.FromMinutes(10), () => ToolHttp.GetStringAsync(ctx, x.Url, ct, "application/rss+xml, application/atom+xml, application/xml;q=0.9, */*;q=0.5")).ConfigureAwait(false);
                return body is null ? null : ((string Title, News.ParsedFeed Feed, string Url)?)(x.Title, News.FeedParser.Parse(body, new Uri(x.Url)), x.Url);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { return ((string Title, News.ParsedFeed Feed, string Url)?)null; }
        }).ToList();
        var parsed = (await Task.WhenAll(tasks).ConfigureAwait(false)).Where(x => x is not null).Select(x => x!.Value).ToList();
        if (parsed.Count == 0) return null;
        var label = topic switch { "top" => "Top news", "tech" => "Tech news", "world" => "World news", "sport" => "Sport", "hacker news" => "Hacker News", _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(topic) + " news" };
        return Build(parsed, label, parsed[0].Url);
    }

    public ToolOutput? Build(IReadOnlyList<(string Title, News.ParsedFeed Feed, string Url)> feeds, string label, string url)
    {
        var items = feeds.SelectMany(f => f.Feed.Items.Take(10).Select(i => (Source: f.Title, Item: i)))
            .Where(x => x.Item.Title.Length > 0 && x.Item.Link is not null)
            .OrderByDescending(x => x.Item.Published ?? DateTimeOffset.MinValue).Take(8).ToList();
        if (items.Count == 0) return null;
        var text = new StringBuilder($"{label} — latest headlines:\n");
        var md = new StringBuilder($"**{label}**\n\n");
        int n = 0;
        foreach (var (src, it) in items)
        {
            n++;
            var when = it.Published is { } p ? p.ToUniversalTime().ToString("d MMM HH:mm 'UTC'", CultureInfo.InvariantCulture) : "";
            var summary = ToolText.Clip(ToolText.StripTags(it.Summary), 160);
            text.Append($"{n}. {it.Title} ({src}{(when.Length > 0 ? ", " + when : "")}){(summary.Length > 0 ? ": " + summary : "")} <{it.Link}>\n");
            md.Append($"{n}. [{Listing.Escape(it.Title)}]({it.Link}) — {src}{(when.Length > 0 ? " · " + when : "")}\n");
        }
        md.Append("\nFrom the publishers' RSS feeds");
        return Source(label, ToolText.Clip(text.ToString()), md.ToString(), url);
    }
}

// ==================================================================================================== website metadata

public sealed partial class SiteMetadataTool : WebTool
{
    public override string Key => "site";
    public override string Name => "Website info";
    public override string Category => "Developer";
    public override string Description => "A web page's title, description, Open Graph / Twitter tags, canonical address, language and icon.";
    public override string Example => "metadata for https://www.wikipedia.org";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "metadata for " + input;
    public override string Busy => "Reading the page's details…";

    readonly HttpClient? _pages;
    /// <summary><paramref name="pageClient"/>: the client to read pages with (default: public addresses only, through NetGuard).</summary>
    public SiteMetadataTool(HttpClient? pageClient = null) => _pages = pageClient;

    static readonly Lazy<HttpClient> GuardedClient = new(NetGuard.CreatePageClient);
    /// <summary>The shared client that only connects to public addresses.</summary>
    public static HttpClient Guarded => GuardedClient.Value;

    [GeneratedRegex(@"(?<u>https?://[^\s<>""]+|\b(?:www\.)?[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:com|org|net|io|dev|app|co|ai|edu|gov|uk|de|fr|info|me|tv)(?:/[^\s<>""]*)?)", RegexOptions.IgnoreCase)] private static partial Regex Url();
    [GeneratedRegex(@"\b(?:meta(?:data|\s+tags?|\s+description)?|og(?::\w+)?|open\s+graph|twitter\s+card|title\s+(?:of|for)|page\s+title|link\s+preview|preview\s+(?:of|for|this)|favicon|canonical|what\s+is\s+(?:this|the)\s+(?:site|website|link|page)|what\s+(?:site|website)\s+is|seo\s+tags|description\s+of)\b", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public override double Match(string question) => question.Length < 500 && Url().IsMatch(question) && Words().IsMatch(question) ? 0.92 : 0;

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (question.Length > 2000) return null; // forced ("/site …") with long text: the address pattern backtracks badly
        var m = Url().Match(question);
        if (!m.Success) return null;
        var raw = m.Groups["u"].Value.TrimEnd('.', ',', ')', '?');
        if (!raw.StartsWith("http", StringComparison.OrdinalIgnoreCase)) raw = "https://" + raw;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var html = await ToolHttp.GetStringAsync(ctx with { Http = _pages ?? ctx.Pages ?? Guarded }, uri.ToString(), ct, "text/html,application/xhtml+xml;q=0.9,*/*;q=0.5").ConfigureAwait(false);
        return html is null ? null : Build(html, uri);
    }

    static readonly AngleSharp.Html.Parser.HtmlParser Parser = new(new AngleSharp.Html.Parser.HtmlParserOptions { IsScripting = false });

    public ToolOutput Build(string html, Uri uri)
    {
        var doc = Parser.ParseDocument(html);
        string? Meta(string key) => doc.QuerySelectorAll("meta").FirstOrDefault(e =>
            string.Equals(e.GetAttribute("property"), key, StringComparison.OrdinalIgnoreCase) || string.Equals(e.GetAttribute("name"), key, StringComparison.OrdinalIgnoreCase))?.GetAttribute("content")?.Trim();
        string? Link(string rel) => doc.QuerySelectorAll("link").FirstOrDefault(e => (e.GetAttribute("rel") ?? "").Split(' ').Contains(rel, StringComparer.OrdinalIgnoreCase))?.GetAttribute("href");
        string? Abs(string? href) => href is null ? null : Uri.TryCreate(uri, href, out var a) ? a.ToString() : href;
        var rows = new List<(string, string)>
        {
            ("Title", Regex.Replace(doc.Title ?? "", @"\s+", " ").Trim()), ("Description", Meta("description") ?? ""), ("og:title", Meta("og:title") ?? ""), ("og:description", Meta("og:description") ?? ""),
            ("og:type", Meta("og:type") ?? ""), ("og:site_name", Meta("og:site_name") ?? ""), ("og:image", Abs(Meta("og:image")) ?? ""), ("twitter:card", Meta("twitter:card") ?? ""),
            ("Canonical", Abs(Link("canonical")) ?? ""), ("Language", doc.DocumentElement?.GetAttribute("lang") ?? ""), ("Icon", Abs(Link("icon") ?? Link("shortcut") ?? Link("apple-touch-icon")) ?? Abs("/favicon.ico") ?? ""),
            ("Author", Meta("author") ?? ""), ("Generator", Meta("generator") ?? ""), ("Robots", Meta("robots") ?? ""), ("Theme colour", Meta("theme-color") ?? ""),
            ("First heading", Regex.Replace(doc.QuerySelector("h1")?.TextContent ?? "", @"\s+", " ").Trim()),
        };
        rows.RemoveAll(r => string.IsNullOrWhiteSpace(r.Item2));
        rows = rows.Select(r => (r.Item1, r.Item2.Length > 300 ? r.Item2[..300] + "…" : r.Item2)).ToList();
        return Source((rows.FirstOrDefault(r => r.Item1 == "Title").Item2 is { Length: > 0 } t ? t : uri.Host) + " — page info", $"Page {uri}:\n" + ToolText.Lines(rows), $"**{uri.Host}**\n\n" + ToolText.Table(rows, "Tag", "Value"), uri.ToString());
    }
}
