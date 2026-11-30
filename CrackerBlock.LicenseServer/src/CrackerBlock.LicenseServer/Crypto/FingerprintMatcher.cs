namespace CrackerBlock.LicenseServer.Crypto;

/// <summary>
/// Segmented cross-platform hardware fingerprint matcher inspired by QbitCypher's fp_v2 design.
/// Format: fp_v2:&lt;enclave8&gt;.&lt;cpu8&gt;.&lt;mb8&gt;.&lt;disk8&gt;.&lt;os8&gt;
/// Allows fuzzy 3-of-5 segment matching so SSD/OS upgrades do not break a legitimate paid license.
/// </summary>
public static class FingerprintMatcher
{
    public const int MinimumFuzzySegmentMatches = 3;

    public static bool IsValidFormat(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint)) return false;
        var trimmed = fingerprint.Trim();
        if (trimmed.StartsWith("fp_v2:", StringComparison.OrdinalIgnoreCase))
        {
            var segments = trimmed[6..].Split('.');
            return segments.Length == 5 && segments.All(s => s.Length == 8);
        }

        // Also accept legacy 8-16 char MachineId format (e.g., ABCD-1234)
        return trimmed.Length >= 8 && trimmed.Length <= 128;
    }

    public static bool IsMatch(string storedFingerprint, string incomingFingerprint)
    {
        if (string.IsNullOrWhiteSpace(storedFingerprint) || string.IsNullOrWhiteSpace(incomingFingerprint))
        {
            return false;
        }

        var a = storedFingerprint.Trim();
        var b = incomingFingerprint.Trim();

        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Fuzzy segmented match for fp_v2:<enclave>.<cpu>.<mb>.<disk>.<os>
        if (a.StartsWith("fp_v2:", StringComparison.OrdinalIgnoreCase) &&
            b.StartsWith("fp_v2:", StringComparison.OrdinalIgnoreCase))
        {
            var segA = a[6..].Split('.');
            var segB = b[6..].Split('.');
            if (segA.Length == 5 && segB.Length == 5)
            {
                int matches = 0;
                for (int i = 0; i < 5; i++)
                {
                    if (!string.Equals(segA[i], "00000000", StringComparison.Ordinal) &&
                        string.Equals(segA[i], segB[i], StringComparison.OrdinalIgnoreCase))
                    {
                        matches++;
                    }
                }
                return matches >= MinimumFuzzySegmentMatches;
            }
        }

        return false;
    }
}
