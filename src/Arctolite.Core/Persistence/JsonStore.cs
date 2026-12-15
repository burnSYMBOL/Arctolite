using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Persistence;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
}

/// <summary>Outcome of a load, so the UI can tell the user when it had to recover.</summary>
public enum LoadOutcome { Loaded, Missing, RecoveredFromBackup, ResetToDefaults }

/// <summary>
/// Crash-safe JSON file storage.
/// Writes go to a temp file that is flushed to disk and then atomically swapped in with File.Replace,
/// which also keeps the previous valid file as "*.bak". Loads fall back to the backup, and if both are
/// unreadable the broken file is set aside as "*.corrupt-{timestamp}" and defaults are used.
/// </summary>
public sealed class JsonStore<T> where T : class, new()
{
    readonly Func<JsonNode, JsonNode>? _migrate;
    readonly object _gate = new();

    public string Path { get; }
    public string BackupPath => Path + ".bak";

    public JsonStore(string path, Func<JsonNode, JsonNode>? migrate = null)
    {
        Path = path;
        _migrate = migrate;
    }

    public (T Value, LoadOutcome Outcome) Load()
    {
        lock (_gate)
        {
            if (!File.Exists(Path) && !File.Exists(BackupPath)) return (new T(), LoadOutcome.Missing);
            if (TryRead(Path, out var v)) return (v!, LoadOutcome.Loaded);
            if (TryRead(BackupPath, out var b))
            {
                SetAside(Path);
                return (b!, LoadOutcome.RecoveredFromBackup);
            }
            SetAside(Path);
            return (new T(), LoadOutcome.ResetToDefaults);
        }
    }

    bool TryRead(string file, out T? value)
    {
        value = null;
        try
        {
            if (!File.Exists(file)) return false;
            var text = File.ReadAllText(file);
            if (string.IsNullOrWhiteSpace(text)) return false;
            var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (node is null) return false;
            if (_migrate is not null) node = _migrate(node);
            value = node.Deserialize<T>(Json.Options);
            return value is not null;
        }
        catch
        {
            return false;
        }
    }

    static void SetAside(string file)
    {
        try
        {
            if (File.Exists(file))
                File.Move(file, file + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: true);
        }
        catch { /* best effort */ }
    }

    public void Save(T value) => WriteText(Json.Serialize(value));

    /// <summary>Atomic write: temp file + flush-to-disk + replace (previous file becomes the backup).</summary>
    public void WriteText(string text)
    {
        lock (_gate)
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = Path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var sw = new StreamWriter(fs))
            {
                sw.Write(text);
                sw.Flush();
                fs.Flush(true);
            }
            if (File.Exists(Path))
            {
                try { File.Replace(tmp, Path, BackupPath, ignoreMetadataErrors: true); }
                catch (PlatformNotSupportedException) { File.Copy(Path, BackupPath, true); File.Move(tmp, Path, true); }
            }
            else
            {
                File.Move(tmp, Path, true);
            }
        }
    }
}
