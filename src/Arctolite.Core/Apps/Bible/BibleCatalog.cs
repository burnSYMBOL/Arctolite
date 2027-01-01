using System.Security.Cryptography;

namespace Arctolite.Core.Apps.Bible;

/// <summary>
/// A downloadable translation: where it comes from (a pinned commit or archived snapshot, so the file never changes)
/// and its SHA-256. <see cref="ZipEntry"/> names the file to read when the download is a zip.
/// </summary>
public sealed record BibleTranslation(
    string Id, string Abbreviation, string Name, string Language, string LanguageName, BibleFormat Format,
    string Url, string Sha256, long Bytes, string License, bool RedLetters, string About, string? ZipEntry = null, bool Imported = false);

/// <summary>
/// The translations Arctolite Bible offers: public-domain and openly licensed texts only, each downloaded the first
/// time it's used, checked against its SHA-256, then turned into the app's own SQLite file. Nothing large is bundled.
/// Sources, all pinned so a file can never change under the app:
///  • seven1m/open-bibles (public-domain and freely licensed Bibles in OSIS, USFX and Zefania XML) at a fixed commit;
///  • scrollmapper/bible_databases (CrossWire modules as JSON) at a fixed commit, for the older English texts;
///  • eBible.org's USFX packages as archived by the Internet Archive (an immutable snapshot), for texts found
///    nowhere else complete: Louis Segond 1910 and the Literal Standard Version.
/// Copyrighted translations (NKJV, NIV, ESV, NLT, NASB, CSB…) are never downloaded: see <see cref="BibleElsewhere"/>.
/// </summary>
public static class BibleCatalog
{
    /// <summary>The open-bibles commit the files are pinned to (2026-11-27).</summary>
    public const string Commit = "3c3298f0e12b14f279c3080851e07745d8403d0a";
    const string Base = "https://raw.githubusercontent.com/seven1m/open-bibles/" + Commit + "/";
    const string OpenBibles = Base;
    /// <summary>The scrollmapper/bible_databases commit (2026-10-24).</summary>
    public const string ScrollmapperCommit = "59b18c5af5845728c275d5b7178ad0d024172b1f";
    const string Scrollmapper = "https://raw.githubusercontent.com/scrollmapper/bible_databases/" + ScrollmapperCommit + "/formats/json/";

    /// <summary>The hosts downloads may come from.</summary>
    public static readonly IReadOnlyList<string> Sources = new[]
    {
        "https://raw.githubusercontent.com/seven1m/open-bibles/" + Commit + "/",
        Scrollmapper,
        "https://web.archive.org/web/",
    };

