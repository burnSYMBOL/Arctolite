using System.Security.Cryptography;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// The note key for locked notes, while one is open (see <see cref="NoteVault"/>). The vault's keys are wrapped with a random
/// secret that is only in this Mac's Keychain (where Windows uses DPAPI); Touch ID or the Mac's password, asked for by macOS,
/// is the check before the copy that needs no PIN is unwrapped.
/// </summary>
static class NotesLock
{
    public const string Extension = ".mdlock";
    const string Service = "com.burnsymbol.arctolite.notes", Name = "Locked notes";
    static string VaultPath => Path.Combine(NotesStore.Dir, "vault.json");
    static byte[]? _key;
    public static readonly PinThrottle Throttle = new();

    /// <summary>AES-256-GCM with the Keychain's secret: nonce (12), tag (16), then the wrapped bytes.</summary>
    sealed class KeychainWrap : IKeyProtector
    {
        static readonly byte[] About = "arctolite-notes-keychain-v1"u8.ToArray();
        public byte[] Protect(byte[] d)
        {
            var secret = Keychain.Get(Service, Name);
            if (secret is null)
            {
                // Never a new secret when macOS only didn't hand out the old one: what it wrapped would be lost.
                if (Keychain.LastError != 0) throw new CryptographicException("The Keychain didn't give Notes its key."); secret = RandomNumberGenerator.GetBytes(32);
                if (!Keychain.Set(Service, Name, secret, "Arctolite Notes: locked notes") || Keychain.Get(Service, Name) is not { } back || !back.AsSpan().SequenceEqual(secret)) throw new CryptographicException("The Keychain couldn't keep the key.");
            }
            var all = new byte[28 + d.Length]; RandomNumberGenerator.Fill(all.AsSpan(0, 12)); using (var g = new AesGcm(secret, 16)) g.Encrypt(all.AsSpan(0, 12), d, all.AsSpan(28), all.AsSpan(12, 16), About); CryptographicOperations.ZeroMemory(secret); return all;
        }
        public byte[] Unprotect(byte[] d)
        {
            var secret = Keychain.Get(Service, Name) ?? throw new CryptographicException("There's no key in the Keychain."); if (d.Length < 28) throw new CryptographicException("The key is damaged."); var plain = new byte[d.Length - 28];
            using (var g = new AesGcm(secret, 16)) g.Decrypt(d.AsSpan(0, 12), d.AsSpan(28), d.AsSpan(12, 16), plain, About); CryptographicOperations.ZeroMemory(secret); return plain;
        }
    }
    public static readonly IKeyProtector Protector = new KeychainWrap();
    /// <summary>The Keychain still has the secret (without it not even the PIN opens the notes).</summary>
    public static bool SecretThere => Keychain.Get(Service, Name) is not null;

    public static bool IsLockedFile(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
    public static bool HasKey => _key is not null;
    public static byte[]? Key => _key;

    /// <summary>There's a vault file, readable or not (one that can't be read is never replaced by a new one).</summary>
    public static bool Exists => File.Exists(VaultPath);
    public static NoteVault? Vault()
    {
        try { return File.Exists(VaultPath) ? NoteVault.FromJson(File.ReadAllText(VaultPath)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Save(NoteVault v) => Storage.Put(VaultPath, System.Text.Encoding.UTF8.GetBytes(v.ToJson()));

    public static void Remember(byte[] key) { Forget(); _key = key; }

    /// <summary>Wipes the note key from memory (every locked note is closed).</summary>
    public static void Forget()
    {
        if (_key is not null) CryptographicOperations.ZeroMemory(_key);
        _key = null;
    }

    /// <summary>A note's text as a locked file (throws when no key is open — never falls back to plain text).</summary>
    public static byte[] Seal(string text) =>
        System.Text.Encoding.UTF8.GetBytes(NoteVault.Encrypt(_key ?? throw new InvalidOperationException("The locked note's key isn't open."), text));

    public static string? Open(string file) => _key is null ? null : NoteVault.Decrypt(_key, file);

    /// <summary>Overwrites a plain-text file before deleting it (best effort: an SSD and APFS keep old blocks and snapshots).</summary>
    public static void Shred(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            long n = new FileInfo(path).Length;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                var zeros = new byte[1 << 16];
                for (long done = 0; done < n; done += zeros.Length) fs.Write(zeros, 0, (int)Math.Min(zeros.Length, n - done));
                fs.Flush(true);
            }
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Notes shred: " + ex.Message); }
    }
}
