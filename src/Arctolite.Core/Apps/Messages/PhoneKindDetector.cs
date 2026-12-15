using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Messages;

/// <summary>
/// Tells an Android phone from an iPhone. Phone Link doesn't document this, so several clues are weighed, strongest
/// first: Android texts (SMS/MMS) in phone.db; Phone Link's device metadata (a JSON file such as DeviceMetadataStorage.json,
/// with an OS or platform field); the phone's name ("Anna's iPhone"); and table names in its databases.
/// </summary>
public static class PhoneKindDetector
{
    static readonly Regex IosWord = new(@"\b(ios|iphone\d*|ipad\d*|ipados|apple)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex AndroidWord = new(@"\b(android|samsung|pixel|galaxy|oneplus|xiaomi|motorola|oppo|vivo|huawei|honor|sony|nokia)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex OsKey = new(@"^(os|ostype|osname|osfamily|operatingsystem|platform|platformtype|deviceos|deviceostype|deviceplatform|devicetype|devicekind|devicefamily|phonetype|phoneplatform|manufacturer|make|devicemanufacturer|model|modelname|devicemodel)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A word in a value: "iOS 18.1" → iPhone, "Android 15" → Android.</summary>
    public static PhoneKind FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return PhoneKind.Unknown;
        bool ios = IosWord.IsMatch(text), android = AndroidWord.IsMatch(text);
        return ios == android ? PhoneKind.Unknown : ios ? PhoneKind.IPhone : PhoneKind.Android;
    }

    /// <summary>The phone's name: only "iPhone" is a reliable clue (Android names are anything).</summary>
    public static PhoneKind FromName(string? name) =>
        name is not null && Regex.IsMatch(name, @"\biphone\b|\bipad\b", RegexOptions.IgnoreCase) ? PhoneKind.IPhone : PhoneKind.Unknown;

    /// <summary>
    /// Phone Link's device metadata (JSON). With <paramref name="deviceId"/>, the object that mentions that device is
    /// looked at first (several phones can be in one file). OS-like fields decide; otherwise any value that says
    /// iOS/iPhone or Android. Text that isn't JSON is searched for those words.
    /// </summary>
    public static PhoneKind FromMetadata(string? text, string? deviceId = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return PhoneKind.Unknown;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException) { return FromText(text); }
        using (doc)
        {
            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                var mine = new List<JsonElement>();
                FindDeviceObjects(doc.RootElement, deviceId!, mine);
                foreach (var o in mine)
                    if (Judge(o) is var k and not PhoneKind.Unknown) return k;
                if (mine.Count > 0) return PhoneKind.Unknown;
            }
            return Judge(doc.RootElement);
        }
    }

    /// <summary>Objects that belong to the device: a property named after its id, or an object with a value equal to it.</summary>
    static void FindDeviceObjects(JsonElement e, string id, List<JsonElement> found)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            bool mentions = false;
            foreach (var p in e.EnumerateObject())
            {
                if (p.Name.Equals(id, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Object) found.Add(p.Value);
                if (p.Value.ValueKind == JsonValueKind.String && string.Equals(p.Value.GetString(), id, StringComparison.OrdinalIgnoreCase)) mentions = true;
            }
            if (mentions) found.Add(e);
            foreach (var p in e.EnumerateObject()) FindDeviceObjects(p.Value, id, found);
        }
        else if (e.ValueKind == JsonValueKind.Array)
            foreach (var x in e.EnumerateArray()) FindDeviceObjects(x, id, found);
    }

    static PhoneKind Judge(JsonElement e)
    {
        // OS-like fields first.
        var byKey = new List<PhoneKind>();
        var anyValue = new List<PhoneKind>();
        Walk(e, (key, value) =>
        {
            var k = FromText(value);
            if (k == PhoneKind.Unknown) return;
            if (OsKey.IsMatch(key.Replace("_", "").Replace("-", ""))) byKey.Add(k);
            else anyValue.Add(k);
        });
        static PhoneKind Vote(List<PhoneKind> l) =>
            l.Count == 0 ? PhoneKind.Unknown : l.All(x => x == l[0]) ? l[0] : PhoneKind.Unknown;
        var v = Vote(byKey);
        return v != PhoneKind.Unknown ? v : byKey.Count > 0 ? PhoneKind.Unknown : Vote(anyValue);
    }

    static void Walk(JsonElement e, Action<string, string> visit, string key = "")
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) Walk(p.Value, visit, p.Name);
                break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) Walk(x, visit, key);
                break;
            case JsonValueKind.String:
                visit(key, e.GetString() ?? "");
                break;
        }
    }

    /// <summary>Table names that say which kind of phone filled a database (weak: used only when nothing else tells).</summary>
    public static PhoneKind FromTableNames(IEnumerable<string> tables)
    {
        var names = tables.Select(t => t.ToLowerInvariant()).ToList();
        bool ios = names.Any(n => n.Contains("imessage") || n.Contains("ios") || n.Contains("iphone") || n.StartsWith("map_") || n.Contains("bluetooth_message"));
        bool android = names.Any(n => n is "mms" or "mms_part" or "mms_address" or "rcs_chat" or "rcs_message" || n.StartsWith("rcs_"));
        return ios == android ? PhoneKind.Unknown : ios ? PhoneKind.IPhone : PhoneKind.Android;
    }

    /// <summary>
    /// Weighs the clues. <paramref name="androidTexts"/>: phone.db held Android-style texts (only Android phones sync
    /// those). Returns the kind and a short reason for the diagnostics.
    /// </summary>
    public static (PhoneKind Kind, string Reason) Decide(bool androidTexts, PhoneKind metadata, PhoneKind name, PhoneKind tables)
    {
        if (androidTexts) return (PhoneKind.Android, "Android texts in phone.db");
        if (metadata != PhoneKind.Unknown) return (metadata, "Phone Link's device metadata");
        if (name != PhoneKind.Unknown) return (name, "the phone's name");
        if (tables != PhoneKind.Unknown) return (tables, "database table names");
        return (PhoneKind.Unknown, "no clue found");
    }
}
