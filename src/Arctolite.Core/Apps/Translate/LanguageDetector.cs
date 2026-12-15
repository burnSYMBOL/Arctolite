namespace Arctolite.Core.Apps.Translate;

/// <summary>A guess at a text's language with a rough confidence (0..1).</summary>
public readonly record struct LanguageGuess(string Code, double Confidence);

/// <summary>
/// A small offline language detector: the writing system first (Hangul is Korean, kana is Japanese, Thai is Thai…),
/// then letters only one language uses (ß, ñ, ő, ř, ğ, ə…), then the commonest short words of each language. It's
/// right for a sentence or two of ordinary text; for a single word it says so with a low confidence.
/// </summary>
public static class LanguageDetector
{
    static readonly Dictionary<string, HashSet<string>> Words = new()
    {
        ["en"] = Set("the and is are was were you i to of in it that this for with not have be on my what how where do does can please thank hello hi hey friend friends good morning night thanks yes no there they we he she his her an at from by or as if so but all just very will would am"),
        ["de"] = Set("der die das und ist nicht ich du sie wir es ein eine zu mit von den dem auf für ist wie wo was bitte danke ja nein auch sind haben hallo freund freundin guten morgen tag abend nacht tschüss gut sehr mein meine dein ich bin heute"),
        ["fr"] = Set("le la les et est je tu il elle nous vous un une des du de pas que qui dans pour avec sur ce mais où comment merci oui non suis bonjour salut ami amie bonsoir revoir très bien aussi mon ma mes ton ta au aux sont avoir"),
        ["es"] = Set("el la los las y es en un una que de no por para con se lo como pero dónde donde qué gracias sí yo tú está estoy muy hola amigo amiga amigos adiós buenos buenas días noches tardes bien señor señora quiero tengo hay del al su sus mi mis cómo cuándo cuánto este esta eso también ahora hoy mañana porque"),
        ["it"] = Set("il lo la gli le e è un una che di non per con sono io tu come dove cosa grazie sì anche ma questo del della ciao amico amica buongiorno buonasera arrivederci bene molto mio mia oggi domani perché"),
        ["pt"] = Set("o a os as e é um uma que de não por para com se eu você como onde obrigado obrigada sim mas está estou muito do da olá oi amigo amiga bom dia boa noite tchau adeus bem meu minha hoje amanhã porque"),
        ["nl"] = Set("de het een en is niet ik je jij wij zijn van op te met voor maar waar hoe wat dank bedankt ja nee ook dat dit er hallo hoi vriend vriendin goedemorgen goedenavond dag goed heel mijn"),
        ["sv"] = Set("och är det en ett jag du han hon vi inte att på med för men var hur vad tack ja nej också som har den till"),
        ["da"] = Set("og er det en et jeg du han hun vi ikke at på med for men hvor hvordan hvad tak ja nej også som har den til"),
        ["nb"] = Set("og er det en et jeg du han hun vi ikke å på med for men hvor hvordan hva takk ja nei også som har den til"),
        ["nn"] = Set("og er det ein eit eg du han ho vi ikkje å på med for men kvar korleis kva takk ja nei også som har den til"),
        ["fi"] = Set("ja on ei se minä sinä hän me te he olen olet mitä missä miten kiitos kyllä mutta tämä että kun myös"),
        ["et"] = Set("ja on ei see mina sina tema meie teie nad olen oled mis kus kuidas aitäh jah aga see et kui ka"),
        ["pl"] = Set("i w jest nie to się na że z do jak co gdzie dziękuję tak ja ty on ona my są ale czy dla"),
        ["cs"] = Set("a je v se na to že s z do jak co kde děkuji ano ne já ty on ona my jsou ale pro jsem"),
        ["sk"] = Set("a je v sa na to že s z do ako čo kde ďakujem áno nie ja ty on ona my sú ale pre som"),
        ["sl"] = Set("in je v se na to da s z do kako kaj kje hvala da ne jaz ti on ona mi so ampak za sem"),
        ["hr"] = Set("i je u se na to da s z do kako što gdje hvala da ne ja ti on ona mi su ali za sam"),
        ["bs"] = Set("i je u se na to da s sa do kako šta gdje hvala da ne ja ti on ona mi su ali za sam"),
        ["hu"] = Set("a az és nem is egy hogy van én te ő mi ti ők hol hogyan mit köszönöm igen de ez meg"),
        ["ro"] = Set("și este nu în un o că de la cu pe pentru eu tu el ea noi unde cum ce mulțumesc da dar sunt"),
        ["tr"] = Set("ve bir bu da de ne için ben sen o biz siz nerede nasıl teşekkür evet hayır ama var değil çok"),
        ["az"] = Set("və bir bu da də nə üçün mən sən o biz siz harada necə təşəkkür bəli xeyr amma var deyil çox"),
        ["ca"] = Set("el la els les i és en un una que de no per amb es com però on què gràcies sí jo tu està molt"),
        ["gl"] = Set("o a os as e é un unha que de non por para con se eu ti como onde grazas si pero está moi"),
        ["eu"] = Set("eta da ez bat hau ni zu gu zer non nola eskerrik bai baina dut duzu dira"),
        ["id"] = Set("dan yang di ini itu tidak saya kamu dia kami apa di mana bagaimana terima kasih ya dengan untuk ada"),
        ["ms"] = Set("dan yang di ini itu tidak saya awak dia kami apa di mana bagaimana terima kasih ya dengan untuk ada"),
        ["tl"] = Set("ang ng sa at ay mga ako ikaw siya kami ano saan paano salamat oo hindi na po ito"),
        ["vi"] = Set("và là của không tôi bạn anh chị có một này đó ở đâu như thế nào cảm ơn vâng được những"),
        ["af"] = Set("die en is nie ek jy hy sy ons 'n van op met vir maar waar hoe wat dankie ja nee ook"),
        ["sq"] = Set("dhe është një që të në nuk unë ti ai ajo ne ku si çfarë faleminderit po jo por me"),
        ["is"] = Set("og er að ekki ég þú hann hún við í á með fyrir en hvar hvernig hvað takk já nei"),
        ["lv"] = Set("un ir ar uz es tu viņš viņa mēs kur kā kas paldies jā nē bet par ka"),
        ["lt"] = Set("ir yra su į aš tu jis ji mes kur kaip kas ačiū taip ne bet už kad"),
        ["mt"] = Set("u huwa hija li ma jien int aħna fejn kif x'inhu grazzi iva le imma għal ta"),
    };

