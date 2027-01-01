namespace Arctolite.Core.Apps.Mail;

public enum MailSecurity { SslOnConnect, StartTls, Auto, None }

/// <summary>How the account signs in. Passwords and tokens are never in this file (they're protected by Windows).</summary>
public enum MailAuth { Password, GoogleOAuth, MicrosoftOAuth }

/// <summary>What a swipe on a message does.</summary>
public enum SwipeAction { None, ToggleRead, ToggleFlag, Archive, Trash }

/// <summary>A mail account's settings (no secrets).</summary>
public sealed class MailAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>"Work", "Gmail"… shown in the sidebar.</summary>
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>The name on mail you send (optional: empty sends from the address alone; set in the account's settings, not at setup).</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>Key of the <see cref="MailProviders"/> preset ("gmail", "outlook", "yahoo", "icloud", "other").</summary>
    public string Provider { get; set; } = "other";
    public string ImapHost { get; set; } = "";
    public int ImapPort { get; set; } = 993;
    public MailSecurity ImapSecurity { get; set; } = MailSecurity.SslOnConnect;
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 465;
    public MailSecurity SmtpSecurity { get; set; } = MailSecurity.SslOnConnect;
    /// <summary>The sign-in name (usually the address).</summary>
    public string UserName { get; set; } = "";
    public MailAuth Auth { get; set; } = MailAuth.Password;
    /// <summary>Added under every message you write from this account ("--" line added automatically).</summary>
    public string Signature { get; set; } = "";
    /// <summary>The account's colour dot (#RRGGBB).</summary>
    public string Color { get; set; } = "#4F8DFF";
    /// <summary>The server copies sent mail to Sent by itself (Gmail, Outlook): don't save a second copy.</summary>
    public bool ServerSavesSent { get; set; }
    /// <summary>3.19: "Push (instant)": the inbox is watched with IMAP IDLE (off, or a server without IDLE: checked every 5 minutes).</summary>
    public bool Push { get; set; } = true;
}

/// <summary>A message header as cached locally (the list shows these without going online).</summary>
public sealed class MailHeader
{
    public string AccountId { get; set; } = "";
    /// <summary>The folder's full name on the server ("INBOX", "[Gmail]/Sent Mail").</summary>
    public string Folder { get; set; } = "";
    public uint Uid { get; set; }
    public string? MessageId { get; set; }
    public string? InReplyTo { get; set; }
    public List<string>? References { get; set; }
    public string FromName { get; set; } = "";
    public string FromAddress { get; set; } = "";
    /// <summary>"Anna, Ben" (names of the people it went to).</summary>
    public string To { get; set; } = "";
    /// <summary>The addresses it went to ("anna@example.com, ben@example.com"); null: from before 1.2, not known.</summary>
    public string? ToAddresses { get; set; }
    public string Subject { get; set; } = "";
    public string Preview { get; set; } = "";
    public DateTimeOffset Date { get; set; }
    public bool Seen { get; set; }
    public bool Flagged { get; set; }
    public bool Answered { get; set; }
    public bool HasAttachments { get; set; }
    public long Size { get; set; }

    /// <summary>A key unique across accounts and folders.</summary>
    public string Key => $"{AccountId}/{Folder}/{Uid}";
    public string Sender => FromName.Length > 0 ? FromName : FromAddress;
}

/// <summary>The cached state of one folder: its headers and where the next refresh carries on.</summary>
public sealed class FolderCache
{
    public uint UidValidity { get; set; }
    /// <summary>The highest UID downloaded (new mail is fetched above it).</summary>
    public uint HighestUid { get; set; }
    /// <summary>3.19: the folder's HIGHESTMODSEQ at the last sync (CONDSTORE servers; 0: unknown), so only changed flags are fetched.</summary>
    public ulong HighestModSeq { get; set; }
    public int ServerCount { get; set; }
    public int Unread { get; set; }
    public List<MailHeader> Headers { get; set; } = new();
    public DateTimeOffset? Synced { get; set; }
    /// <summary>How many headers were cached after the last "load older" (so syncs don't trim them away again).</summary>
    public int LoadedOlder { get; set; }

    /// <summary>Keeps the newest <paramref name="max"/> headers (the cache stays small).</summary>
    public void Trim(int max)
    {
        if (Headers.Count <= max) return;
        Headers = Headers.OrderByDescending(h => h.Uid).Take(max).ToList();
    }
}

/// <summary>What kind of folder it is (from the server's special-use flags or its name).</summary>
public enum FolderRole { Inbox, Sent, Drafts, Archive, Trash, Junk, Flagged, All, Other }

/// <summary>A folder in the sidebar.</summary>
public sealed class MailFolderInfo
{
    public string FullName { get; set; } = "";
    public string Name { get; set; } = "";
    public FolderRole Role { get; set; } = FolderRole.Other;
    public int Unread { get; set; }
    public int Depth { get; set; }

