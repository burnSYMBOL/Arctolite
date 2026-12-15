using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>A table read from a CSV file or a worksheet: a header row and string cells.</summary>
public sealed class DataTable
{
    public string Name { get; init; } = "";
    public List<string> Columns { get; } = new();
    public List<string[]> Rows { get; } = new();

    public string Cell(int row, int col) => col < Rows[row].Length ? Rows[row][col] : "";

    /// <summary>Numbers in a column ("1,234.5", "$12", "45%" count), skipping blanks and text.</summary>
    public List<double> Numbers(int col)
    {
        var list = new List<double>();
        for (int r = 0; r < Rows.Count; r++)
            if (TryNumber(Cell(r, col), out var v)) list.Add(v);
        return list;
    }

    public static bool TryNumber(string s, out double v)
    {
        // "1,234.5", "1.234,5" and "12,5" (decimal-comma exports: de-DE; fr-FR groups with (narrow) no-break spaces).
        s = Amounts.Invariant(s.Trim().Trim('$', '€', '£', '¥', '%', ' ', '\u00A0', '\u202F').Replace(" ", "").Replace("\u00A0", "").Replace("\u202F", ""));
        if (s.StartsWith('(') && s.EndsWith(')')) s = "-" + s[1..^1];
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
    }

    /// <summary>True when most non-blank cells are numbers.</summary>
    public bool IsNumeric(int col)
    {
        int nums = 0, filled = 0;
        for (int r = 0; r < Rows.Count; r++)
        {
            var c = Cell(r, col).Trim();
            if (c.Length == 0) continue;
            filled++;
            if (TryNumber(c, out _)) nums++;
        }
        return filled > 0 && nums >= filled * 0.8;
    }