    public static IReadOnlyList<BibleTranslation> All { get; } = new BibleTranslation[]
    {
        new("kjv", "KJV", "King James Version", "en", "English", BibleFormat.Osis, Base + "eng-kjv.osis.xml",
            "eeeae647fc28360ce47f9c0d5cc3b397b7fdd9913fe53dc9f44eb6deee50e253", 10096487,
            "Public domain (outside the United Kingdom, where the Crown's letters patent apply)", true,
            "The Authorized Version of 1611 in the standard 1769 Oxford text. Words of Jesus marked."),
        new("web", "WEB", "World English Bible", "en", "English", BibleFormat.Usfx, Base + "eng-web.usfx.xml",
            "5ffa2626f170a109a4a96afc90775c06f0821cb4ba81ed34e63663e085708d68", 6210746,
            "Public domain (\"World English Bible\" is a trademark of eBible.org)", true,
            "A modern update of the American Standard Version, dedicated to the public domain. Words of Jesus marked."),
        new("bsb", "BSB", "Berean Standard Bible", "en", "English", BibleFormat.Usfx, Base + "eng-bsb.usfx.xml",
            "7bf75004ecbc8901f179bd36078cf48fa4eb34cb2894791342ac840bcbf586fb", 17599832,
            "Public domain (dedicated by the Berean Bible translators in April 2023)", false,
            "A clear, modern translation from the original languages, completed in 2022."),
        new("asv", "ASV", "American Standard Version", "en", "English", BibleFormat.Zefania, Base + "eng-asv.zefania.xml",
            "ef20ebf6b56bf1e3dfab949af55e83ff5887565ed24aeecd51da7a45210914bf", 5239191,
            "Public domain", false,
            "The 1901 American revision of the King James Version, known for its literal accuracy."),
        new("rv1909", "RV1909", "Reina-Valera 1909", "es", "Español", BibleFormat.Usfx, Base + "spa-rv1909.usfx.xml",
            "b59592def67de45f223da447ea376627e586c6568531171019084117df503151", 11293720,
            "Dominio público", false,
            "La revisión de 1909 de la traducción de Casiodoro de Reina y Cipriano de Valera."),
        new("luther1912", "LUT1912", "Lutherbibel 1912", "de", "Deutsch", BibleFormat.Osis, Base + "deu-luther1912.osis.xml",
            "5df33f4bf3e086b6490b467cf8ddbf4cf95126b2826efaddf17b223ddd07f92b", 5461565,
            "Gemeinfrei (public domain)", false,
            "Martin Luthers Übersetzung in der revidierten Fassung von 1912."),
        new("arc1911", "ARC1911", "Almeida Revista e Corrigida (1911)", "pt", "Português", BibleFormat.Usfx, Base + "por-arc1911.usfx.xml",
            "5b0aa2ed605a467e24c09855d46652478f537d31cbcf3fbae0db29c7f91af02e", 7120909,
            "Domínio público (texto de 1911)", false,
            "A tradução de João Ferreira de Almeida na edição de Lisboa de 1911 (ortografia da época)."),
        new("bbe", "BBE", "Bible in Basic English", "en", "English", BibleFormat.Usfx, OpenBibles + "eng-bbe.usfx.xml",
            "b1f080b2f1093a5ee42d956f1a8eea9ff4808ea25a171c4dfc36f77f633d9884", 4_718_009,
            "Public domain", false,
            "S. H. Hooke's 1949/1964 translation using a vocabulary of about 1,000 everyday words."),
        new("darby", "DARBY", "Darby Bible", "en", "English", BibleFormat.Zefania, OpenBibles + "eng-darby.zefania.xml",
            "0f5f19ce9858044bdb978f1f5536a1174442da397a2df3100c5c212fddb0a69a", 5_181_786,
            "Public domain", false,
            "John Nelson Darby's literal translation (1890)."),
        new("dra", "DRA", "Douay-Rheims (1899)", "en", "English", BibleFormat.Usfx, OpenBibles + "eng-dra.usfx.xml",
            "b53242245df1cefe7b1d91afadfbce7692157ffc6f531186ee1b65c1ad17718c", 16_730_831,
            "Public domain", false,
            "The Catholic Douay-Rheims Bible in Challoner's revision (1899 American edition). The deuterocanonical books aren't shown yet."),
        new("webbe", "WEBBE", "World English Bible, British Edition", "en", "English (UK)", BibleFormat.Usfx, OpenBibles + "eng-gb-webbe.usfx.xml",
            "f12734398614d77d8a124332c23250c1bee89ba79c1425add523b0e17675457e", 18_723_593,
            "Public domain (\"World English Bible\" is a trademark of eBible.org)", true,
            "The World English Bible with British spelling and \"God\" instead of \"Yahweh\". Words of Jesus marked."),
        new("lsv", "LSV", "Literal Standard Version", "en", "English", BibleFormat.Usfx, "https://web.archive.org/web/20250729061641id_/http://ebible.org/Scriptures/englsv_usfx.zip",
            "535558a8595d659fe0108265427aaae0eda3941d277c7ae3bf5c39181fd36e77", 2_804_037,
            "CC BY-SA 4.0, © 2020 Covenant Press (creativecommons.org/licenses/by-sa/4.0)", false,
            "A modern, very literal translation (2020) from the Masoretic and Textus Receptus texts.", ZipEntry: "englsv_usfx.xml"),
        new("ylt", "YLT", "Young's Literal Translation", "en", "English", BibleFormat.Json, Scrollmapper + "YLT.json",
            "d55ef42dae715c4fc5d00049011b818a42a99e0ff419f5f08bc37cea0b4f12e3", 8_382_339,
            "Public domain", false,
            "Robert Young's word-for-word translation (1898), keeping the tenses of the original languages."),
        new("webster", "WBT", "Webster Bible", "en", "English", BibleFormat.Json, Scrollmapper + "Webster.json",
            "21d32fca7a463385a5049aca0894318fd60396211be72fd8e8ee9ed76bd6355e", 8_404_587,
            "Public domain", false,
            "Noah Webster's 1833 revision of the King James Version, updating archaic words."),
        new("geneva", "GNV", "Geneva Bible (1599)", "en", "English", BibleFormat.Json, Scrollmapper + "Geneva1599.json",
            "7a9bb411247d382e6737a95fcdca3087c29da396e55e126d3e36d18c53ab1e6d", 8_435_092,
            "Public domain", false,
            "The Bible of Shakespeare and the Pilgrims, in its original spelling."),
        new("rotherham", "EBR", "Rotherham Emphasized Bible", "en", "English", BibleFormat.Json, Scrollmapper + "Rotherham.json",
            "edbb422901c243c5d2d6f798cb1caf6df992df7bd562c10e8afc8124ef574960", 8_646_314,
            "Public domain", false,
            "Joseph Bryant Rotherham's literal translation (1902) marking emphasis in the original languages."),
        new("nheb", "NHEB", "New Heart English Bible", "en", "English", BibleFormat.Json, Scrollmapper + "NHEB.json",
            "45c42baa7053244f244aed3fe89214dc10c13c70ffec6338b8d2d01087c7f6d4", 8_292_020,
            "Public domain (dedicated by its editors)", false,
            "A modern-English update of the World English Bible, dedicated to the public domain."),
        new("jps1917", "JPS", "JPS Tanakh (1917)", "en", "English", BibleFormat.Json, Scrollmapper + "JPS.json",
            "cb698cfbf2e97843dd4357b725c96ac6e9b2f3f23c5e3e3f6a3cdb5912ca183a", 6_374_024,
            "Public domain", false,
            "The Jewish Publication Society's 1917 translation of the Hebrew Bible (Old Testament only)."),
        new("tyndale", "TYN", "Tyndale New Testament", "en", "English", BibleFormat.Json, Scrollmapper + "Tyndale.json",
            "5c63aa4ff1634d24fc26d6037957ec2a066975aaa55485f5b834a85c9c7e7a63", 5_220_587,
            "Public domain", false,
            "William Tyndale's New Testament (1525/1534), the first printed in English, in its original spelling (New Testament only)."),
        new("noyes", "NOY", "Noyes Translation", "en", "English", BibleFormat.Json, Scrollmapper + "Noyes.json",
            "870176b5aae14a64f25a9c6649ebad894929f62ea642cbaa544fcb5864c0ed6b", 6_481_650,
            "Public domain", false,
            "George R. Noyes's 1869 translation (New Testament and parts of the Old Testament)."),
        new("twenty", "TCNT", "Twentieth Century New Testament", "en", "English", BibleFormat.Json, Scrollmapper + "Twenty.json",
            "db7507bb8b4fc4408d79b370e048a3af599b1c82b016e687c1855682f30144c4", 5_297_760,
            "Public domain", false,
            "An early modern-English New Testament (1904) (New Testament only)."),
        new("oeb-us", "OEB", "Open English Bible (US)", "en", "English (US)", BibleFormat.Osis, OpenBibles + "eng-us-oeb.osis.xml",
            "a3f61aababbf4c4fcefc9324e5a86f94e3367965bb4074c290826bfda5f10646", 2_750_152,
            "Public domain", true,
            "A modern translation in progress, free of copyright (New Testament and some Old Testament books). Words of Jesus marked."),
        new("oeb-cw", "OEB-CW", "Open English Bible (Commonwealth)", "en", "English (UK)", BibleFormat.Osis, OpenBibles + "eng-gb-oeb.osis.xml",
            "0f6dad9aea49b400b6c7a4c34f6a2e972ca8e2defe580a234a1cdb7e60a8db59", 2_750_474,
            "Public domain", true,
            "The Open English Bible with Commonwealth spelling (New Testament and some Old Testament books). Words of Jesus marked."),
        new("lsg", "LSG", "Louis Segond (1910)", "fr", "Français", BibleFormat.Usfx, "https://web.archive.org/web/20260810005217id_/https://ebible.org/Scriptures/fraLSG_usfx.zip",
            "ae52c29fe5779125888a787d399cadb24e227ee2d35d2c81f5274422ce216f0d", 3_464_854,
            "Domaine public", false,
            "La traduction de Louis Segond dans sa révision de 1910.", ZipEntry: "fraLSG_usfx.xml"),
        new("elb1905", "ELB1905", "Elberfelder Bibel (1905)", "de", "Deutsch", BibleFormat.Json, Scrollmapper + "GerElb1905.json",
            "c3bc2115750db82fb7c9ab650fcd05e22251d29fbb1c7870db6e81c6a1b54557", 8_582_023,
            "Gemeinfrei (public domain)", false,
            "Die unrevidierte Elberfelder Übersetzung von 1905, sehr wörtlich."),
        new("riveduta", "RIV", "Riveduta (Luzzi, 1924)", "it", "Italiano", BibleFormat.Osis, OpenBibles + "ita-riveduta.osis.xml",
            "bdf01bc8e3d7b6a14b4f013e070a2b42e3689ba1febf1bce236290965e08472e", 5_502_451,
            "Pubblico dominio", false,
            "La revisione di Giovanni Luzzi della Bibbia di Diodati."),
        new("svv", "SV", "Statenvertaling (1637)", "nl", "Nederlands", BibleFormat.Zefania, OpenBibles + "dut-statenvertaling.zefania.xml",
            "d2d2359a88179e308103b9cfca8b9cce101fcc321747700baa494672a562e752", 5_400_354,
            "Publiek domein", false,
            "De Statenvertaling, de klassieke Nederlandse vertaling van 1637."),
        new("synodal", "RST", "Синодальный перевод", "ru", "Русский", BibleFormat.Zefania, OpenBibles + "rus-synodal.zefania.xml",
            "5ccd097980d85790d36525859cc9092ba7a31671dcdd46e4fa659f1d7fa57769", 7_154_535,
            "Общественное достояние (public domain)", false,
            "Синодальный перевод Библии (1876)."),
        new("cuv-hans", "CUVS", "和合本（简体）", "zh-Hans", "中文（简体）", BibleFormat.Usfx, OpenBibles + "chi-cuv-simp.usfx.xml",
            "bea9f6e4fd35b70a67e3978ce8b9dc0ad853078e67472653cf1b34f357ae3abf", 3_951_372,
            "公有领域 (public domain)", false,
            "《和合本》圣经（1919），简体字。"),
        new("cuv-hant", "CUV", "和合本（繁體）", "zh-Hant", "中文（繁體）", BibleFormat.Usfx, OpenBibles + "chi-cuv.usfx.xml",
            "049e36ec3ee1b5c9bc2c8bfd2ca07f9f1f30398838f692d12ea38a092d41fe4b", 3_951_359,
            "公有領域 (public domain)", false,
            "《和合本》聖經（1919），繁體字。"),
        new("krv", "KRV", "개역한글", "ko", "한국어", BibleFormat.Osis, OpenBibles + "kor-korean.osis.xml",
            "fa55e0dcd7ee1dd3cced563b1e3108c01c6bd774f095a3e773996c4b0a2e7f24", 5_789_781,
            "Public domain", false,
            "Korean Revised Version (1952/1961)."),
        new("kougo", "KOUGO", "口語訳", "ja", "日本語", BibleFormat.Osis, OpenBibles + "jpn-kougo.osis.xml",
            "6930015f5d0faf49f3038a7e2f482aeb45939510b6acb8a8fb1945640c1d91b6", 13_192_436,
            "Public domain", false,
            "The Japanese Colloquial (Kougo) Bible."),
        new("vulgate", "VULG", "Vulgata Clementina", "la", "Latina", BibleFormat.Usfx, OpenBibles + "lat-clementine.usfx.xml",
            "5da5f3c07fa6896d4a2b45f5f309c3ece43e554fd059b31b8ae3688bbd182baf", 4_652_377,
            "Public domain", false,
            "The Clementine Vulgate (1592), the Latin Bible of the Western church. The deuterocanonical books aren't shown yet."),
        new("gdanska", "BG", "Biblia Gdańska", "pl", "Polski", BibleFormat.Osis, OpenBibles + "pol-gdanska.osis.xml",
            "d1d44b3c1dec732897c7043865530958f60f04f471e147bbe0525981c301b9ae", 5_378_347,
            "Domena publiczna", false,
            "Biblia Gdańska (1632), klasyczny polski przekład protestancki."),
        new("bkr", "BKR", "Bible kralická", "cs", "Čeština", BibleFormat.Zefania, OpenBibles + "cze-bkr.zefania.xml",
            "4fc19dc75313994860662ac142690ba7ab84a279db3815182e77d374baaa4cbd", 4_932_880,
            "Volné dílo (public domain)", false,
            "Bible kralická (1613), klasický český překlad."),
        new("karoli", "KAR", "Károli Biblia", "hu", "Magyar", BibleFormat.Osis, OpenBibles + "hun-karoli.osis.xml",
            "cea09aa7b802e31970bf08316d028926712a88b8a4d4a2db58668cfea1bba8f8", 5_593_447,
            "Közkincs (public domain)", false,
            "Károli Gáspár fordítása (1590, revideált szöveg)."),
        new("rccv", "RCCV", "Cornilescu Corectată", "ro", "Română", BibleFormat.Usfx, OpenBibles + "ron-rccv.usfx.xml",
            "c0da17b46dcfc4aaa55bebf752fece646e381824a71675e6784bdc5acc3ab507", 4_697_599,
            "Domeniu public", true,
            "Traducerea Dumitru Cornilescu, ediția corectată. Cuvintele lui Isus marcate."),
        new("fin1776", "FIN1776", "Biblia (1776)", "fi", "Suomi", BibleFormat.Osis, OpenBibles + "fin-biblia.osis.xml",
            "3a06d6c20f1905f8a1878b47eadff374e387af903276c5dab3275a543c796e59", 5_620_646,
            "Public domain", false,
            "Vuoden 1776 suomalainen raamatunkäännös."),
        new("swe1917", "SVE", "Bibeln (svenska)", "sv", "Svenska", BibleFormat.Osis, OpenBibles + "swe-swedish.osis.xml",
            "da4c8240231e0443966a2c8390416bf9eddaf80d7fd292367a87ccbf544baf29", 5_640_830,
            "Public domain", false,
            "En äldre svensk bibelöversättning utan upphovsrätt."),
        new("dan1931", "DA1931", "Bibelen (1931/1907)", "da", "Dansk", BibleFormat.Osis, OpenBibles + "dan-danish.osis.xml",
            "8f2a5a9faeafddc747953323b7e9076c951bc0499e7bc456f9187106ff60eaef", 5_086_123,
            "Public domain", false,
            "Den danske autoriserede oversættelse (GT 1931, NT 1907)."),
        new("nor", "NOR", "Bibelen (norsk)", "no", "Norsk", BibleFormat.Osis, OpenBibles + "nor-norwegian.osis.xml",
            "f35abe991f70c91bfc2da66df78b8cbfdc990e8340a0d3db5c0668ea5db839b5", 5_191_788,
            "Public domain", false,
            "En eldre norsk bibeloversettelse uten opphavsrett."),
        new("cadman", "VI1934", "Kinh Thánh (1934)", "vi", "Tiếng Việt", BibleFormat.Osis, OpenBibles + "vie-cadman.osis.xml",
            "7a14552575739ad031bf0038236761462b68542676246ecabf6794aa032f0853", 6_500_011,
            "Public domain", false,
            "Bản dịch Kinh Thánh truyền thống (Cadman, 1934)."),
        new("tagalog", "ADB", "Ang Dating Biblia", "tl", "Tagalog", BibleFormat.Osis, OpenBibles + "tgl-tagalog.osis.xml",
            "c7567b9c234392d3538a889775412335e0ff5b04c18ebd237722eb6ffe37709d", 6_258_591,
            "Public domain", false,
            "Ang Dating Biblia (1905)."),
        new("swahili", "SWA", "Biblia (Kiswahili)", "sw", "Kiswahili", BibleFormat.Osis, OpenBibles + "swa-swahili.osis.xml",
            "74b6c8ab321b8d82c4fff1869f6eb21fa3fc622d1126398769b282805eb92e15", 1_286_268,
            "Public domain", false,
            "A Swahili Bible without copyright (not every book is included)."),
    };