    /// <summary>Guesses the role from a folder name, for servers without special-use flags.</summary>
    public static FolderRole RoleFromName(string fullName)
    {
        var n = fullName.ToLowerInvariant();
        int slash = Math.Max(n.LastIndexOf('/'), n.LastIndexOf('.'));
        var leaf = slash >= 0 ? n[(slash + 1)..] : n;
        if (n == "inbox") return FolderRole.Inbox;
        return leaf switch
        {
            "sent" or "sent mail" or "sent items" or "sent messages" or "gesendet" or "envoyés" or "enviados" => FolderRole.Sent,
            "drafts" or "draft" or "entwürfe" or "brouillons" or "borradores" => FolderRole.Drafts,
            "archive" or "archives" or "all mail" or "archiv" => leaf == "all mail" ? FolderRole.All : FolderRole.Archive,
            "trash" or "deleted" or "deleted items" or "deleted messages" or "bin" or "papierkorb" or "corbeille" or "papelera" => FolderRole.Trash,
            "junk" or "spam" or "junk e-mail" or "junk email" or "bulk mail" or "bulk" => FolderRole.Junk,
            "starred" or "flagged" => FolderRole.Flagged,
            _ => FolderRole.Other,
        };
    }

    /// <summary>Sidebar order: Inbox, Drafts, Sent, Junk, Trash, Archive, then the rest alphabetically.</summary>
    public static int Order(FolderRole r) => r switch
    {
        FolderRole.Inbox => 0, FolderRole.Flagged => 1, FolderRole.Drafts => 2, FolderRole.Sent => 3, FolderRole.Junk => 4, FolderRole.Trash => 5,
        FolderRole.Archive => 6, FolderRole.All => 7, _ => 10,
    };
}

/// <summary>Arctolite Mail's settings (no secrets).</summary>
public sealed class MailSettings
{
    public List<MailAccount> Accounts { get; set; } = new();
    /// <summary>"Auto" (match Windows, the default), "Light", "Dark" or "Oled".</summary>
    public string Look { get; set; } = "Auto";
    public SwipeAction SwipeRight { get; set; } = SwipeAction.ToggleRead;
    public SwipeAction SwipeLeft { get; set; } = SwipeAction.Archive;
    /// <summary>Show a notice when new mail arrives while the app is open.</summary>
    public bool NotifyNewMail { get; set; } = true;
    /// <summary>Load pictures from the internet in messages without asking (off: tap "Load images").</summary>
    public bool LoadRemoteImages { get; set; }
    /// <summary>Senders whose pictures always load.</summary>
    public List<string> TrustedImageSenders { get; set; } = new();
    /// <summary>Group messages into conversations.</summary>
    public bool Threaded { get; set; } = true;
    /// <summary>Ask before deleting.</summary>
    public bool ConfirmDelete { get; set; }
    /// <summary>Write in plain text instead of formatted text.</summary>
    public bool PlainTextCompose { get; set; }
    /// <summary>How many recent messages per folder are kept on this PC.</summary>
    public int CachePerFolder { get; set; } = 500;
    /// <summary>Lines of preview in the list (0–3).</summary>
    public int PreviewLines { get; set; } = 2;
    /// <summary>Google sign-in: your own OAuth client (Google Cloud console, "Desktop app"). Empty: app passwords only.</summary>
    public string GoogleClientId { get; set; } = "";
    /// <summary>Google desktop clients also come with a "secret" (it isn't really secret for installed apps).</summary>
    public string GoogleClientSecret { get; set; } = "";
    /// <summary>Microsoft sign-in: your app registration's client id (Azure portal, "Mobile and desktop", http://localhost redirect).</summary>
    public string MicrosoftClientId { get; set; } = "";
    /// <summary>
    /// 3.16.2: how the open message's row stands out (Mail settings › Selected email highlight): the AI island's accent
    /// glow by default (it follows Settings › Appearance › Accent glow), an accent or white outline, or None (only the
    /// soft fill). Saved as the shared enum's numbers (Glow 0, White 1, Accent 2, None 3).
    /// </summary>
    public Arctolite.Core.Settings.SelectionHighlight SelectedHighlight { get; set; } = Arctolite.Core.Settings.SelectionHighlight.Glow;
    /// <summary>3.16.2: the highlight's colour: the accent (and the glow's own colours) or <see cref="HighlightCustomColor"/>.</summary>
    public MailHighlightColor HighlightColor { get; set; } = MailHighlightColor.Accent;
    /// <summary>3.16.2: the picked highlight colour ("#FFRRGGBB"), used while <see cref="HighlightColor"/> is Custom.</summary>
    public string HighlightCustomColor { get; set; } = MailHighlightLogic.DefaultCustomColor;
    /// <summary>3.16.2: colours picked recently in Mail's colour picker.</summary>
    public List<string> RecentColors { get; set; } = new();
    /// <summary>
    /// 3.19.1: Mail settings › Dark email backgrounds. Automatic: in the Dark and OLED black looks, HTML mail is shown
    /// on the theme's background with light text (<see cref="MailDarkMode"/>); Original: always the sender's colours.
    /// </summary>
    public MailDarkBodies DarkBodies { get; set; } = MailDarkBodies.Automatic;
}
