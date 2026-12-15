using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Bible;

// NO UI here: compiled into the tests.

/// <summary>
/// Recognises a book of the Bible from a heading or a table-of-contents entry as publishers write them: "GENESIS",
/// "The First Book of Moses, Called Genesis", "The Gospel According to St. Matthew", "1 Cor.", "I Kings",
/// "The Second Epistle of Paul the Apostle to the Corinthians", "Psalm 23", and the names in Spanish, Portuguese,
/// French and German ("San Mateo", "1 Reis", "Apocalypse", "1. Mose").
/// </summary>
public static class BibleBookNames
{
    // Other languages, in canonical order; "|" separates variants.
    const string Spanish = "Génesis;Éxodo;Levítico;Números;Deuteronomio;Josué;Jueces;Rut;1 Samuel;2 Samuel;1 Reyes;2 Reyes;1 Crónicas;2 Crónicas;Esdras;Nehemías;Ester;Job;Salmos|Salmo;Proverbios;Eclesiastés;Cantares|Cantar de los Cantares;Isaías;Jeremías;Lamentaciones;Ezequiel;Daniel;Oseas;Joel;Amós;Abdías;Jonás;Miqueas;Nahúm;Habacuc;Sofonías;Hageo;Zacarías;Malaquías;Mateo|San Mateo;Marcos|San Marcos;Lucas|San Lucas;Juan|San Juan;Hechos|Hechos de los Apóstoles;Romanos;1 Corintios;2 Corintios;Gálatas;Efesios;Filipenses;Colosenses;1 Tesalonicenses;2 Tesalonicenses;1 Timoteo;2 Timoteo;Tito;Filemón;Hebreos;Santiago;1 Pedro;2 Pedro;1 Juan;2 Juan;3 Juan;Judas;Apocalipsis";
    const string Portuguese = "Gênesis;Êxodo;Levítico;Números;Deuteronômio|Deuteronómio;Josué;Juízes;Rute;1 Samuel;2 Samuel;1 Reis;2 Reis;1 Crônicas|1 Crónicas;2 Crônicas|2 Crónicas;Esdras;Neemias;Ester;Jó;Salmos;Provérbios;Eclesiastes;Cânticos|Cântico dos Cânticos;Isaías;Jeremias;Lamentações;Ezequiel;Daniel;Oséias|Oseias;Joel;Amós;Obadias;Jonas;Miquéias|Miqueias;Naum;Habacuque;Sofonias;Ageu;Zacarias;Malaquias;Mateus;Marcos;Lucas;João;Atos|Actos;Romanos;1 Coríntios;2 Coríntios;Gálatas;Efésios;Filipenses;Colossenses;1 Tessalonicenses;2 Tessalonicenses;1 Timóteo;2 Timóteo;Tito;Filemom|Filémon;Hebreus;Tiago;1 Pedro;2 Pedro;1 João;2 João;3 João;Judas;Apocalipse";
    const string French = "Genèse;Exode;Lévitique;Nombres;Deutéronome;Josué;Juges;Ruth;1 Samuel;2 Samuel;1 Rois;2 Rois;1 Chroniques;2 Chroniques;Esdras;Néhémie;Esther;Job;Psaumes|Psaume;Proverbes;Ecclésiaste;Cantique des Cantiques;Ésaïe|Isaïe;Jérémie;Lamentations;Ézéchiel;Daniel;Osée;Joël;Amos;Abdias;Jonas;Michée;Nahum;Habacuc;Sophonie;Aggée;Zacharie;Malachie;Matthieu;Marc;Luc;Jean;Actes|Actes des Apôtres;Romains;1 Corinthiens;2 Corinthiens;Galates;Éphésiens;Philippiens;Colossiens;1 Thessaloniciens;2 Thessaloniciens;1 Timothée;2 Timothée;Tite;Philémon;Hébreux;Jacques;1 Pierre;2 Pierre;1 Jean;2 Jean;3 Jean;Jude;Apocalypse";
    const string German = "1 Mose|Genesis;2 Mose|Exodus;3 Mose|Levitikus;4 Mose|Numeri;5 Mose|Deuteronomium;Josua;Richter;Rut|Ruth;1 Samuel;2 Samuel;1 Könige;2 Könige;1 Chronik;2 Chronik;Esra;Nehemia;Ester|Esther;Hiob|Ijob;Psalmen|Psalm;Sprüche|Sprichwörter;Prediger|Kohelet;Hoheslied|Hohelied;Jesaja;Jeremia;Klagelieder;Hesekiel|Ezechiel;Daniel;Hosea;Joel;Amos;Obadja;Jona;Micha;Nahum;Habakuk;Zefanja|Zephanja;Haggai;Sacharja;Maleachi;Matthäus;Markus;Lukas;Johannes;Apostelgeschichte;Römer;1 Korinther;2 Korinther;Galater;Epheser;Philipper;Kolosser;1 Thessalonicher;2 Thessalonicher;1 Timotheus;2 Timotheus;Titus;Philemon;Hebräer;Jakobus;1 Petrus;2 Petrus;1 Johannes;2 Johannes;3 Johannes;Judas;Offenbarung";