    /// <summary>A translation by id: one of the downloadable ones, or one the user imported (<see cref="BibleUserTranslations"/>).</summary>
    public static BibleTranslation? Get(string id) => All.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? BibleUserTranslations.Get(id);

    /// <summary>The translation file's name in the app's folder ("kjv.bible.db").</summary>
    public static string FileName(BibleTranslation t) => t.Id + ".bible.db";

    /// <summary>Lower-case hex SHA-256 of a file.</summary>
    public static string Sha256Of(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }
}

/// <summary>The download failed or the file didn't match its pinned SHA-256.</summary>
public sealed class BibleDownloadException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Downloads, checks and imports a translation (no UI; the app shows progress).</summary>
public static class BibleDownloader
{
    /// <summary>
    /// Makes <paramref name="folder"/>/&lt;id&gt;.bible.db: downloads the XML to a temporary file while hashing it,
    /// refuses it unless the SHA-256 matches, converts it, and swaps the finished file in. Progress goes 0 → 0.8
    /// while downloading and to 1 while converting. Returns the file's path.
    /// </summary>
    public static async Task<string> InstallAsync(HttpClient http, BibleTranslation t, string folder, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, BibleCatalog.FileName(t));
        var xml = Path.Combine(folder, t.Id + ".download");
        var tmpDb = target + ".tmp";
        try
        {
            using (var resp = await http.GetAsync(t.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode) throw new BibleDownloadException($"The download failed ({(int)resp.StatusCode} {resp.ReasonPhrase}).");
                long total = resp.Content.Headers.ContentLength ?? t.Bytes;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(xml);
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    sha.AppendData(buf, 0, n);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    // The file is pinned to a known size: a server sending far more isn't sending it (don't fill the disk).
                    if (t.Bytes > 0 && done > t.Bytes * 2 + (1 << 20))
                        throw new BibleDownloadException($"The downloaded {t.Abbreviation} file is much bigger than expected, so it wasn't used.");
                    progress?.Report(0.8 * Math.Min(1, done / (double)Math.Max(1, total)));
                }
                var hash = Convert.ToHexStringLower(sha.GetHashAndReset());
                if (!hash.Equals(t.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new BibleDownloadException($"The downloaded {t.Abbreviation} file isn't the expected one (SHA-256 {hash[..12]}…), so it wasn't used.");
            }
            if (t.ZipEntry is { } entry) await Task.Run(() => Unzip(xml, entry, t), ct).ConfigureAwait(false);
            await Task.Run(() => Import(xml, t, tmpDb), ct).ConfigureAwait(false);
            File.Move(tmpDb, target, true);
            progress?.Report(1);
            return target;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException && ex is not BibleDownloadException)
        {
            throw new BibleDownloadException("Couldn't download the Bible text: " + ex.Message, ex);
        }
        finally
        {
            TryDelete(xml);
            TryDelete(tmpDb);
        }
    }

