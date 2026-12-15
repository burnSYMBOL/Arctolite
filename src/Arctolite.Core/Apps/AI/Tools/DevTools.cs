using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>Pulls the text a tool should work on out of a question: after a colon, in quotes or backticks, or on the next lines.</summary>
public static partial class Payload
{
    [GeneratedRegex(@"```[a-zA-Z]*\n?(?<t>[\s\S]*?)```|`(?<t>[^`]+)`|""(?<t>[^""]+)""|“(?<t>[^”]+)”|'(?<t>[^']{2,})'")] private static partial Regex Quoted();

    /// <summary>The payload, or null. <paramref name="afterWords"/> is a regex of the command words (what follows them is the text).</summary>
    public static string? Extract(string question, Regex afterWords)
    {
        var q = question.Trim();
        var quoted = Quoted().Match(q);
        if (quoted.Success) return quoted.Groups["t"].Value;
        int nl = q.IndexOf('\n');
        if (nl > 0 && afterWords.IsMatch(q[..nl])) return q[(nl + 1)..].Trim('\r', '\n');
        int colon = q.IndexOf(':');
        if (colon > 0 && colon < 80 && colon + 1 < q.Length && char.IsWhiteSpace(q[colon + 1]) && afterWords.IsMatch(q[..colon]) && q[(colon + 1)..].Trim().Length > 0) return q[(colon + 1)..].TrimStart(' ').TrimEnd();
        var m = afterWords.Match(q);
        if (m.Success && m.Index + m.Length < q.Length)
        {
            var rest = q[(m.Index + m.Length)..].Trim();
            rest = Regex.Replace(rest, @"^(?:of|for|the|this|text|string|following|me|from|in|to)\s+", "", RegexOptions.IgnoreCase);
            rest = Regex.Replace(rest, @"^(?:of|for|the|this|text|string|following)\s+", "", RegexOptions.IgnoreCase);
            return rest.Length > 0 ? rest : null;
        }
        return null;
    }
}

// ==================================================================================================== hashing

public sealed partial class HashTool : AITool
{
    public override string Key => "hash";
    public override string Name => "Hashing";
    public override string Category => "Developer";
    public override string Description => "SHA-256, SHA-1, SHA-512, MD5 and CRC-32 of some text, or of a file on this PC named by its path.";
    public override string Example => "sha256 of hello world";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "hash of: " + input;
    public override string Busy => "Hashing…";

    [GeneratedRegex(@"\b(?<alg>sha-?256|sha-?1|sha-?512|sha-?384|md5|crc-?32|checksum|hash)(?:\s+(?:hash|sum|checksum|digest))?\b(?:\s+(?:of|for))?", RegexOptions.IgnoreCase)] private static partial Regex Alg();
    [GeneratedRegex(@"^(?:what\s+is\s+(?:a|an|the)\s+|how\s+(?:does|do|to)\b|explain\b|why\b|is\s+(?:md5|sha))|\bdifference\s+between\b|\bvs\.?\b|\bversus\b|\bcompare\b|\b(?:safe|secure|broken|better)\b", RegexOptions.IgnoreCase)] private static partial Regex Explaining();
    [GeneratedRegex(@"(?<p>(?:[A-Za-z]:\\|\\\\|~/|/)(?:[^\s""'<>|?*]+(?: [^\s""'<>|?*\\/]+)*)+)")] private static partial Regex PathLike();