    /// <summary>English names publishers use besides the usual ones.</summary>
    static readonly (int Book, string Name)[] EnglishExtra =
    {
        (19, "Psalm"), (22, "Song of Songs"), (22, "Canticle of Canticles"), (21, "Qoheleth"), (44, "Acts of the Apostles"),
        (66, "Revelation of John"), (66, "Revelation to John"), (66, "Revelation of Jesus Christ"), (66, "Revelation of St John the Divine"),
        (66, "Apocalypse of John"), (66, "Revelations"), (25, "Lamentations of Jeremiah"), (21, "Ecclesiastes or the Preacher"), (1, "1 Moses"), (2, "2 Moses"), (3, "3 Moses"), (4, "4 Moses"), (5, "5 Moses"),
        (11, "3 Kingdoms"), (12, "4 Kingdoms"), (9, "1 Kingdoms"), (10, "2 Kingdoms"), (13, "1 Paralipomenon"), (14, "2 Paralipomenon"),
    };

    /// <summary>Words that carry no name ("The Epistle of Paul the Apostle to the …"), in the languages above.</summary>
    static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "the", "book", "books", "of", "epistle", "letter", "general", "paul", "apostle", "to", "gospel", "according", "saint", "st", "called",
        "commonly", "holy", "s", "unto", "first", "second", "third", "prophet", "prophecy", "lamentations_of", "and",
        "san", "libro", "evangelio", "segun", "carta", "el", "los", "las", "de", "del", "apostol", "pablo", "a",
        "livre", "evangile", "selon", "epitre", "aux", "le", "la", "les", "du", "des", "apotre",
        "evangelho", "o", "do", "da", "dos", "das", "aos", "livro",
        "das", "buch", "evangelium", "nach", "brief", "an", "die", "der", "des", "den", "paulus",
    };

    /// <summary>Words that mark a title written out in full, where the book's name comes last ("… Called Genesis").</summary>
    static readonly HashSet<string> TitleWords = new(StringComparer.Ordinal)
    {
        "book", "gospel", "epistle", "letter", "called", "according", "evangelio", "segun", "carta", "livre", "evangile", "selon", "epitre",
        "evangelho", "livro", "buch", "evangelium", "nach", "brief", "libro", "revelation", "acts",
    };

    static readonly Dictionary<string, int> Names = Build();

    static Dictionary<string, int> Build()
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(int book, string name)
        {
            var k = Key(name);
            if (k.Length > 0) d.TryAdd(k, book);
        }
        foreach (var b in BibleBooks.All)
        {
            Add(b.Number, b.Name);
            Add(b.Number, b.Osis);
            // Short abbreviations ("Is", "Am", "Ex") would match ordinary words: only 3 letters and longer.
            foreach (var a in b.Abbreviations) if (a.Count(char.IsLetter) >= 3) Add(b.Number, a);
        }
        foreach (var (book, name) in EnglishExtra) Add(book, name);
        foreach (var list in new[] { Spanish, Portuguese, French, German })
        {
            var books = list.Split(';');
            for (int i = 0; i < books.Length && i < 66; i++)
                foreach (var n in books[i].Split('|')) Add(i + 1, n);
        }
        return d;
    }

    /// <summary>Lower case, no accents, no punctuation, single spaces, a leading ordinal as a digit ("First" → "1", "II" → "2", "1." → "1").</summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else sb.Append(' ');
        }
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 1 && words[0] == "the") words.RemoveAt(0);
        if (words.Count > 1)
        {
            string? n = words[0] switch
            {
                "1" or "i" or "first" or "1st" or "primera" or "primer" or "primero" or "premier" or "premiere" or "erste" or "erster" or "ersten" or "primeira" or "primeiro" or "1er" or "1re" => "1",
                "2" or "ii" or "second" or "2nd" or "segunda" or "segundo" or "deuxieme" or "zweite" or "zweiter" or "zweiten" or "2e" => "2",
                "3" or "iii" or "third" or "3rd" or "tercera" or "tercero" or "troisieme" or "dritte" or "dritter" or "dritten" or "terceira" or "terceiro" or "3e" => "3",
                "4" or "iv" or "fourth" or "4th" or "vierte" or "4e" => "4",
                "5" or "v" or "fifth" or "5th" or "funfte" or "5e" => "5",
                _ => null,
            };
            if (n is not null) words[0] = n;
        }
        // "1Cor" → "1 cor"
        if (words.Count > 0 && words[0].Length > 1 && char.IsDigit(words[0][0]) && char.IsLetter(words[0][1]))
        {
            var w = words[0];
            words[0] = w[..1];
            words.Insert(1, w[1..]);
        }
        return string.Join(' ', words);
    }

    /// <summary>The lookup key: normalised, with the words that carry no name left out.</summary>
    static string Key(string text)
    {
        var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kept = words.Where((w, i) => !Filler.Contains(w) || words.Length == 1).ToArray();
        return string.Join(' ', kept);
    }

    /// <summary>
    /// The book a heading or contents entry names, with a chapter when it ends in a number ("Psalm 23", "Genesis 1"),
    /// or null. "The Sign of Jonah" or "Paul's Prayer for the Ephesians" aren't book titles and don't match.
    /// </summary>
    public static (BibleBook Book, int Chapter)? Match(string? heading)
    {
        if (string.IsNullOrWhiteSpace(heading) || heading.Length > 120) return null;
        var norm = Normalize(heading);
        // "The First Book of Samuel, Otherwise Called the First Book of the Kings", "Ecclesiastes or, the Preacher":
        // the name comes before the alternative.
        foreach (var cut in new[] { " otherwise ", " commonly ", " or " })
        {
            int at = norm.IndexOf(cut, StringComparison.Ordinal);
            if (at > 0) { norm = norm[..at]; break; }
        }
        var words = norm.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0) return null;
        int chapter = 0;
        // A trailing chapter number ("Psalm 23", "Genesis 1", "Matthew 5:1" is not a heading).
        if (words.Count > 1 && int.TryParse(words[^1], out var n) && n is > 0 and < 200 && !char.IsDigit(words[^2][0]))
        {
            chapter = n;
            words.RemoveAt(words.Count - 1);
        }
        bool fullTitle = words.Any(TitleWords.Contains);
        var kept = words.Where(w => !Filler.Contains(w) || words.Count == 1).ToList();
        if (kept.Count == 0) return null;
        if (Names.TryGetValue(string.Join(' ', kept), out var book)) return (BibleBooks.Get(book), chapter);
        if (!fullTitle) return null;
        // "The First Book of Moses, Called Genesis": the name is at the end.
        for (int take = Math.Min(4, kept.Count - 1); take >= 1; take--)
            if (Names.TryGetValue(string.Join(' ', kept.Skip(kept.Count - take)), out book)) return (BibleBooks.Get(book), chapter);
        // "Paul's First Epistle to the Corinthians": an ordinal in the middle.
        var ordinal = words.Select(w => w switch { "first" or "i" => "1", "second" or "ii" => "2", "third" or "iii" => "3", _ => null }).FirstOrDefault(x => x is not null);
        if (ordinal is not null && Names.TryGetValue(ordinal + " " + kept[^1], out book)) return (BibleBooks.Get(book), chapter);
        return null;
    }
}
