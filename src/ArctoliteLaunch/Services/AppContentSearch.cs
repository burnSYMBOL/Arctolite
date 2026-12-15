using System.Text.Json;
using Arctolite.Core.Apps.Messages;
using Arctolite.Core.Search.Universal;

namespace Arctolite.Services;

/// <summary>
/// The launcher's universal search: the providers for each Arctolite app's own stored data (where each app keeps
/// it), plus files (the Windows Search index, or a background name scan of the user's folders when the index
/// service is off). Everything is read on worker threads; nothing is written to the apps' files.
/// </summary>
public sealed class AppContentSearch
{
    public UniversalSearch Search { get; }
    /// <summary>The Bible translation file being read (set on the UI thread before each search).</summary>
    public string? BiblePath { get; set; }
    /// <summary>The phone Messages shows (set on the UI thread before each search).</summary>
    public string? MessagesDevice { get; set; }

    public AppContentSearch(bool appSources)
    {
        var providers = new List<ISearchProvider> { new FilesProvider() };
        if (appSources)
        {
            // The apps' data folders (as AppHost.DataDir names them, without creating any for apps never opened).
            string Dir(string key) => Path.Combine(Storage.AppsRoot, ArctoliteApps.Get(key).Pascal);
            providers.Add(new NotesSearchProvider(Path.Combine(Dir("notes"), "Notes"), () => NotesRecent(Path.Combine(Dir("notes"), "settings.json"))));
            providers.Add(new MailSearchProvider(Path.Combine(Dir("mail"), "Cache")));
            providers.Add(new MessagesSearchProvider(MessagesData));
            providers.Add(new CalendarSearchProvider(Path.Combine(Dir("calendar"), "calendars.json")));
            providers.Add(new RemindersSearchProvider(Path.Combine(Dir("reminders"), "reminders.json")));
            providers.Add(new AIChatSearchProvider(Path.Combine(Dir("ai"), "ai.db")));
            providers.Add(new BibleSearchProvider(() => BiblePath));
        }
        Search = new UniversalSearch(providers) { Timeout = TimeSpan.FromSeconds(5) };
    }

    /// <summary>Notes' recent files, from its settings file (only paths; the provider reads the plain-text ones).</summary>
    static IEnumerable<string> NotesRecent(string settingsFile)
    {
        try
        {
            if (!File.Exists(settingsFile)) return Array.Empty<string>();
            using var fs = new FileStream(settingsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            if (!doc.RootElement.TryGetProperty("Recent", out var r) || r.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            return r.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Where(File.Exists).ToList();
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    // ───────── Messages: the app's own read while it runs, else a private copy read now and then ─────────

    (PhoneLinkData Data, string Device, DateTime At)? _messages;
    readonly SemaphoreSlim _messagesGate = new(1, 1);

    async Task<(PhoneLinkData Data, string DeviceId)?> MessagesData(CancellationToken ct)
    {
        if (UI.Apps.Messages.MessagesStore.Data is { } live && UI.Apps.Messages.MessagesStore.Device is { } dev) return (live, dev.Id);
        if (_messages is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(10)) return (c.Data, c.Device);
        if (!await _messagesGate.WaitAsync(0, ct).ConfigureAwait(false)) return _messages is { } old ? (old.Data, old.Device) : null;
        try
        {
            var package = PhoneLinkLocator.PackageFolder();
            if (!Directory.Exists(package)) return null;
            var devices = PhoneLinkLocator.FindDevices(package);
            var device = devices.FirstOrDefault(d => d.Id == MessagesDevice) ?? devices.FirstOrDefault();
            if (device is null) return null;
            // A private copy of Phone Link's database, read and deleted straight away (the texts stay in memory only).
            var work = Path.Combine(Path.GetTempPath(), "Arctolite-search-" + Environment.ProcessId);
            try
            {
                var read = PhoneLinkDeviceReader.Read(device, work);
                if (read.Data is not { Messages.Count: > 0 } data) return null;
                _messages = (data, device.Id, DateTime.UtcNow);
                return (data, device.Id);
            }
            finally { try { Directory.Delete(work, true); } catch { } }
        }
        catch (Exception ex) { Log.Info("Search: Messages unavailable (" + ex.GetType().Name + ")"); return null; } // never the texts
        finally { _messagesGate.Release(); }
    }

    // ───────── files ─────────

    /// <summary>Files and folders: the Windows Search index; when its service is off, names under the user's folders.</summary>
    sealed class FilesProvider : ISearchProvider
    {
        readonly FileNameScan _scan = new(new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        });

        public string Key => "files";
        public string Title => "Files and folders";
        public string AppKey => "files";

        public async Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery q, CancellationToken ct)
        {
            var hits = await SpotlightFileSearch.QueryAsync(q.Text, q.Max + 1, ct).ConfigureAwait(false);
            IEnumerable<(string Path, string Name, bool Folder, DateTime? Modified)> list = hits.Select(h => (h.Path, h.Name, h.IsFolder, h.Modified));
            if (hits.Count == 0 && !SpotlightFileSearch.Available)
            {
                await _scan.EnsureAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                list = _scan.Find(q, q.Max + 1).Select(x => (x.Path, x.Name, x.Folder, (DateTime?)x.Modified));
            }
            return list.Select(x => new SearchResult(x.Name, Path.GetDirectoryName(x.Path), x.Folder ? "folder" : "file", "files", x.Path,
                Math.Max(1, SearchText.Score(q, x.Name, x.Path, x.Modified, q.Now)), x.Modified)).ToList();
        }
    }
}
