namespace Arctolite.Core.Apps.Messages;

/// <summary>Who wrote a message and where it got to.</summary>
public enum MessageDirection
{
    Received,
    Sent,
    /// <summary>In the phone's outbox or queued: not sent yet.</summary>
    Sending,
    /// <summary>The phone couldn't send it.</summary>
    Failed,
    Draft,
}

/// <summary>A part of an MMS message: a picture, a video, a contact card… (text parts become the message body).</summary>
/// <param name="MessageId">The MMS message the part belongs to.</param>
/// <param name="PartId">The part's id in Phone Link's part table (used to read its bytes later).</param>
/// <param name="HasData">The bytes are in the database (Phone Link sometimes only keeps a thumbnail, or nothing).</param>
public sealed record MessageAttachment(long MessageId, long PartId, string ContentType, string? Name, bool HasData)
{
    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
    public bool IsVideo => ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
    public bool IsAudio => ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase);
    public bool IsContactCard => ContentType.Contains("vcard", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One text (SMS) or MMS message from Phone Link's store.</summary>
public sealed class PhoneMessage
{
    public long Id { get; init; }
    public bool IsMms { get; init; }
    public long ThreadId { get; set; }
    /// <summary>The other person's number (received: the sender; sent: the recipient).</summary>
    public string Address { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Subject { get; init; }
    /// <summary>UTC.</summary>
    public DateTime Time { get; init; }
    public MessageDirection Direction { get; init; }
    /// <summary>Read on the phone (as Phone Link last saw it).</summary>
    public bool Read { get; init; }
    public List<MessageAttachment> Attachments { get; } = new();
    /// <summary>iMessage or SMS, when the source says (Phone Link's window sometimes does): picks the bubble colour.</summary>
    public MessageService Service { get; init; }
    /// <summary>A read receipt the source showed for this sent message ("Delivered", "Read 9:41 AM"); null: none.</summary>
    public string? Receipt { get; init; }

    public bool FromMe => Direction != MessageDirection.Received;
    /// <summary>"s123" or "m45": unique across SMS and MMS.</summary>
    public string Key => (IsMms ? "m" : "s") + Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public override string ToString() => $"{Key} {Direction} {Address} {Time:u}: {Body}";
}

/// <summary>Someone in the phone's contacts.</summary>
public sealed class PhoneContact
{
    public long Id { get; init; }
    public string Name { get; set; } = "";
    public List<string> Numbers { get; } = new();
    /// <summary>A small photo (JPEG/PNG bytes) when Phone Link synced one.</summary>
    public byte[]? Photo { get; set; }
}

/// <summary>A conversation (thread) in the list.</summary>
public sealed class PhoneConversation
{
    public long ThreadId { get; init; }
    /// <summary>The other people's numbers (one for a 1:1 chat, several for a group).</summary>
    public List<string> Addresses { get; } = new();
    /// <summary>Contact names (or formatted numbers), joined: "Anna", "Anna, Ben & 2 more".</summary>
    public string Title { get; set; } = "";
    /// <summary>The first contact's name or number, for the avatar's initials.</summary>
    public string AvatarName { get; set; } = "";
    public byte[]? AvatarPhoto { get; set; }
    public string Preview { get; set; } = "";
    /// <summary>UTC time of the last message.</summary>
    public DateTime LastTime { get; set; }
    public bool LastFromMe { get; set; }
    /// <summary>Received messages Phone Link says are unread (before the app's own read marks).</summary>
    public int UnreadOnPhone { get; set; }
    public int MessageCount { get; set; }
    public bool IsGroup => Addresses.Count > 1;
}

/// <summary>Which kind of phone is linked: Phone Link keeps Android and iPhone messages differently.</summary>
public enum PhoneKind
{
    Unknown,
    /// <summary>Android ("Link to Windows"): Phone Link keeps the texts in phone.db.</summary>
    Android,
    /// <summary>iPhone (Phone Link for iOS, over Bluetooth): messages may not be kept in a database at all.</summary>
    IPhone,
}

/// <summary>A phone paired with Phone Link on this PC: its own folder of databases.</summary>
/// <param name="Id">The folder name under Indexed (a GUID-like id).</param>
/// <param name="DatabaseFolder">The folder holding phone.db and contacts.db.</param>
/// <param name="Name">The phone's name when Phone Link saved it, otherwise "Phone ABCD".</param>
/// <param name="LastWriteUtc">When its databases last changed: the newest is the phone in use.</param>
/// <param name="Kind">Android or iPhone, when it could be told (see <see cref="PhoneKindDetector"/>).</param>
/// <param name="KindReason">How the kind was told, for the diagnostics ("metadata: iOS", "name").</param>
public sealed record PhoneDevice(string Id, string DatabaseFolder, string Name, DateTime LastWriteUtc, PhoneKind Kind = PhoneKind.Unknown, string KindReason = "")
{
    public string PhoneDb => Path.Combine(DatabaseFolder, "phone.db");
    public string ContactsDb => Path.Combine(DatabaseFolder, "contacts.db");
    public bool HasPhoneDb => File.Exists(PhoneDb);
    public bool IsIPhone => Kind == PhoneKind.IPhone;
}

/// <summary>How far Phone Link is set up (the setup screen's steps).</summary>
public enum PhoneLinkState
{
    /// <summary>Phone Link's package folder isn't there.</summary>
    NotInstalled,
    /// <summary>Installed, but no phone has synced anything yet.</summary>
    NotPaired,
    /// <summary>A phone is paired but no messages are in its database (Messages permission off, or not synced yet).</summary>
    NoMessages,
    Ready,
}