    static readonly (string chars, string code, double weight)[] Letters =
    {
        ("ß", "de", 3), ("ñ¿¡", "es", 3), ("ãõ", "pt", 2.5), ("ő ű", "hu", 4), ("ł", "pl", 4), ("ś ź ć ń", "pl", 2),
        ("řů", "cs", 4), ("ěď", "cs", 2), ("ľĺŕ", "sk", 4), ("äô", "sk", 0.5), ("ğı", "tr", 3), ("ə", "az", 5), ("ăâî", "ro", 2), ("șț", "ro", 4),
        ("đ", "hr", 2), ("ạảấầẩẫậắằẳẵặẹẻẽếềểễệỉịọỏốồổỗộớờởỡợụủứừửữựỳỵỷỹơư", "vi", 5), ("å", "sv", 1.5), ("øæ", "da", 1.5),
        ("øæ", "nb", 1.5), ("ä ö", "fi", 0.6), ("õ", "et", 2), ("þð", "is", 5), ("āēīūķļņģ", "lv", 3), ("ąęėįųū", "lt", 3), ("ąę", "pl", 2),
        ("ħġ", "mt", 5), ("ż", "mt", 1), ("ż", "pl", 1.5), ("ç", "fr", 0.8), ("ç", "ca", 0.8), ("·", "ca", 4), ("œ", "fr", 3), ("ë", "sq", 2), ("ç", "sq", 0.8),
        ("ê", "pt", 0.6), ("è", "it", 0.6), ("ò", "ca", 1.5), ("ï", "nl", 0.8), ("ĳ", "nl", 4),
    };

    static HashSet<string> Set(string words) => new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    /// <summary>The likeliest language of <paramref name="text"/>, among <paramref name="candidates"/> when given. Null for text with no letters.</summary>
    public static LanguageGuess? Detect(string? text, IEnumerable<string>? candidates = null)
    {
        var ranked = Rank(text, candidates);
        return ranked.Count == 0 ? null : ranked[0];
    }