    public override double Match(string question)
    {
        if (question.Length > 20000 || Explaining().IsMatch(question)) return 0;
        var m = Alg().Match(question);
        if (!m.Success) return 0;
        bool verb = Regex.IsMatch(question, @"\b(?:hash|compute|calculate|generate|get|give|what(?:'s|\s+is)\s+the|make)\b", RegexOptions.IgnoreCase) || m.Index == 0;
        if (!verb || Payload.Extract(question, Alg()) is not { Length: > 0 }) return 0;
        return 0.93;
    }

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var m = Alg().Match(question);
        var payload = Payload.Extract(question, Alg());
        if (!m.Success || payload is null) return null;
        var alg = m.Groups["alg"].Value.ToLowerInvariant().Replace("-", "");
        // A file on this PC?
        string? path = null;
        var p = payload.Trim().Trim('"', '\'');
        if (p.StartsWith("~/")) p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p[2..]);
        if ((PathLike().IsMatch(p) || p.Contains('\\') || p.Contains('/')) && LocalFile(p) is { } full) path = full;
        var rows = new List<(string, string)>();
        string label;
        if (path is not null && !IsRegularFile(path))
            return Instant("Hash", $"{Path.GetFileName(path)} isn't an ordinary file (a pipe, device or socket), so it can't be hashed.");
        if (path is not null)
        {
            var info = new FileInfo(path);
            label = $"{info.Name} ({info.Length:#,0} bytes)";
            foreach (var a in Algorithms(alg))
            {
                await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, useAsync: true);
                if (!fs.CanSeek) return Instant("Hash", $"{info.Name} isn't an ordinary file, so it can't be hashed.");
                rows.Add((a, await HashStream(a, fs, ct).ConfigureAwait(false)));
            }
        }
        else
        {
            var bytes = Encoding.UTF8.GetBytes(payload);
            label = payload.Length > 60 ? $"text ({payload.Length:#,0} characters, UTF-8)" : $"\"{payload}\" (UTF-8)";
            foreach (var a in Algorithms(alg)) rows.Add((a, Hash(a, bytes)));
        }
        var md = "Hash of " + ToolText.Cell(label) + "\n\n" + string.Join("\n\n", rows.Select(r => $"**{r.Item1}**\n`{r.Item2}`"));
        return Instant("Hash", $"{label}\n" + ToolText.Lines(rows), md);
    }

    /// <summary>
    /// The full path of an ordinary local file, or null. Network (UNC) and device paths ("\\server\share", "\\.\PhysicalDrive0",
    /// "\\?\…") are refused — touching a UNC path makes Windows sign in to that server — and so are Unix device and
    /// kernel trees (/dev, /proc, /sys: endless or blocking reads), also when reached through a link.
    /// </summary>
    public static string? LocalFile(string p)
    {
        try
        {
            if (p.StartsWith(@"\\", StringComparison.Ordinal) || p.StartsWith("//", StringComparison.Ordinal)) return null;
            var full = Path.GetFullPath(p);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) || !File.Exists(full)) return null;
            var target = File.ResolveLinkTarget(full, returnFinalTarget: true)?.FullName ?? full;
            if (target.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            if (!OperatingSystem.IsWindows())
                foreach (var dir in new[] { "/dev/", "/proc/", "/sys/" })
                    if (full.StartsWith(dir, StringComparison.Ordinal) || target.StartsWith(dir, StringComparison.Ordinal)) return null;
            return full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// Whether the path (links followed) is an ordinary file — checked before opening it, since opening a FIFO blocks
    /// until something writes to it and a device can be endless. Windows: not a device. Unix: the file type from stat.
    /// </summary>
    public static bool IsRegularFile(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return (File.GetAttributes(path) & (FileAttributes.Device | FileAttributes.Directory)) == 0;
            var status = new byte[512]; // the runtime's FileStatus: Flags (int), Mode (int), …
            if (UnixStat(path, status) != 0) return false;
            return (BitConverter.ToInt32(status, 4) & 0xF000) == 0x8000; // S_IFMT == S_IFREG
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // No stat: refuse what looks like a special file (they report no size), hash the rest.
            try { return new FileInfo(path).Length > 0; } catch (Exception) { return false; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("libSystem.Native", EntryPoint = "SystemNative_Stat", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
    static extern int UnixStat(string path, byte[] output);

    static IEnumerable<string> Algorithms(string alg) => alg switch
    {
        "sha256" => new[] { "SHA-256" }, "sha1" => new[] { "SHA-1" }, "sha512" => new[] { "SHA-512" }, "sha384" => new[] { "SHA-384" }, "md5" => new[] { "MD5" }, "crc32" => new[] { "CRC-32" },
        _ => new[] { "SHA-256", "SHA-1", "MD5" },
    };

    public static string Hash(string alg, byte[] data) => alg switch
    {
        "SHA-1" => Convert.ToHexStringLower(SHA1.HashData(data)),
        "SHA-512" => Convert.ToHexStringLower(SHA512.HashData(data)),
        "SHA-384" => Convert.ToHexStringLower(SHA384.HashData(data)),
        "MD5" => Convert.ToHexStringLower(MD5.HashData(data)),
        "CRC-32" => (Png.Crc32(data) ^ 0xFFFFFFFFu).ToString("x8", CultureInfo.InvariantCulture),
        _ => Convert.ToHexStringLower(SHA256.HashData(data)),
    };

    static async Task<string> HashStream(string alg, Stream s, CancellationToken ct)
    {
        if (alg == "CRC-32")
        {
            uint crc = 0xFFFFFFFFu;
            var buf = new byte[1 << 16];
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0) crc = Png.Crc32(buf.AsSpan(0, n), crc);
            return (crc ^ 0xFFFFFFFFu).ToString("x8", CultureInfo.InvariantCulture);
        }
        var name = alg switch { "SHA-1" => HashAlgorithmName.SHA1, "SHA-512" => HashAlgorithmName.SHA512, "SHA-384" => HashAlgorithmName.SHA384, "MD5" => HashAlgorithmName.MD5, _ => HashAlgorithmName.SHA256 };
        using var h = IncrementalHash.CreateHash(name);
        var b = new byte[1 << 16];
        int r;
        while ((r = await s.ReadAsync(b, ct).ConfigureAwait(false)) > 0) h.AppendData(b, 0, r);
        return Convert.ToHexStringLower(h.GetHashAndReset());
    }
}

// ==================================================================================================== UUIDs

public sealed partial class UuidTool : AITool
{
    public override string Key => "uuid";
    public override string Name => "UUID generator";
    public override string Category => "Developer";
    public override string Description => "New random UUIDs/GUIDs (version 4) or time-ordered ones (version 7).";
    public override string Example => "generate 5 uuids";
    public override string? AsQuestion(string input) => "generate uuid " + input;
    public override string Busy => "Generating…";

    [GeneratedRegex(@"\b(?:generate|create|make|give\s+me|new|random|get|need)\b.*\b(?:uuid|guid)s?\b|\b(?:uuid|guid)s?\s*(?:v?[47])?\s*(?:generator|please)?$|^(?:uuid|guid)(?:v?[47])?$|^\d{1,3}\s+(?:uuid|guid)s?$", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public override double Match(string question)
    {
        var s = ToolText.Norm(question);
        if (s.Length > 120 || Regex.IsMatch(s, @"^(?:what|how|why|explain|difference)\b")) return 0;
        return Words().IsMatch(s) ? 0.95 : 0;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var s = ToolText.Norm(question);
        int n = Regex.Match(s, @"\b(\d{1,3})\b(?!\s*(?:v|version))") is { Success: true } c && int.TryParse(c.Value, out var k) ? Math.Clamp(k, 1, 50) : 1;
        if (Regex.IsMatch(s, @"(?:v|version\s*)[47]\b") && Regex.Match(s, @"\b(\d{1,3})\b") is { Success: true } only && (only.Value is "4" or "7") && !Regex.IsMatch(s, @"\b\d{1,3}\s+(?:uuid|guid)")) n = 1;
        bool v7 = Regex.IsMatch(s, @"\bv7\b|version\s*7|uuidv7|time[- ]?(?:ordered|based|sortable)");
        bool upper = s.Contains("upper") || s.Contains("guid") && !s.Contains("uuid");
        bool braces = s.Contains("brace");
        var ids = Enumerable.Range(0, n).Select(_ => v7 ? Guid.CreateVersion7(ctx.Now) : Guid.NewGuid()).Select(g =>
        {
            var t = g.ToString(braces ? "B" : "D");
            return upper ? t.ToUpperInvariant() : t;
        }).ToList();
        var title = $"UUID{(n > 1 ? "s" : "")} (version {(v7 ? 7 : 4)})";
        return Task.FromResult<ToolOutput?>(Instant(title, string.Join("\n", ids), ToolText.Code(string.Join("\n", ids))));
    }
}

// ==================================================================================================== passwords

public sealed partial class PasswordTool : AITool
{
    public override string Key => "password";
    public override string Name => "Password generator";
    public override string Category => "Developer";
    public override string Description => "Strong random passwords (length and character sets you choose), passphrases and PINs, generated on this PC.";
    public override string Example => "generate a 20 character password without symbols";
    public override string? AsQuestion(string input) => "generate a password " + input;
    public override string Busy => "Generating…";

    [GeneratedRegex(@"\b(?:generate|create|make|give\s+me|suggest|new|random|strong|secure|need|get)\b.{0,40}\b(?:password|passphrase|pass\s+phrase|pin(?:\s+code|\s+number)?)s?\b|^(?:password|passphrase|pin)s?(?:\s+generator)?(?:\s+(?:of\s+|with\s+)?\d{1,3}\s*(?:words?|char(?:acter)?s?|digits?|long))?$|^\d{1,3}[\s-]+(?:word|char(?:acter)?|digit)s?\s+(?:password|passphrase|pin)$", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public override double Match(string question)
    {
        var s = ToolText.Norm(question);
        if (s.Length > 160 || Regex.IsMatch(s, @"^(?:what|how|why|explain|is\s+my|my\s+|reset|forgot|change|where|which|tips|best)\b|\b(?:reset|forgot|forgotten|recover|change|manager|wifi|leak|breach|hack)\b")) return 0;
        return Words().IsMatch(s) ? 0.95 : 0;
    }

    const string Lower = "abcdefghijkmnopqrstuvwxyz", Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", Digits = "23456789", Symbols = "!@#$%^&*-_=+?";
    const string LowerAll = "abcdefghijklmnopqrstuvwxyz", UpperAll = "ABCDEFGHIJKLMNOPQRSTUVWXYZ", DigitsAll = "0123456789";

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var s = ToolText.Norm(question);
        int? len = Regex.Match(s, @"(\d{1,3})\s*(?:-\s*)?(?:char(?:acter)?s?|letters?|digits?|long|words?)?") is { Success: true } m && int.TryParse(m.Groups[1].Value, out var l) ? l : null;
        int count = Regex.Match(s, @"\b(\d{1,2})\s+(?:passwords|passphrases|pins)\b") is { Success: true } cm ? Math.Clamp(int.Parse(cm.Groups[1].Value, CultureInfo.InvariantCulture), 1, 10) : 1;
        if (count > 1 && len == count) len = null;
        var results = new List<string>();
        string kind;
        double bits;
        if (Regex.IsMatch(s, @"pass\s*phrase|\bwords?\b"))
        {
            int words = Math.Clamp(len ?? 6, 3, 12);
            var sep = s.Contains("space") ? " " : s.Contains("dot") ? "." : s.Contains("underscore") ? "_" : "-";
            for (int i = 0; i < count; i++)
                results.Add(string.Join(sep, Enumerable.Range(0, words).Select(_ => WordList[RandomNumberGenerator.GetInt32(WordList.Length)])));
            bits = words * Math.Log2(WordList.Length);
            kind = $"Passphrase ({words} words)";
        }
        else if (Regex.IsMatch(s, @"\bpin\b"))
        {
            int digits = Math.Clamp(len ?? 6, 4, 12);
            for (int i = 0; i < count; i++) results.Add(RandomNumberGenerator.GetString(DigitsAll, digits));
            bits = digits * Math.Log2(10);
            kind = $"PIN ({digits} digits)";
        }
        else
        {
            int n = Math.Clamp(len ?? 20, 6, 128);
            bool noSym = Regex.IsMatch(s, @"\b(?:no|without|exclude|excluding)\s+(?:special\s+)?(?:symbols?|special\s+char(?:acter)?s?|punctuation)|alphanumeric");
            bool noDigits = Regex.IsMatch(s, @"\b(?:no|without)\s+(?:numbers?|digits?)") || s.Contains("letters only");
            bool noUpper = Regex.IsMatch(s, @"\b(?:no|without)\s+(?:upper\s*case|capitals?)|lower\s*case\s+only|all\s+lower");
            bool ambiguousOk = s.Contains("ambiguous") && !s.Contains("no ambiguous") && !s.Contains("without ambiguous");
            var sets = new List<string> { ambiguousOk ? LowerAll : Lower };
            if (!noUpper) sets.Add(ambiguousOk ? UpperAll : Upper);
            if (!noDigits) sets.Add(ambiguousOk ? DigitsAll : Digits);
            if (!noSym) sets.Add(Symbols);
            var all = string.Concat(sets);
            for (int i = 0; i < count; i++)
            {
                // One of each chosen set, the rest from all of them, then shuffled.
                var chars = sets.Select(set => set[RandomNumberGenerator.GetInt32(set.Length)]).Concat(Enumerable.Range(0, Math.Max(0, n - sets.Count)).Select(_ => all[RandomNumberGenerator.GetInt32(all.Length)])).Take(n).ToArray();
                RandomNumberGenerator.Shuffle(chars.AsSpan());
                results.Add(new string(chars));
            }
            bits = n * Math.Log2(all.Length);
            kind = $"Password ({n} characters)";
        }
        var strength = bits >= 100 ? "very strong" : bits >= 70 ? "strong" : bits >= 45 ? "fair" : "weak";
        var md = ToolText.Code(string.Join("\n", results)) + $"\n\n{kind} · about {bits:0} bits of entropy ({strength}) · made on this PC, not sent anywhere";
        return Task.FromResult<ToolOutput?>(Instant(kind, string.Join("\n", results), md));
    }

    /// <summary>Short, common, easy-to-type English words for passphrases (about 1,000: nearly 10 bits each).</summary>
    public static readonly string[] WordList = BuildWords();

    static string[] BuildWords()
    {
        const string words =
            "able acid acorn actor adapt adult agent agree ahead aisle alarm album alert algae alien alley allow alpha amber amble ample angel anger angle ankle apple apron arena argue arise armor aroma arrow artist ashen aside aspen atlas atom attic audio aunt autumn avid awake award axis " +
            "bacon badge bagel baker balmy bamboo banjo barn baron basil basin batch beach beacon beard beast bench berry bike bingo birch bison blade blank blaze blend bliss block bloom blush board boat bonus boost booth boots bored brass brave bread brick bride brief brisk broom brush " +
            "bucket buddy bugle build bulb bunny burst cabin cable cactus cadet camel camera candy canoe canvas canyon cargo carol carrot carve castle catch cedar chalk charm chart chase cheek cheer chef cherry chess chest chick chili chirp choir chord chunk cider cinema circus civic claim " +
            "clamp clap clay clerk click cliff climb cloak clock cloud clover clown coach coast cobra cocoa comet comic coral cork corn cotton couch cough count cover coyote crab craft crane crate crest crisp crow crown crumb crust cubic cumin curly curve cycle daisy dance dandy dawn " +
            "decal decoy delta denim depot depth desk dial diary diner disco ditch diver dizzy dock dodge dolphin donut dough dove draft dragon drama dream dress drift drill drum duck dune dusk dwarf eager eagle early earth easel echo eclair edge eel elbow elder elect elf elk elm " +
            "ember emerald empty enjoy entry envoy epic equal erase essay ethic event exact exile exit extra fable faint fairy faith falcon fancy farm feast feather fence ferry fetch fever fiber field fiesta fifty final finch fjord flag flame flash fleet flint float flock flora flute " +
            "focus foggy folk forest forge fork fossil fox frame fresh frog frost fruit fudge fungi gala galaxy gamer garden garlic gauge gazebo gecko gem genie giant ginger glade glass globe glove glow gnome goat golden gong goose gorge gospel gourd grace grain grape graph grass gravy " +
            "great green grill grin grove guard guava guest guide guitar gusto habit hammer hamster handy harbor harp hatch haven hazel heart hedge heron hiker hill hippo hobby holly honey hoop horse hotel hound humble humor husky hyena icicle icon idea igloo image inbox index inlet " +
            "input iris iron island ivory jacket jaguar jasmine jazz jeans jelly jewel jigsaw jockey jolly journal judge juice jumbo jungle juror kayak kebab kettle kiosk kitten kiwi knack knee knife koala label ladder ladle lagoon lake lamb lamp lance lantern laser latch lava lawn " +
            "layer leaf lemon lens level lilac lily limit linen lion liver lizard llama lobby lobster local locket lodge logic lotus lucky lunar lunch lyric macro magic magnet mango manor maple marble march market marsh mask mason meadow medal melon mentor merit metal meteor midst " +
            "mild mimic mint mirror mocha model mole monkey moose moral mosaic moss motel motor mouse mural museum music mustard myth nacho napkin narrow navy nectar needle neon nest nickel noble noodle north notch novel nutmeg oasis ocean octave olive omega onion opera orbit orchid " +
            "organ otter outer oval owl oxygen oyster paddle pagoda palace palm panda panel panther paper parade parcel parrot pasta pastel patch pearl pebble pecan pedal pelican pencil penguin pepper perch piano picnic pilot pinch pine pixel pizza plaid planet plaza pluck plum plush " +
            "poem polar pond pony poppy porch potato pouch prism prize prune pulse puma pumpkin punch puppet puppy quail quartz queen quest quick quiet quill quilt quota rabbit radar radio raft rain ranch rapid raven razor ready recipe reef relay relic remix rhino rhyme ribbon ridge " +
            "rifle ripple river roast robin robot rocket rodeo roof rookie rose rover royal ruby rugby ruler rumble saddle safari saga salad salmon salsa sandal satin sauce sauna scale scarf scene scoop scout scroll season seed sequel shade shark shelf shell sherpa shield shine ship " +
            "shore shrimp siren sketch skier skunk sled sleet slope sloth smile smoke snack snail snake sneaker solar sonic south spade spark spear spice spider spine spoon sport spray spring sprout squid stable stage stamp star steam steel stem stereo stone storm story stove straw " +
            "stream stripe studio sugar suite summit sunny surf swamp swan sweater swift syrup table tablet taco talent tango tapir target tavern teapot temple tennis tent thorn thrill thumb thunder ticket tiger timber toast token tomato topaz torch totem tower trail train treat trend " +
            "tribe trophy trout truck trumpet tulip tundra turkey turtle tutor tuxedo twig ultra umbra uncle union unity upper urban usher valley valve vapor vault velvet venom venus verse vessel video villa vinyl violin viper visor vista vivid vocal voice volcano voyage waffle wagon " +
            "walnut walrus water wave wheat whale wheel whisk widget willow window winter wizard wolf wombat wonder wool world yacht yard yarn yeast yodel yogurt young zebra zero zesty zinc zipper zodiac zone acre adobe agile amigo anvil apex arcade aspen bandit banner barrel " +
            "basket beetle bellow blossom bonsai bounty breeze bridge bronze buffalo bundle butter button cactus caramel carbon cashew cattle cavern celery cement cereal chapel cheddar chimney cinder citrus clinic cobalt coconut compass condor cookie copper cosmos cradle crayon cricket " +
            "crimson crystal cupcake custard dagger damsel denim desert diamond dinner domino doodle dragonfly drizzle dumpling eclipse elegant elephant embassy engine falafel fennel festival fiddle figure firefly flannel flavor folklore fountain freckle gadget gallery gazelle gelato " +
            "glacier gopher granite gravel griffin harvest hazelnut helmet hermit hickory horizon hummus iceberg igneous jackal jamboree jester juniper kernel kingdom ladybug lasagna lavender legend lemonade lettuce library lobster lullaby magenta mammoth mandolin marigold marmot " +
            "meringue minnow mitten monsoon morning muffin mushroom napkin nebula nugget oatmeal octopus orchard origami paprika parsley peacock peanut pepper pickle pigeon pinwheel pistachio platypus pretzel puffin quasar raccoon raisin rainbow raspberry reindeer riddle rooster " +
            "saffron sapphire sardine scallop seagull sequoia sherbet shuttle snowman sorbet sparrow spinach squirrel starfish sunflower teacup thimble thistle toucan tractor trellis truffle tugboat turnip unicorn vanilla velcro walrus whistle wildcat windmill yonder zeppelin";
        var list = words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        return list;
    }
}

// ==================================================================================================== encoding

public sealed partial class EncodeTool : AITool
{
    public override string Key => "encode";
    public override string Name => "Encode & decode";
    public override string Category => "Developer";
    public override string Description => "Base64, URL (percent) encoding, HTML entities, hex, binary, ROT13, and decoding JWTs (header and claims, without verifying).";
    public override string Example => "base64 decode aGVsbG8gd29ybGQ=";
    public override string? AsQuestion(string input) => input.Length == 0 ? null
        : Regex.Match(input, @"^(?<f>base\s?64|b64|url|uri|html|hex|binary|rot\s?13)\s+(?:(?<op>encode|decode|escape|unescape)\s+)?(?<t>[\s\S]+)$", RegexOptions.IgnoreCase) is { Success: true } m
            ? $"{m.Groups["f"].Value} {(m.Groups["op"].Success ? m.Groups["op"].Value : "encode")}: {m.Groups["t"].Value}"
        : Regex.Match(input, @"^(?<op>encode|decode)\s+(?<t>[\s\S]+)$", RegexOptions.IgnoreCase) is { Success: true } o ? $"base64 {o.Groups["op"].Value}: {o.Groups["t"].Value}"
        : "base64 encode: " + input;
    public override string Busy => "Decoding…";

    [GeneratedRegex(@"\b(?<f>base\s?64|b64|url|uri|percent|html(?:\s+entities)?|hex(?:adecimal)?|binary|rot\s?13|jwt)[\s-]*(?<op>encode|decode|escape|unescape|encoding|decoding)d?\b|\b(?<op>encode|decode|escape|unescape|convert)\s+(?:this\s+|the\s+following\s+|it\s+)?(?:(?:text|string)\s+)?(?:(?:to|from|as|in(?:to)?|with|using)\s+)?(?<f>base\s?64|b64|url|uri|html|hex|binary|rot\s?13|jwt)\b|\b(?<op>decode)\s+(?:this\s+|the\s+|my\s+)?(?<f>jwt|token)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Command();
    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*")] private static partial Regex Jwt();
    [GeneratedRegex(@"\b(?:(?:to|from|as|in(?:to)?|with|using)\s+)?(?:base\s?64|b64|url|uri|percent|html(?:\s+entities)?|hex(?:adecimal)?|binary|rot\s?13|jwt|token)?\s*(?:encode|decode|escape|unescape|encoding|decoding)d?(?:\s*(?:(?:to|from|as|in(?:to)?|with|using)\s+)?(?:base\s?64|b64|url|uri|html(?:\s+entities)?|hex(?:adecimal)?|binary|rot\s?13|jwt)\b)?|\b(?:convert)\s+.*?\b(?:to|into)\s+(?:base\s?64|hex|binary)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Words();

    public override double Match(string question)
    {
        if (question.Length > 20000) return 0;
        if (Regex.IsMatch(question, @"^\s*(?:what|how|why|explain|when)\b", RegexOptions.IgnoreCase) && !Jwt().IsMatch(question)) return 0;
        if (Command().IsMatch(question) && Payload.Extract(question, Words()) is { Length: > 0 }) return 0.95;
        if (Jwt().IsMatch(question) && Regex.IsMatch(question, @"\b(?:jwt|decode|token|claims|payload)\b", RegexOptions.IgnoreCase)) return 0.95;
        return 0;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var jwt = Jwt().Match(question);
        var c = Command().Match(question);
        var format = c.Success ? Regex.Replace(c.Groups["f"].Value.ToLowerInvariant(), @"\s", "") : "jwt";
        if (jwt.Success && (format is "jwt" or "token" or "base64" or "b64" || !c.Success)) return Task.FromResult(DecodeJwt(jwt.Value));
        var text = Payload.Extract(question, Words());
        if (text is null) return Task.FromResult<ToolOutput?>(null);
        var op = c.Groups["op"].Value.ToLowerInvariant();
        bool decode = op.StartsWith("decod") || op.StartsWith("unescape") || question.Contains(" from ", StringComparison.OrdinalIgnoreCase) && op == "convert";
        string result, label;
        try
        {
            (result, label) = format switch
            {
                "base64" or "b64" => decode ? (Encoding.UTF8.GetString(Base64Any(text)), "Base64 decoded") : (Convert.ToBase64String(Encoding.UTF8.GetBytes(text)), "Base64"),
                "url" or "uri" or "percent" => decode ? (Uri.UnescapeDataString(text.Replace('+', ' ')), "URL decoded") : (Uri.EscapeDataString(text), "URL encoded"),
                var f when f.StartsWith("html") => decode ? (WebUtility.HtmlDecode(text), "HTML decoded") : (HtmlEncoder.Default.Encode(text), "HTML encoded"),
                var f when f.StartsWith("hex") => decode ? (Encoding.UTF8.GetString(Convert.FromHexString(Regex.Replace(text, @"[\s:]|0x", ""))), "Hex decoded") : (Convert.ToHexStringLower(Encoding.UTF8.GetBytes(text)), "Hex"),
                "binary" => decode ? (Encoding.UTF8.GetString(Regex.Matches(text, "[01]{8}").Select(m => Convert.ToByte(m.Value, 2)).ToArray()), "Binary decoded")
                    : (string.Join(" ", Encoding.UTF8.GetBytes(text).Select(b => Convert.ToString(b, 2).PadLeft(8, '0'))), "Binary"),
                "rot13" => (Rot13(text), "ROT13"),
                _ => throw new FormatException(),
            };
        }
        catch (FormatException) { return Task.FromResult<ToolOutput?>(Instant("Decode", $"That isn't valid {format} text.")); }
        return Task.FromResult<ToolOutput?>(Instant(label, result, ToolText.Code(result)));
    }

    static byte[] Base64Any(string s)
    {
        s = Regex.Replace(s.Trim(), @"\s", "").Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }

    static string Rot13(string s) => new(s.Select(ch => ch is >= 'a' and <= 'z' ? (char)('a' + (ch - 'a' + 13) % 26) : ch is >= 'A' and <= 'Z' ? (char)('A' + (ch - 'A' + 13) % 26) : ch).ToArray());

    ToolOutput? DecodeJwt(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            string Pretty(string part)
            {
                using var doc = JsonDocument.Parse(Base64Any(part));
                return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            var header = Pretty(parts[0]);
            var payload = Pretty(parts[1]);
            var notes = new List<string>();
            using (var doc = JsonDocument.Parse(Base64Any(parts[1])))
                foreach (var claim in new[] { ("exp", "Expires"), ("iat", "Issued"), ("nbf", "Not before") })
                    if (doc.RootElement.TryGetProperty(claim.Item1, out var v) && v.TryGetInt64(out var unix))
                        notes.Add($"{claim.Item2}: {DateTimeOffset.FromUnixTimeSeconds(unix):yyyy-MM-dd HH:mm:ss} UTC");
            var md = "**Header**\n" + ToolText.Code(header, "json") + "\n\n**Payload**\n" + ToolText.Code(payload, "json") + (notes.Count > 0 ? "\n\n" + string.Join(" · ", notes) : "") + "\n\nThe signature was **not** verified.";
            return Instant("JWT decoded", "Header: " + header + "\nPayload: " + payload + "\n" + string.Join("\n", notes) + "\n(signature not verified)", md);
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return Instant("JWT", "That doesn't look like a valid JWT."); }
    }
}

// ==================================================================================================== JSON

public sealed partial class JsonTool : AITool
{
    public override string Key => "json";
    public override string Name => "JSON formatter";
    public override string Category => "Developer";
    public override string Description => "Pretty-prints, minifies and validates JSON (with the line and column of an error).";
    public override string Example => "format this json: {\"a\":1,\"b\":[1,2]}";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "format this json: " + input;
    public override string Busy => "Formatting JSON…";

    [GeneratedRegex(@"\b(?:format|pretty[\s-]?print|prettify|beautify|indent|minify|compact|validate|check|lint|fix|parse)\b.{0,20}\bjson\b|\bjson\b.{0,12}\b(?:format(?:ter)?|pretty|minif(?:y|ied)|valid(?:ate|ator)?|lint)\b|\bis\s+this\s+(?:valid\s+)?json\b", RegexOptions.IgnoreCase)]
    private static partial Regex Words();

    public override double Match(string question)
    {
        if (question.Length > 200_000) return 0;
        var t = question.TrimStart();
        if (Words().IsMatch(question) && FindJson(question) is not null) return 0.95;
        if ((t.StartsWith('{') || t.StartsWith('[')) && t.Length > 2 && IsJson(t.Trim())) return 0.85;
        return 0;
    }

    static bool IsJson(string s)
    {
        try { using var _ = JsonDocument.Parse(s, new JsonDocumentOptions { AllowTrailingCommas = false }); return true; }
        catch (JsonException) { return false; }
    }

    /// <summary>The JSON part of a question: from the first { or [ to the end (or a code block).</summary>
    static string? FindJson(string q)
    {
        var block = Regex.Match(q, @"```(?:json)?\s*\n?([\s\S]*?)```");
        if (block.Success) return block.Groups[1].Value.Trim();
        int i = q.IndexOfAny(new[] { '{', '[' });
        if (i < 0) return null;
        var s = q[i..].Trim();
        int last = Math.Max(s.LastIndexOf('}'), s.LastIndexOf(']'));
        return last >= 0 ? s[..(last + 1)] : s;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var json = FindJson(question);
        if (json is null) return Task.FromResult<ToolOutput?>(null);
        bool minify = Regex.IsMatch(question, @"\b(?:minify|compact|minified|one\s+line)\b", RegexOptions.IgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var output = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = !minify, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            var kind = doc.RootElement.ValueKind == JsonValueKind.Array ? $"an array of {doc.RootElement.GetArrayLength()}" : doc.RootElement.ValueKind == JsonValueKind.Object ? $"an object with {doc.RootElement.EnumerateObject().Count()} keys" : doc.RootElement.ValueKind.ToString().ToLowerInvariant();
            var note = $"Valid JSON ({kind}).";
            return Task.FromResult<ToolOutput?>(Instant(minify ? "JSON minified" : "JSON formatted", note + "\n" + output, note + "\n\n" + ToolText.Code(output, "json")));
        }
        catch (JsonException ex)
        {
            var where = ex.LineNumber is { } line ? $" at line {line + 1}, column {(ex.BytePositionInLine ?? 0) + 1}" : "";
            var msg = Regex.Replace(ex.Message, @"\s*LineNumber:.*$", "");
            return Task.FromResult<ToolOutput?>(Instant("JSON error", $"Invalid JSON{where}: {msg}", $"**Invalid JSON**{where}\n\n{msg}"));
        }
    }
}

// ==================================================================================================== text

public sealed partial class TextTool : AITool
{
    public override string Key => "text";
    public override string Name => "Text tools";
    public override string Category => "Text";
    public override string Description => "Case changes (upper, lower, title, camel, snake, kebab), word and character counts, reverse, sort or de-duplicate lines, slugify, trim.";
    public override string Example => "count the words in: The quick brown fox jumps over the lazy dog";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "count the words in: " + input;
    public override string Busy => "Working on the text…";

    [GeneratedRegex(@"^(?:please\s+)?(?:(?:convert|change|make|turn|put|transform|rewrite)\s+(?:this|it|the\s+following|the\s+text)?\s*(?:to|into|in)\s+)?(?<op>upper\s*case|uppercase|lower\s*case|lowercase|title\s*case|sentence\s*case|camel\s*case|pascal\s*case|snake\s*case|kebab\s*case|constant\s*case|all\s+caps|caps)\b|^(?:please\s+)?(?<op>count\s+(?:the\s+)?(?:words|characters|chars|letters|lines|sentences)|word\s+count|character\s+count|char\s+count|letter\s+count|reverse|sort(?:\s+(?:these|the|this))?\s+(?:lines|list|words|alphabetically)|sort\s+alphabetically|(?:remove|delete)\s+(?:the\s+)?duplicates?(?:\s+lines)?|dedupe|de-duplicate|deduplicate|unique\s+lines|slugify|make\s+(?:a|this\s+into\s+a)\s+slug|url\s+slug|trim\s+(?:the\s+)?(?:whitespace|spaces)|remove\s+(?:extra\s+)?(?:whitespace|spaces|blank\s+lines|empty\s+lines))\b|^how\s+many\s+(?<op>words|characters|chars|letters)\s+(?:are\s+)?(?:in|does)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Command();

    public override double Match(string question)
    {
        if (question.Length > 100_000) return 0;
        var m = Command().Match(question.Trim());
        if (!m.Success) return 0;
        var p = Payload.Extract(question, Command());
        return p is { Length: > 0 } ? 0.93 : 0;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var m = Command().Match(question.Trim());
        var text = Payload.Extract(question, Command());
        if (!m.Success || text is null) return Task.FromResult<ToolOutput?>(null);
        var op = Regex.Replace(m.Groups["op"].Value.ToLowerInvariant(), @"\s+", " ");
        var lines = text.Replace("\r\n", "\n").Split('\n');
        string? result = null;
        string label = "Text";
        if (op.Contains("count") || op is "words" or "characters" or "chars" or "letters")
        {
            var words = Regex.Matches(text, @"[\p{L}\p{N}][\p{L}\p{N}'’_-]*").Count;
            var rows = new List<(string, string)>
            {
                ("Words", words.ToString("#,0", CultureInfo.InvariantCulture)), ("Characters", text.Length.ToString("#,0", CultureInfo.InvariantCulture)),
                ("Characters (no spaces)", text.Count(c => !char.IsWhiteSpace(c)).ToString("#,0", CultureInfo.InvariantCulture)), ("Letters", text.Count(char.IsLetter).ToString("#,0", CultureInfo.InvariantCulture)),
                ("Lines", lines.Length.ToString("#,0", CultureInfo.InvariantCulture)), ("Sentences", Math.Max(text.Trim().Length > 0 ? 1 : 0, Regex.Matches(text, @"[.!?]+(?:\s|$)").Count).ToString("#,0", CultureInfo.InvariantCulture)),
                ("Reading time", $"{Math.Max(1, Math.Round(words / 238.0)):0} min"),
            };
            var key = op.Contains("word") ? "Words" : op.Contains("letter") ? "Letters" : op.Contains("line") ? "Lines" : op.Contains("sentence") ? "Sentences" : "Characters";
            var head = rows.First(r => r.Item1 == key);
            return Task.FromResult<ToolOutput?>(Instant("Text count", ToolText.Lines(rows), $"**{head.Item2}** {head.Item1.ToLowerInvariant()}\n\n" + ToolText.Table(rows, "", "")));
        }
        var words2 = Regex.Matches(text, @"[\p{L}\p{N}]+").Select(x => x.Value).ToList();
        var ti = CultureInfo.InvariantCulture.TextInfo;
        switch (op)
        {
            case var o when o.StartsWith("upper") || o is "all caps" or "caps": result = text.ToUpperInvariant(); label = "UPPER CASE"; break;
            case var o when o.StartsWith("lower"): result = text.ToLowerInvariant(); label = "lower case"; break;
            case var o when o.StartsWith("title"): result = ti.ToTitleCase(text.ToLowerInvariant()); label = "Title Case"; break;
            case var o when o.StartsWith("sentence"): result = Regex.Replace(text.ToLowerInvariant(), @"(^\s*|[.!?]\s+)(\p{L})", x => x.Groups[1].Value + x.Groups[2].Value.ToUpperInvariant()); label = "Sentence case"; break;
            case var o when o.StartsWith("camel"): result = string.Concat(words2.Select((w, i) => i == 0 ? w.ToLowerInvariant() : Cap(w))); label = "camelCase"; break;
            case var o when o.StartsWith("pascal"): result = string.Concat(words2.Select(Cap)); label = "PascalCase"; break;
            case var o when o.StartsWith("snake"): result = string.Join("_", words2.Select(w => w.ToLowerInvariant())); label = "snake_case"; break;
            case var o when o.StartsWith("constant"): result = string.Join("_", words2.Select(w => w.ToUpperInvariant())); label = "CONSTANT_CASE"; break;
            case var o when o.StartsWith("kebab"): result = string.Join("-", words2.Select(w => w.ToLowerInvariant())); label = "kebab-case"; break;
            case "reverse": result = lines.Length > 1 && question.Contains("lines", StringComparison.OrdinalIgnoreCase) ? string.Join("\n", lines.Reverse()) : string.Concat(Elements(text).Reverse()); label = "Reversed"; break;
            case var o when o.StartsWith("sort"):
                var items = lines.Length > 1 ? lines : text.Split(',', StringSplitOptions.TrimEntries);
                var sorted = items.Where(x => x.Length > 0).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (Regex.IsMatch(question, @"\b(?:reverse|descending|z\s*-\s*a)\b", RegexOptions.IgnoreCase)) sorted.Reverse();
                result = string.Join(lines.Length > 1 ? "\n" : ", ", sorted); label = "Sorted"; break;
            case var o when o.Contains("duplicate") || o.Contains("dedupe") || o.StartsWith("unique"):
                var src = lines.Length > 1 ? lines : text.Split(',', StringSplitOptions.TrimEntries);
                var unique = src.Distinct(StringComparer.Ordinal).ToList();
                result = string.Join(lines.Length > 1 ? "\n" : ", ", unique); label = $"Duplicates removed ({src.Length - unique.Count})"; break;
            case var o when o.Contains("slug"): result = Slug(text); label = "Slug"; break;
            case var o when o.StartsWith("trim") || o.StartsWith("remove"):
                result = o.Contains("blank") || o.Contains("empty") ? string.Join("\n", lines.Where(l => l.Trim().Length > 0)) : string.Join("\n", lines.Select(l => Regex.Replace(l.Trim(), @"[ \t]+", " ")));
                label = "Cleaned up"; break;
        }
        if (result is null) return Task.FromResult<ToolOutput?>(null);
        return Task.FromResult<ToolOutput?>(Instant(label, result, ToolText.Code(result)));
    }

    static IEnumerable<string> Elements(string s)
    {
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext()) yield return (string)e.Current;
    }

    static string Cap(string w) => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant();

    public static string Slug(string s)
    {
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in norm)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        }
        return Regex.Replace(sb.ToString(), "-{2,}", "-").Trim('-');
    }
}

// ==================================================================================================== QR codes

public sealed partial class QrTool : AITool
{
    public override string Key => "qr";
    public override string Name => "QR code";
    public override string Category => "Developer";
    public override string Description => "Makes a QR code picture for a link, Wi-Fi network or any text.";
    public override string Example => "qr code for https://example.com";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "qr code for " + input;
    public override string Busy => "Drawing the QR code…";

    [GeneratedRegex(@"\b(?:qr|qr-code|qrcode)\b(?:\s+code)?(?:\s+(?:for|of|with|from|that\s+says|containing|to))?", RegexOptions.IgnoreCase)] private static partial Regex Words();
    [GeneratedRegex(@"\bwi-?fi\b.*?\b(?:network|ssid|name)\s*[:=]?\s*(?<ssid>""[^""]+""|\S+).*?\b(?:password|pass|key)\s*[:=]?\s*(?<pw>""[^""]+""|\S+)", RegexOptions.IgnoreCase)] private static partial Regex Wifi();

    public override double Match(string question)
    {
        if (question.Length > 3000 || !Words().IsMatch(question)) return 0;
        if (Regex.IsMatch(question, @"^\s*(?:what|how|why|explain|who|when)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(question, @"\b(?:make|create|generate)\b", RegexOptions.IgnoreCase)) return 0;
        return Payload.Extract(question, Words()) is { Length: > 0 } ? 0.95 : 0;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var text = Payload.Extract(question, Words());
        if (text is null) return Task.FromResult<ToolOutput?>(null);
        text = text.Trim();
        string label = text;
        var w = Wifi().Match(question);
        if (w.Success)
        {
            string Esc(string v) => Regex.Replace(v.Trim('"'), @"([\\;,:""])", @"\$1");
            var sec = Regex.IsMatch(question, @"\bwep\b", RegexOptions.IgnoreCase) ? "WEP" : "WPA";
            text = $"WIFI:T:{sec};S:{Esc(w.Groups["ssid"].Value)};P:{Esc(w.Groups["pw"].Value)};;";
            label = "Wi-Fi network " + w.Groups["ssid"].Value.Trim('"');
        }
        var png = Make(text, out int modules);
        if (png is null) return Task.FromResult<ToolOutput?>(Instant("QR code", "That's too long for a QR code (about 2,900 characters at most)."));
        var md = $"QR code for: {ToolText.Cell(label.Length > 200 ? label[..200] + "…" : label)}\n\n{modules}×{modules} modules · error correction M";
        return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "QR code", "QR code for: " + ToolText.Clip(label, 300), md, null, Instant: true) { Png = png });
    }

    /// <summary>A PNG of the QR code (null when the text doesn't fit).</summary>
    public static byte[]? Make(string text, out int modules, int scale = 8)
    {
        modules = 0;
        try
        {
            var hints = new Dictionary<ZXing.EncodeHintType, object> { [ZXing.EncodeHintType.CHARACTER_SET] = "UTF-8", [ZXing.EncodeHintType.ERROR_CORRECTION] = ZXing.QrCode.Internal.ErrorCorrectionLevel.M };
            var code = ZXing.QrCode.Internal.Encoder.encode(text, ZXing.QrCode.Internal.ErrorCorrectionLevel.M, hints);
            var matrix = code.Matrix;
            int n = matrix.Width;
            var cells = new bool[n, n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    cells[y, x] = matrix[x, y] == 1;
            modules = n;
            int s = Math.Clamp(480 / (n + 8), 3, scale * 2);
            return Png.FromModules(cells, s);
        }
        catch (ZXing.WriterException) { return null; }
    }
}

// ==================================================================================================== colours

public sealed partial class ColorTool : AITool
{
    public override string Key => "color";
    public override string Name => "Colour converter";
    public override string Category => "Developer";
    public override string Description => "Converts colours between hex, RGB, HSL, HSV and CMYK, with a swatch and contrast against black and white.";
    public override string Example => "#ff8800 to rgb";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "colour " + input;
    public override string Busy => "Converting the colour…";

    [GeneratedRegex(@"(?<![\w&])#(?<hex>[0-9a-f]{6}|[0-9a-f]{3}|[0-9a-f]{8})\b", RegexOptions.IgnoreCase)] private static partial Regex Hex();
    [GeneratedRegex(@"\brgba?\s*\(\s*(?<r>\d{1,3})\s*,\s*(?<g>\d{1,3})\s*,\s*(?<b>\d{1,3})\s*(?:,\s*[\d.]+\s*)?\)", RegexOptions.IgnoreCase)] private static partial Regex Rgb();
    [GeneratedRegex(@"\bhsla?\s*\(\s*(?<h>\d{1,3}(?:\.\d+)?)\s*,\s*(?<s>\d{1,3}(?:\.\d+)?)%?\s*,\s*(?<l>\d{1,3}(?:\.\d+)?)%?\s*(?:,\s*[\d.]+\s*)?\)", RegexOptions.IgnoreCase)] private static partial Regex Hsl();
    [GeneratedRegex(@"\b(?:colou?r|rgb|hsl|hsv|cmyk|hex|convert|shade|contrast|what\s+is)\b", RegexOptions.IgnoreCase)] private static partial Regex Words();

    public override double Match(string question)
    {
        if (question.Length > 200) return 0;
        bool any = Hex().IsMatch(question) || Rgb().IsMatch(question) || Hsl().IsMatch(question);
        if (!any) return 0;
        if (Words().IsMatch(question)) return 0.93;
        return Regex.IsMatch(question.Trim(), @"^(?:#[0-9a-f]{3,8}|rgba?\(.+\)|hsla?\(.+\))\??$", RegexOptions.IgnoreCase) ? 0.9 : 0;
    }

    public static (byte R, byte G, byte B)? Parse(string q)
    {
        var h = Hex().Match(q);
        if (h.Success)
        {
            var x = h.Groups["hex"].Value;
            if (x.Length == 3) x = string.Concat(x.Select(c => $"{c}{c}"));
            return (Convert.ToByte(x[..2], 16), Convert.ToByte(x[2..4], 16), Convert.ToByte(x[4..6], 16));
        }
        var r = Rgb().Match(q);
        if (r.Success) return (Clamp(r.Groups["r"].Value), Clamp(r.Groups["g"].Value), Clamp(r.Groups["b"].Value));
        var l = Hsl().Match(q);
        if (l.Success)
        {
            double hh = double.Parse(l.Groups["h"].Value, CultureInfo.InvariantCulture) % 360, s = Math.Min(100, double.Parse(l.Groups["s"].Value, CultureInfo.InvariantCulture)) / 100, ll = Math.Min(100, double.Parse(l.Groups["l"].Value, CultureInfo.InvariantCulture)) / 100;
            double c = (1 - Math.Abs(2 * ll - 1)) * s, xx = c * (1 - Math.Abs(hh / 60 % 2 - 1)), m = ll - c / 2;
            var (r1, g1, b1) = hh switch { < 60 => (c, xx, 0.0), < 120 => (xx, c, 0.0), < 180 => (0.0, c, xx), < 240 => (0.0, xx, c), < 300 => (xx, 0.0, c), _ => (c, 0.0, xx) };
            return ((byte)Math.Round((r1 + m) * 255), (byte)Math.Round((g1 + m) * 255), (byte)Math.Round((b1 + m) * 255));
        }
        return null;
    }

    static byte Clamp(string v) => (byte)Math.Clamp(int.Parse(v, CultureInfo.InvariantCulture), 0, 255);

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (Parse(question) is not { } c) return Task.FromResult<ToolOutput?>(null);
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * ((g - b) / d % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        double l = (max + min) / 2, sl = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1)), sv = max == 0 ? 0 : d / max;
        double k = 1 - max;
        string cmyk = k >= 1 ? "0%, 0%, 0%, 100%" : $"{(1 - r - k) / (1 - k) * 100:0}%, {(1 - g - k) / (1 - k) * 100:0}%, {(1 - b - k) / (1 - k) * 100:0}%, {k * 100:0}%";
        double Lin(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        double lum = 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
        double onWhite = 1.05 / (lum + 0.05), onBlack = (lum + 0.05) / 0.05;
        var hex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        var rows = new List<(string, string)>
        {
            ("Hex", hex), ("RGB", $"rgb({c.R}, {c.G}, {c.B})"), ("HSL", $"hsl({h:0}, {sl * 100:0}%, {l * 100:0}%)"), ("HSV", $"hsv({h:0}, {sv * 100:0}%, {max * 100:0}%)"),
            ("CMYK", cmyk), ("Contrast with white", $"{onWhite:0.00}:1"), ("Contrast with black", $"{onBlack:0.00}:1"),
            ("Readable text", onWhite >= onBlack ? "white" : "black"),
        };
        var md = $"**{hex}**\n\n" + ToolText.Table(rows, "Format", "Value");
        return Task.FromResult<ToolOutput?>(new ToolOutput(Key, "Colour " + hex, ToolText.Lines(rows), md, null, Instant: true) { Png = Png.Swatch(c.R, c.G, c.B) });
    }
}