    /// <summary>Reads CSV / TSV (quotes, doubled quotes, line breaks in quotes; the delimiter is guessed).</summary>
    public static DataTable ParseCsv(string text, string name = "", int maxRows = 200_000)
    {
        var t = new DataTable { Name = name };
        text = text.TrimStart('﻿');
        var firstLine = text.Split('\n', 2)[0];
        char delim = new[] { ',', ';', '\t', '|' }.OrderByDescending(d => firstLine.Count(c => c == d)).First();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false, header = true;
        void EndRow()
        {
            row.Add(cell.ToString()); cell.Clear();
            if (row.Count == 1 && row[0].Length == 0) { row.Clear(); return; }
            if (header) { t.Columns.AddRange(row.Select((c, i) => c.Trim().Length > 0 ? c.Trim() : $"Column {i + 1}")); header = false; }
            else if (t.Rows.Count < maxRows) t.Rows.Add(row.Select(c => c.Trim()).ToArray());
            row = new List<string>();
        }
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == delim) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return t;
    }

    /// <summary>Reads the text <see cref="DocumentReader.ReadXlsx"/> makes ("## Sheet" then "a | b | c" lines): the first sheet, or the one named.</summary>
    public static DataTable? ParseSheetText(string text, string? sheet = null)
    {
        DataTable? t = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (t is not null && t.Columns.Count > 0 && (sheet is null || t.Name.Equals(sheet, StringComparison.OrdinalIgnoreCase))) return t;
                t = new DataTable { Name = line[3..].Trim() };
                continue;
            }
            if (t is null || line.Trim().Length == 0) continue;
            var cells = line.Split(" | ");
            if (t.Columns.Count == 0) t.Columns.AddRange(cells.Select((c, i) => c.Trim().Length > 0 ? c.Trim() : $"Column {i + 1}"));
            else t.Rows.Add(cells);
        }
        return t is { Columns.Count: > 0 } ? t : null;
    }

    /// <summary>Reads a worksheet of an .xlsx by cell reference (so empty cells keep columns aligned): the first sheet, or the one named.</summary>
    public static DataTable? ReadXlsx(Stream stream, string? sheetName = null, int maxRows = 200_000)
    {
        const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = false };
        var shared = new List<string>();
        if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
        {
            using var r = XmlReader.Create(ss.Open(), settings);
            StringBuilder? cur = null; int rph = 0;
            r.Read();
            while (!r.EOF)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == S)
                {
                    if (r.LocalName == "si") { if (r.IsEmptyElement) shared.Add(""); else cur = new StringBuilder(); }
                    else if (r.LocalName == "rPh" && !r.IsEmptyElement) rph++;
                    else if (r.LocalName == "t")
                    {
                        // ReadElementContentAsString moves past the element: don't Read() again.
                        var text = r.ReadElementContentAsString();
                        if (cur is not null && rph == 0) cur.Append(text);
                        continue;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.NamespaceURI == S)
                {
                    if (r.LocalName == "rPh") rph--;
                    else if (r.LocalName == "si" && cur is not null) { shared.Add(cur.ToString()); cur = null; }
                }
                r.Read();
            }
        }
        var rels = new Dictionary<string, string>();
        if (zip.GetEntry("xl/_rels/workbook.xml.rels") is { } re)
        {
            using var r = XmlReader.Create(re.Open(), settings);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "Relationship" && r.GetAttribute("Id") is { } id && r.GetAttribute("Target") is { } target)
                    rels[id] = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
        }
        var sheets = new List<(string Name, string Part)>();
        if (zip.GetEntry("xl/workbook.xml") is { } wb)
        {
            using var r = XmlReader.Create(wb.Open(), settings);
            while (r.Read())
                if (r.NodeType == XmlNodeType.Element && r.LocalName == "sheet" && r.GetAttribute("id", R) is { } rid && rels.TryGetValue(rid, out var part))
                    sheets.Add((r.GetAttribute("name") ?? "Sheet", part));
        }
        if (sheets.Count == 0) sheets = zip.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)).OrderBy(e => e.FullName.Length).ThenBy(e => e.FullName).Select((e, i) => ($"Sheet{i + 1}", e.FullName)).ToList();
        var chosen = sheets.FirstOrDefault(s => sheetName is not null && s.Name.Equals(sheetName, StringComparison.OrdinalIgnoreCase));
        if (chosen.Part is null) chosen = sheets.FirstOrDefault();
        if (chosen.Part is null || zip.GetEntry(chosen.Part) is not { } entry) return null;

        var grid = new SortedDictionary<int, Dictionary<int, string>>();
        using (var r = XmlReader.Create(entry.Open(), settings))
        {
            int rowIndex = 0, colIndex = 0; string? type = null; StringBuilder? value = null;
            r.Read();
            while (!r.EOF)
            {
                if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == S)
                {
                    switch (r.LocalName)
                    {
                        case "row":
                            rowIndex = int.TryParse(r.GetAttribute("r"), out var ri) ? ri : rowIndex + 1;
                            colIndex = 0;
                            if (grid.Count >= maxRows + 1) goto done;
                            break;
                        case "c":
                            var reference = r.GetAttribute("r");
                            colIndex = reference is not null ? ColumnIndex(reference) : colIndex + 1;
                            type = r.GetAttribute("t");
                            value = new StringBuilder();
                            if (r.IsEmptyElement) value = null;
                            break;
                        case "v":
                        case "t" when type == "inlineStr":
                            var content = r.ReadElementContentAsString(); // already moved on: no Read() below
                            value?.Append(content);
                            continue;
                    }
                }
                else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "c" && r.NamespaceURI == S && value is not null)
                {
                    var v = value.ToString();
                    if (type == "s" && int.TryParse(v, out var idx) && idx >= 0 && idx < shared.Count) v = shared[idx];
                    else if (type == "b") v = v == "1" ? "TRUE" : "FALSE";
                    if (v.Length > 0)
                    {
                        if (!grid.TryGetValue(rowIndex, out var cols)) grid[rowIndex] = cols = new();
                        cols[colIndex] = v.Trim();
                    }
                    value = null;
                }
                r.Read();
            }
        }
        done:
        if (grid.Count == 0) return null;
        int minCol = grid.Values.SelectMany(c => c.Keys).Min(), maxCol = grid.Values.SelectMany(c => c.Keys).Max();
        var t = new DataTable { Name = chosen.Name };
        bool first = true;
        foreach (var (_, cols) in grid)
        {
            var cells = Enumerable.Range(minCol, maxCol - minCol + 1).Select(c => cols.TryGetValue(c, out var v) ? v : "").ToArray();
            if (first) { t.Columns.AddRange(cells.Select((c, i) => c.Length > 0 ? c : $"Column {i + 1}")); first = false; }
            else t.Rows.Add(cells);
        }
        return t;
    }

    /// <summary>"B12" → 2.</summary>
    public static int ColumnIndex(string reference)
    {
        int n = 0;
        foreach (var ch in reference)
        {
            if (ch is >= 'A' and <= 'Z') n = n * 26 + (ch - 'A' + 1);
            else if (ch is >= 'a' and <= 'z') n = n * 26 + (ch - 'a' + 1);
            else break;
        }
        return n;
    }
}