    /// <summary>Every candidate that scored, best first (confidences sum to at most 1).</summary>
    public static IReadOnlyList<LanguageGuess> Rank(string? text, IEnumerable<string>? candidates = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<LanguageGuess>();
        if (text.Length > 4000) text = text[..4000];
        var allow = candidates?.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Allowed(string c) => allow is null || allow.Contains(c);

        var counts = new Dictionary<LanguageScript, int>();
        int kana = 0, letters = 0;
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch)) continue;
            letters++;
            var s = ScriptOf(ch, out bool isKana);
            if (isKana) kana++;
            counts[s] = counts.GetValueOrDefault(s) + 1;
        }
        if (letters == 0) return Array.Empty<LanguageGuess>();
        var script = counts.MaxBy(kv => kv.Value).Key;
        var scores = new Dictionary<string, double>();
        void Add(string code, double v) { if (Allowed(code)) scores[code] = scores.GetValueOrDefault(code) + v; }

        switch (script)
        {
            case LanguageScript.Hangul: Add("ko", 10); break;
            case LanguageScript.Thai: Add("th", 10); break;
            case LanguageScript.Greek: Add("el", 10); break;
            case LanguageScript.Hebrew: Add("he", 10); break;
            case LanguageScript.Bengali: Add("bn", 10); break;
            case LanguageScript.Gujarati: Add("gu", 10); break;
            case LanguageScript.Kannada: Add("kn", 10); break;
            case LanguageScript.Malayalam: Add("ml", 10); break;
            case LanguageScript.Tamil: Add("ta", 10); break;
            case LanguageScript.Telugu: Add("te", 10); break;
            case LanguageScript.Japanese:
            case LanguageScript.Han:
                if (kana > 0) Add("ja", 10);
                else
                {
                    int trad = text.Count(c => TraditionalOnly.Contains(c)), simp = text.Count(c => SimplifiedOnly.Contains(c));
                    Add(trad > simp ? "zh-Hant" : "zh-Hans", 8);
                    Add(trad > simp ? "zh-Hans" : "zh-Hant", 2);
                    if (kana == 0 && counts.GetValueOrDefault(LanguageScript.Han) < 3) Add("ja", 1);
                }
                break;
            case LanguageScript.Devanagari:
                Add("hi", 2 + Hits(text, "है और का की के में नहीं मैं आप यह क्या"));
                Add("mr", 1 + Hits(text, "आहे आणि नाही मी तुम्ही हे काय मध्ये च्या"));
                break;
            case LanguageScript.Arabic:
                Add("ar", 2 + Hits(text, "في من على أن هذا ما لا إلى هل شكرا"));
                Add("fa", Has(text, "پچژگ") * 2 + Hits(text, "است در به از این که را با من شما"));
                Add("ur", Has(text, "ٹڈڑںے") * 2 + Hits(text, "ہے اور کا کی کے میں نہیں آپ یہ"));
                Add("ug", Has(text, "ېۆۈۇڭ") * 3 + Hits(text, "بىلەن ۋە بۇ مەن سىز"));
                break;
            case LanguageScript.Cyrillic:
                Add("ru", 2 + Has(text, "ыэё") + Hits(text, "и в не что я ты он она мы это как где спасибо да нет"));
                Add("uk", Has(text, "їєґ") * 3 + Has(text, "і") + Hits(text, "і в не що я ти він вона ми це як де дякую так ні"));
                Add("be", Has(text, "ў") * 4 + Has(text, "і") + Hits(text, "і ў не што я ты ён яна мы гэта як дзе дзякуй так не"));
                Add("bg", Has(text, "ъ") * 1.5 + Hits(text, "и в не че аз ти той тя ние това как къде благодаря да е на"));
                Add("sr", Has(text, "ђјљњћџ") * 3 + Hits(text, "и у не да ја ти он она ми то како где хвала је"));
                break;
            default:
                foreach (var (chars, code, weight) in Letters)
                    if (text.Any(c => chars.Contains(char.ToLowerInvariant(c)) && c != ' ')) Add(code, weight);
                var tokens = Tokens(text);
                foreach (var (code, set) in Words)
                {
                    int n = tokens.Count(set.Contains);
                    if (n > 0) Add(code, n * 1.2);
                }
                if (scores.Count == 0 && Allowed("en")) Add("en", 0.5);
                break;
        }
        if (scores.Count == 0) return Array.Empty<LanguageGuess>();
        double total = scores.Values.Sum();
        // Short texts are guesses: scale the confidence down below ~4 words.
        double certainty = Math.Min(1, Tokens(text).Count / 4.0 + (script is LanguageScript.Latin or LanguageScript.Cyrillic or LanguageScript.Arabic or LanguageScript.Devanagari ? 0 : 0.75));
        return scores.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new LanguageGuess(kv.Key, Math.Round(kv.Value / total * certainty, 3))).ToList();
    }

    /// <summary>
    /// The source language for "Detect language": the likeliest of <paramref name="candidates"/>, but a language whose
    /// models are downloaded wins over one that isn't when it scored nearly as well (so "hola amigo" with Spanish
    /// downloaded goes es → en, not pt → en), and the language being translated into is passed over for a downloaded
    /// one that has any evidence (text typed to be translated is rarely already in the target language).
    /// </summary>
    public static LanguageGuess? DetectSource(string? text, IEnumerable<string>? candidates, IReadOnlyCollection<string> installed, string? target)
    {
        var ranked = Rank(text, candidates);
        if (ranked.Count == 0) return null;
        var top = ranked[0];
        bool Usable(LanguageGuess g) => installed.Contains(g.Code) && g.Code != target;
        if (installed.Contains(top.Code) && top.Code != target) return top;
        var close = ranked.FirstOrDefault(g => Usable(g) && g.Confidence >= top.Confidence * 0.6);
        if (close.Code is not null) return close;
        if (top.Code == target && ranked.FirstOrDefault(Usable) is { Code: not null } other && other.Confidence > 0) return other;
        return top;
    }

    /// <summary>
    /// Which of two languages <paramref name="text"/> is in (for conversation mode's automatic turns): the
    /// detector's pick when it's one of them, otherwise <paramref name="fallback"/>.
    /// </summary>
    public static string Pick(string text, string a, string b, string fallback)
    {
        var g = Detect(text, new[] { a, b });
        return g is { } x && x.Confidence > 0.15 ? x.Code : fallback;
    }

    static List<string> Tokens(string text) => text.ToLowerInvariant()
        .Split(new[] { ' ', '\t', '\n', '\r', ',', '.', '!', '?', ';', ':', '"', '(', ')', '¿', '¡', '«', '»', '„', '“', '”' }, StringSplitOptions.RemoveEmptyEntries)
        .ToList();

    static int Hits(string text, string words)
    {
        var set = Set(words);
        return Tokens(text).Count(set.Contains);
    }

    static int Has(string text, string chars) => text.Any(c => chars.Contains(char.ToLowerInvariant(c))) ? 1 : 0;

    // A few dozen common characters that differ between the two Chinese scripts.
    const string TraditionalOnly = "這個們來對時說會為國們學後還麼點開關給讓應實現與東車長門問間電話謝見號買貴錢語書聽習幾樣愛";
    const string SimplifiedOnly = "这个们来对时说会为国学后还么点开关给让应实现与东车长门问间电话谢见号买贵钱语书听习几样爱";

    static LanguageScript ScriptOf(char c, out bool kana)
    {
        kana = false;
        int u = c;
        if (u is >= 0x3040 and <= 0x30FF) { kana = true; return LanguageScript.Japanese; }
        if (u is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0xF900 and <= 0xFAFF) return LanguageScript.Han;
        if (u is >= 0xAC00 and <= 0xD7AF or >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F) return LanguageScript.Hangul;
        if (u is >= 0x0400 and <= 0x04FF) return LanguageScript.Cyrillic;
        if (u is >= 0x0370 and <= 0x03FF) return LanguageScript.Greek;
        if (u is >= 0x0590 and <= 0x05FF) return LanguageScript.Hebrew;
        if (u is >= 0x0600 and <= 0x06FF or >= 0x0750 and <= 0x077F or >= 0xFB50 and <= 0xFEFF) return LanguageScript.Arabic;
        if (u is >= 0x0900 and <= 0x097F) return LanguageScript.Devanagari;
        if (u is >= 0x0980 and <= 0x09FF) return LanguageScript.Bengali;
        if (u is >= 0x0A80 and <= 0x0AFF) return LanguageScript.Gujarati;
        if (u is >= 0x0B80 and <= 0x0BFF) return LanguageScript.Tamil;
        if (u is >= 0x0C00 and <= 0x0C7F) return LanguageScript.Telugu;
        if (u is >= 0x0C80 and <= 0x0CFF) return LanguageScript.Kannada;
        if (u is >= 0x0D00 and <= 0x0D7F) return LanguageScript.Malayalam;
        if (u is >= 0x0E00 and <= 0x0E7F) return LanguageScript.Thai;
        return LanguageScript.Latin;
    }
}
