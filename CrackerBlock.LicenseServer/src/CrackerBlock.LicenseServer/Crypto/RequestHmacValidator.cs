using System.Security.Cryptography;
using System.Text;

namespace CrackerBlock.LicenseServer.Crypto;

/// <summary>
/// Validates timestamped HMAC-SHA256 request envelopes from CrackerBlock Desktop clients
/// to block unauthorized probing, scraping, and replay attacks.
/// </summary>
public sealed class RequestHmacValidator
{
    public const string TimestampHeader = "X-CB-Timestamp";
    public const string SignatureHeader = "X-CB-Signature";
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromMinutes(3);

    private readonly byte[] _secretBytes;

    public RequestHmacValidator(string secret)
    {
        _secretBytes = Encoding.UTF8.GetBytes(secret);
    }

    public string ComputeSignature(string method, string path, string unixTimestamp, string rawBody)
    {
        var canonical = $"{method.ToUpperInvariant()}\n{path}\n{unixTimestamp}\n{rawBody}";
        using var hmac = new HMACSHA256(_secretBytes);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(canonical)));
    }

    public bool Validate(string method, string path, string? unixTimestamp, string? providedSignature, string rawBody, DateTimeOffset? nowOverride = null)
    {
        if (string.IsNullOrWhiteSpace(unixTimestamp) || string.IsNullOrWhiteSpace(providedSignature))
        {
            return false;
        }

        if (!long.TryParse(unixTimestamp.Trim(), out var epochSeconds))
        {
            return false;
        }

        var now = nowOverride ?? DateTimeOffset.UtcNow;
        var requestTime = DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
        if ((now - requestTime).Duration() > AllowedClockSkew)
        {
            return false;
        }

        var expected = ComputeSignature(method, path, unixTimestamp.Trim(), rawBody);
        var expectedBytes = Encoding.ASCII.GetBytes(expected);
        var providedBytes = Encoding.ASCII.GetBytes(providedSignature.Trim().ToUpperInvariant());
        return expectedBytes.Length == providedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }
}