/// <summary>Answers questions about a table: stats of a column, top values, group-by totals, a summary of every column.</summary>
public abstract partial class TableTool : AITool, IContextMatch
{
    public override string Category => "Data";

    [GeneratedRegex(@"\b(?:sum|total|totals|average|avg|mean|median|min|minimum|max|maximum|lowest|highest|smallest|largest|biggest|count|how\s+many|number\s+of\s+rows|rows|columns|group(?:ed)?\s+by|per|by\s+each|top\s+\d+|most\s+common|frequent|distinct|unique|summary|summari[sz]e|describe|overview|statistics|stats|breakdown|range|standard\s+deviation)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DataWords();

    protected abstract bool Accepts(AIDocument d);
    protected abstract DataTable? Load(AIDocument d, string question);

    public override double Match(string question) => 0; // needs an attached file: see Match(question, documents)

    public double Match(string question, AISettings settings, IReadOnlyList<AIDocument>? documents) =>
        question.Length < 500 && documents is { Count: > 0 } && documents.Any(Accepts) && DataWords().IsMatch(question) ? 0.9 : 0;

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var doc = ctx.Documents?.FirstOrDefault(Accepts);
        if (doc is null) return Task.FromResult<ToolOutput?>(null);
        var t = Load(doc, question);
        if (t is null || t.Columns.Count == 0) return Task.FromResult<ToolOutput?>(null);
        return Task.FromResult<ToolOutput?>(Analyze(t, question, doc));
    }

    /// <summary>The columns named in the question (longest names first, so "unit price" beats "price").</summary>
    static List<int> Mentioned(DataTable t, string q)
    {
        var found = new List<int>();
        var low = q.ToLowerInvariant();
        foreach (var (name, i) in t.Columns.Select((c, i) => (c, i)).OrderByDescending(x => x.c.Length))
        {
            var n = name.ToLowerInvariant();
            if (n.Length < 2) continue;
            int at = low.IndexOf(n, StringComparison.Ordinal);
            if (at < 0 && n.EndsWith('s')) at = low.IndexOf(n[..^1], StringComparison.Ordinal);
            if (at < 0 && !n.EndsWith('s')) at = low.IndexOf(n + "s", StringComparison.Ordinal);
            if (at < 0) continue;
            bool boundaryL = at == 0 || !char.IsLetterOrDigit(low[at - 1]);
            if (!boundaryL || found.Any(f => t.Columns[f].Contains(name, StringComparison.OrdinalIgnoreCase))) continue;
            found.Add(i);
            low = low[..at] + new string(' ', Math.Min(n.Length, low.Length - at)) + low[Math.Min(low.Length, at + n.Length)..];
        }
        return found.OrderBy(i => q.IndexOf(t.Columns[i], StringComparison.OrdinalIgnoreCase) is var p && p < 0 ? int.MaxValue : p).ToList();
    }

    static string N(double v) => Math.Abs(v) >= 1e15 ? v.ToString("0.###e0", CultureInfo.InvariantCulture) : v.ToString("#,0.####", CultureInfo.InvariantCulture);

    ToolOutput Analyze(DataTable t, string question, AIDocument doc)
    {
        var q = question.ToLowerInvariant();
        var cols = Mentioned(t, question);
        var numeric = cols.Where(t.IsNumeric).ToList();
        var text = new StringBuilder($"{Path.GetFileName(doc.Path)}{(t.Name.Length > 0 && Accepts(doc) && doc.Path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? " (sheet " + t.Name + ")" : "")}: {t.Rows.Count:#,0} rows × {t.Columns.Count} columns.\n");
        var md = new StringBuilder($"**{Path.GetFileName(doc.Path)}** · {t.Rows.Count:#,0} rows × {t.Columns.Count} columns\n\n");

        // Group by: "total sales by region", "average price per category".
        var gb = Regex.Match(q, @"\b(?:by|per|for\s+each|grouped\s+by|group\s+by)\s+(?:each\s+)?(.+?)(?:\s+(?:and|with|in|from|where)\b|[?.!]|$)");
        int groupCol = gb.Success ? Mentioned(t, gb.Groups[1].Value).FirstOrDefault(-1) : -1;
        if (groupCol >= 0)
        {
            var valueCol = numeric.FirstOrDefault(c => c != groupCol, -1);
            string agg = Agg(q);
            var groups = Enumerable.Range(0, t.Rows.Count).GroupBy(r => t.Cell(r, groupCol)).Select(g =>
            {
                var xs = valueCol >= 0 ? g.Select(r => DataTable.TryNumber(t.Cell(r, valueCol), out var v) ? v : double.NaN).Where(double.IsFinite).ToList() : new List<double>();
                double v2 = valueCol < 0 ? g.Count() : agg switch { "average" => xs.Count > 0 ? xs.Average() : double.NaN, "min" => xs.Count > 0 ? xs.Min() : double.NaN, "max" => xs.Count > 0 ? xs.Max() : double.NaN, "count" => g.Count(), _ => xs.Sum() };
                return (Key: g.Key.Length > 0 ? g.Key : "(blank)", Value: v2, Count: g.Count());
            }).OrderByDescending(g => g.Value).Take(25).ToList();
            var label = valueCol < 0 ? "Rows" : $"{(agg == "sum" ? "Total" : char.ToUpperInvariant(agg[0]) + agg[1..])} {t.Columns[valueCol]}";
            text.Append($"{label} by {t.Columns[groupCol]}:\n" + string.Join("\n", groups.Select(g => $"{g.Key}: {N(g.Value)} ({g.Count} rows)")));
            md.Append($"| {ToolText.Cell(t.Columns[groupCol])} | {ToolText.Cell(label)} | Rows |\n|---|---|---|\n" + string.Join("\n", groups.Select(g => $"| {ToolText.Cell(g.Key)} | {N(g.Value)} | {g.Count} |")));
            return Source($"{label} by {t.Columns[groupCol]}", text.ToString(), md.ToString(), doc.Path);
        }

        // Top values of a column.
        var top = Regex.Match(q, @"\btop\s+(\d+)|most\s+(?:common|frequent)|distinct|unique");
        if (top.Success && cols.Count > 0 && (!t.IsNumeric(cols[0]) || !Regex.IsMatch(q, @"\btop\s+\d+\s+(?:highest|largest)")))
        {
            int c = cols[0], n = top.Groups[1].Success ? Math.Clamp(int.Parse(top.Groups[1].Value, CultureInfo.InvariantCulture), 1, 50) : 10;
            var freq = Enumerable.Range(0, t.Rows.Count).Select(r => t.Cell(r, c)).Where(v => v.Length > 0).GroupBy(v => v).OrderByDescending(g => g.Count()).ToList();
            text.Append($"{t.Columns[c]}: {freq.Count:#,0} distinct values. Most common: " + string.Join("; ", freq.Take(n).Select(g => $"{g.Key} ({g.Count()})")));
            md.Append($"**{ToolText.Cell(t.Columns[c])}** — {freq.Count:#,0} distinct values\n\n| Value | Count |\n|---|---|\n" + string.Join("\n", freq.Take(n).Select(g => $"| {ToolText.Cell(g.Key)} | {g.Count():#,0} |")));
            return Source($"Top values of {t.Columns[c]}", text.ToString(), md.ToString(), doc.Path);
        }

        // Stats of the named numeric columns, or of every numeric column for a summary.
        var statCols = numeric.Count > 0 ? numeric : Enumerable.Range(0, t.Columns.Count).Where(t.IsNumeric).Take(8).ToList();
        if (statCols.Count == 0 || Regex.IsMatch(q, @"\b(?:columns|what\s+fields|header)\b") && numeric.Count == 0)
        {
            text.Append("Columns: " + string.Join(", ", t.Columns.Select((c, i) => $"{c} ({(t.IsNumeric(i) ? "number" : "text")})")));
            md.Append("| Column | Type | Example |\n|---|---|---|\n" + string.Join("\n", t.Columns.Select((c, i) => $"| {ToolText.Cell(c)} | {(t.IsNumeric(i) ? "number" : "text")} | {ToolText.Cell(t.Rows.Count > 0 ? t.Cell(0, i) : "")} |")));
            return Source("Columns of " + Path.GetFileName(doc.Path), text.ToString(), md.ToString(), doc.Path);
        }
        md.Append("| Column | Count | Sum | Average | Median | Min | Max |\n|---|---|---|---|---|---|---|\n");
        foreach (var c in statCols)
        {
            var xs = t.Numbers(c);
            if (xs.Count == 0) continue;
            var sorted = xs.OrderBy(x => x).ToList();
            double median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
            double sd = xs.Count > 1 ? Math.Sqrt(xs.Sum(x => Math.Pow(x - xs.Average(), 2)) / (xs.Count - 1)) : 0;
            int minRow = Enumerable.Range(0, t.Rows.Count).FirstOrDefault(r => DataTable.TryNumber(t.Cell(r, c), out var v) && v == sorted[0]);
            int maxRow = Enumerable.Range(0, t.Rows.Count).FirstOrDefault(r => DataTable.TryNumber(t.Cell(r, c), out var v) && v == sorted[^1]);
            string RowLabel(int r) => t.Columns.Count > 1 && !t.IsNumeric(0) && c != 0 ? $" ({t.Columns[0]} {t.Cell(r, 0)})" : $" (row {r + 2})";
            text.Append($"{t.Columns[c]}: count {xs.Count:#,0}, sum {N(xs.Sum())}, average {N(xs.Average())}, median {N(median)}, min {N(sorted[0])}{RowLabel(minRow)}, max {N(sorted[^1])}{RowLabel(maxRow)}, standard deviation {N(sd)}.\n");
            md.Append($"| {ToolText.Cell(t.Columns[c])} | {xs.Count:#,0} | {N(xs.Sum())} | {N(xs.Average())} | {N(median)} | {N(sorted[0])} | {N(sorted[^1])} |\n");
        }
        if (numeric.Count == 0) text.Append("Other columns: " + string.Join(", ", t.Columns.Where((c, i) => !t.IsNumeric(i))) + ".");
        return Source("Statistics of " + Path.GetFileName(doc.Path), text.ToString(), md.ToString(), doc.Path);
    }

    static string Agg(string q) =>
        Regex.IsMatch(q, @"\b(?:average|avg|mean)\b") ? "average" : Regex.IsMatch(q, @"\b(?:min|minimum|lowest|smallest)\b") ? "min" : Regex.IsMatch(q, @"\b(?:max|maximum|highest|largest|biggest)\b") ? "max" : Regex.IsMatch(q, @"\b(?:count|how\s+many|number\s+of)\b") ? "count" : "sum";
}

public sealed class CsvTool : TableTool
{
    public override string Key => "csv";
    public override string Name => "CSV analysis";
    public override string Description => "Works out totals, averages, min/max, top values and group-by summaries from an attached CSV file.";
    public override string Example => "total sales by region (with a CSV attached)";
    public override string Busy => "Analysing the CSV…";

    protected override bool Accepts(AIDocument d) => d.Path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || d.Path.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase);
    protected override DataTable? Load(AIDocument d, string question) => DataTable.ParseCsv(d.Text, Path.GetFileName(d.Path));
}

public sealed class SpreadsheetTool : TableTool
{
    public override string Key => "xlsx";
    public override string Name => "Spreadsheet calculations";
    public override string Description => "The same calculations on an attached Excel workbook (.xlsx): reads the cells of the first sheet, or the sheet you name.";
    public override string Example => "average of the Score column (with a spreadsheet attached)";
    public override string Busy => "Reading the spreadsheet…";

    protected override bool Accepts(AIDocument d) => d.Path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase);

    protected override DataTable? Load(AIDocument d, string question)
    {
        var sheet = Regex.Match(question, @"\b(?:sheet|tab)\s+[""']?([\w ]{1,31}?)[""']?(?:\s|$|[?.,])", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
        try
        {
            if (File.Exists(d.Path))
            {
                using var fs = File.OpenRead(d.Path);
                if (DataTable.ReadXlsx(fs, sheet) is { } t) return t;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException) { }
        return DataTable.ParseSheetText(d.Text, sheet) ?? DataTable.ParseSheetText(d.Text);
    }
}
