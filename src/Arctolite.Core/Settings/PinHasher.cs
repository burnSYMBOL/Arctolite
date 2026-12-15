using System.Security.Cryptography;
using System.Text;

namespace Arctolite.Core.Settings;

/// <summary>
/// The app-lock PIN is never stored: only a salted PBKDF2-SHA256 hash, as "pbkdf2-sha256$iterations$salt$hash"
/// (base64). Checking compares in constant time.
/// </summary>
public static class PinHasher
{
    public const int Iterations = 210_000;
    const int SaltBytes = 16, HashBytes = 32;

    /// <summary>4 to 8 digits.</summary>
    public static bool IsValidPin(string? pin) => pin is { Length: >= 4 and <= 8 } && pin.All(char.IsAsciiDigit);

    public static string Hash(string pin, int iterations = Iterations)
    {
        if (!IsValidPin(pin)) throw new ArgumentException("A PIN is 4 to 8 digits.", nameof(pin));
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string? pin, string? stored)
    {
        if (pin is null || !TryParse(stored, out var iterations, out var salt, out var expected)) return false;
        var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>True for a hash this class could have written (the sanitizer drops anything else).</summary>
    public static bool IsWellFormed(string? stored) => TryParse(stored, out _, out _, out _);

    static bool TryParse(string? stored, out int iterations, out byte[] salt, out byte[] hash)
    {
        iterations = 0; salt = hash = Array.Empty<byte>();
        if (string.IsNullOrEmpty(stored)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out iterations) || iterations is < 10_000 or > 5_000_000) return false;
        try { salt = Convert.FromBase64String(parts[2]); hash = Convert.FromBase64String(parts[3]); }
        catch (FormatException) { return false; }
        return salt.Length >= 8 && hash.Length >= 16;
    }
}