    /// <summary>Keep the translators' footnotes of what's downloaded (an app that shows them turns this on).</summary>
    public static bool KeepNotes { get; set; }

    /// <summary>Converts a downloaded XML file into a translation database (also used by the tests on small samples).</summary>
    public static int Import(string xmlPath, BibleTranslation t, string dbPath)
    {
        List<ImportedVerse> verses;
        using (var f = File.OpenRead(xmlPath)) verses = BibleImport.Read(f, t.Format, KeepNotes).ToList();
        if (verses.Count < 100) throw new BibleDownloadException($"The {t.Abbreviation} file had no readable verses.");
        BibleText.Create(dbPath, verses, new Dictionary<string, string>
        {
            ["id"] = t.Id, ["name"] = t.Name, ["abbreviation"] = t.Abbreviation, ["language"] = t.Language,
            ["license"] = t.License, ["source"] = t.Url, ["sha256"] = t.Sha256, ["imported"] = DateTime.UtcNow.ToString("O"), ["schema"] = "1",
        });
        return verses.Count;
    }

    /// <summary>Replaces a downloaded (and already hash-checked) zip with the one entry that holds the text.</summary>
    static void Unzip(string path, string entry, BibleTranslation t)
    {
        var tmp = path + ".xml";
        using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
        {
            var e = zip.Entries.FirstOrDefault(x => x.FullName.Equals(entry, StringComparison.OrdinalIgnoreCase))
                ?? throw new BibleDownloadException($"The {t.Abbreviation} package doesn't contain {entry}.");
            using var src = e.Open();
            using var dst = File.Create(tmp);
            src.CopyTo(dst);
        }
        File.Move(tmp, path, true);
    }

    static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
}
