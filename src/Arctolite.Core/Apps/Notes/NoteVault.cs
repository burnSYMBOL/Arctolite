using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Apps.Notes;

/// <summary>Wraps bytes for this Windows account (DPAPI on Windows; something else in tests).</summary>
public interface IKeyProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

/// <summary>
/// The keys behind Arctolite Notes' locked notes (vault.json in Notes' data folder).
/// <para>Every locked note is encrypted (AES-256-GCM) with one random note key. That key is stored only wrapped:</para>
/// <list type="bullet">
/// <item><b>PIN</b>: encrypted with a key derived from your PIN (PBKDF2-SHA256, 600 000 rounds, random salt), then
/// wrapped again with DPAPI — so it needs both your PIN and your Windows account.</item>
/// <item><b>Windows Hello</b> (optional, only when Hello was available): wrapped with DPAPI alone, and only unwrapped after
/// Windows Hello says it's you. Hello is a check, not a key, so this copy is as strong as your Windows sign-in.</item>
/// </list>
/// Nothing is ever stored in plain text; the note key lives in memory only while a locked note is open.
/// </summary>
public sealed class NoteVault
{
    public const int Iterations = 600_000;
    public const int MinPinLength = 4;
    static readonly byte[] PinAad = Encoding.UTF8.GetBytes("arctolite-notes-pin-v1");
    static readonly byte[] NoteAad = Encoding.UTF8.GetBytes("arctolite-locked-note-v1");

    public int Version { get; set; } = 1;
    public string Salt { get; set; } = "";
    public int Rounds { get; set; } = Iterations;
    /// <summary>DPAPI(nonce ‖ tag ‖ AES-GCM_pinKey(note key)), base64.</summary>
    public string PinWrapped { get; set; } = "";
    /// <summary>DPAPI(note key), base64; empty when Windows Hello isn't used.</summary>
    public string? HelloWrapped { get; set; }

    [JsonIgnore] public bool UsesHello => !string.IsNullOrEmpty(HelloWrapped);

    public static bool IsAcceptablePin(string pin) => pin.Length >= MinPinLength && pin.Length <= 64 && pin.Trim().Length == pin.Length;

    /// <summary>A new vault with a new random note key. Returns the vault and the key (to lock the first note with).</summary>
    public static (NoteVault vault, byte[] key) Create(string pin, IKeyProtector protector, bool withHello, int rounds = Iterations)
    {
        if (!IsAcceptablePin(pin)) throw new ArgumentException("The PIN is too short.");
        var key = RandomNumberGenerator.GetBytes(32);
        var v = new NoteVault { Rounds = rounds };
        v.SetPin(pin, key, protector);
        if (withHello) v.EnableHello(key, protector);
        return (v, key);
    }

    void SetPin(string pin, byte[] key, IKeyProtector protector)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var pinKey = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Rounds, HashAlgorithmName.SHA256, 32);
        try
        {
            Salt = Convert.ToBase64String(salt);
            PinWrapped = Convert.ToBase64String(protector.Protect(Seal(pinKey, key, PinAad)));
        }
        finally { CryptographicOperations.ZeroMemory(pinKey); }
    }

    public void EnableHello(byte[] key, IKeyProtector protector) => HelloWrapped = Convert.ToBase64String(protector.Protect(key));
    public void DisableHello() => HelloWrapped = null;

    /// <summary>The note key from the PIN, or null when the PIN is wrong.</summary>
    public byte[]? UnlockWithPin(string pin, IKeyProtector protector)
    {
        byte[]? pinKey = null;
        try
        {
            var inner = protector.Unprotect(Convert.FromBase64String(PinWrapped));
            pinKey = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), Convert.FromBase64String(Salt), Rounds, HashAlgorithmName.SHA256, 32);
            return Open(pinKey, inner, PinAad);
        }
        catch { return null; }
        finally { if (pinKey is not null) CryptographicOperations.ZeroMemory(pinKey); }
    }

    /// <summary>The note key after Windows Hello said yes (null when Hello isn't set up or the wrap can't be opened).</summary>
    public byte[]? UnlockWithHello(IKeyProtector protector)
    {
        if (!UsesHello) return null;
        try { var k = protector.Unprotect(Convert.FromBase64String(HelloWrapped!)); return k.Length == 32 ? k : null; }
        catch { return null; }
    }

    public void ChangePin(string newPin, byte[] key, IKeyProtector protector)
    {
        if (!IsAcceptablePin(newPin)) throw new ArgumentException("The PIN is too short.");
        SetPin(newPin, key, protector);
    }

    // ───────── locked note files ─────────

    sealed class LockedFile
    {
        public int V { get; set; } = 1;
        public string Data { get; set; } = "";
    }

    /// <summary>A note's text as a locked-note file (JSON with the encrypted text; nothing readable).</summary>
    public static string Encrypt(byte[] key, string text) =>
        JsonSerializer.Serialize(new LockedFile { Data = Convert.ToBase64String(Seal(key, Encoding.UTF8.GetBytes(text), NoteAad)) });

    /// <summary>The text of a locked-note file, or null when the key is wrong or the file is damaged.</summary>
    public static string? Decrypt(byte[] key, string file)
    {
        try
        {
            var f = JsonSerializer.Deserialize<LockedFile>(file);
            if (f is null || f.V != 1) return null;
            var plain = Open(key, Convert.FromBase64String(f.Data), NoteAad);
            return plain is null ? null : Encoding.UTF8.GetString(plain);
        }
        catch { return null; }
    }

    /// <summary>nonce (12) ‖ tag (16) ‖ ciphertext.</summary>
    static byte[] Seal(byte[] key, byte[] plain, byte[] aad)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(nonce, plain, cipher, tag, aad);
        var all = new byte[12 + 16 + cipher.Length];
        nonce.CopyTo(all, 0);
        tag.CopyTo(all, 12);
        cipher.CopyTo(all, 28);
        return all;
    }

    static byte[]? Open(byte[] key, byte[] all, byte[] aad)
    {
        if (all.Length < 28) return null;
        var plain = new byte[all.Length - 28];
        try
        {
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain, aad);
            return plain;
        }
        catch (CryptographicException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
    public static NoteVault? FromJson(string json)
    {
        try
        {
            var v = JsonSerializer.Deserialize<NoteVault>(json);
            return v is { PinWrapped.Length: > 0, Salt.Length: > 0 } ? v : null;
        }
        catch { return null; }
    }
}

/// <summary>Wrong-PIN slow-down: after a few misses, each try waits longer.</summary>
public sealed class PinThrottle
{
    int _misses;
    DateTime _until;
    public void Miss(DateTime now)
    {
        _misses++;
        if (_misses >= 5) _until = now + TimeSpan.FromSeconds(Math.Min(300, 15 * Math.Pow(2, _misses - 5)));
    }
    public void Hit() { _misses = 0; _until = default; }
    /// <summary>How long until another try is allowed (zero when it is).</summary>
    public TimeSpan Wait(DateTime now) => _until > now ? _until - now : TimeSpan.Zero;
}
