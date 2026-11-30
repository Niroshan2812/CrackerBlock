using System.Security.Cryptography;
using System.Text;

namespace CrackerBlock.LicenseServer.Crypto;

/// <summary>
/// Generates unambiguous Base32 license keys (CB-XXXX-XXXX-XXXX) and stores only HMAC-SHA256 digests
/// plus a short non-sensitive prefix in SQLCipher.
/// </summary>
public sealed class KeyHasher
{
    private const string Base32Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly byte[] _pepperBytes;

    public KeyHasher(string pepper)
    {
        _pepperBytes = Encoding.UTF8.GetBytes(pepper);
    }

    public static string GenerateLicenseKey()
    {
        Span<byte> random = stackalloc byte[12];
        RandomNumberGenerator.Fill(random);
        var sb = new StringBuilder("CB-", 17);
        for (int i = 0; i < 12; i++)
        {
            if (i > 0 && i % 4 == 0) sb.Append('-');
            sb.Append(Base32Alphabet[random[i] % Base32Alphabet.Length]);
        }
        return sb.ToString();
    }

    public static string NormalizeKey(string rawKey)
    {
        return (rawKey ?? string.Empty).Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
    }

    public static string ExtractPrefix(string rawKey)
    {
        var clean = NormalizeKey(rawKey);
        if (clean.StartsWith("CB") && clean.Length >= 6)
        {
            return $"CB-{clean.Substring(2, 4)}";
        }
        return clean.Length >= 6 ? clean[..6] : clean;
    }

    public string ComputeKeyHash(string rawKey)
    {
        var normalized = NormalizeKey(rawKey);
        using var hmac = new HMACSHA256(_pepperBytes);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(normalized)));
    }
}
