using System.Text;
using System.Text.Json;
using CrackerBlock.LicenseServer.Models;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace CrackerBlock.LicenseServer.Crypto;

/// <summary>
/// Pure managed Ed25519 signer (works identically on Windows x64, Linux x64, and AWS Graviton ARM64).
/// Server holds the 32-byte private key; CrackerBlock desktop apps pin only the 32-byte public key.
/// </summary>
public sealed class Ed25519LicenseSigner
{
    private static readonly JsonSerializerOptions CanonicalJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly Ed25519PrivateKeyParameters _privateKey;
    private readonly Ed25519PublicKeyParameters _publicKey;

    public string PublicKeyBase64 { get; }
    public string PrivateKeyBase64 { get; }

    public Ed25519LicenseSigner(string? privateKeyBase64 = null)
    {
        if (string.IsNullOrWhiteSpace(privateKeyBase64))
        {
            var (priv, pub) = GenerateKeyPairBase64();
            PrivateKeyBase64 = priv;
            PublicKeyBase64 = pub;
            _privateKey = new Ed25519PrivateKeyParameters(Convert.FromBase64String(priv), 0);
            _publicKey = new Ed25519PublicKeyParameters(Convert.FromBase64String(pub), 0);
        }
        else
        {
            var privBytes = Convert.FromBase64String(privateKeyBase64.Trim());
            _privateKey = new Ed25519PrivateKeyParameters(privBytes, 0);
            _publicKey = _privateKey.GeneratePublicKey();
            PrivateKeyBase64 = Convert.ToBase64String(_privateKey.GetEncoded());
            PublicKeyBase64 = Convert.ToBase64String(_publicKey.GetEncoded());
        }
    }

    public static (string PrivateKeyBase64, string PublicKeyBase64) GenerateKeyPairBase64()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var pair = generator.GenerateKeyPair();
        var priv = ((Ed25519PrivateKeyParameters)pair.Private).GetEncoded();
        var pub = ((Ed25519PublicKeyParameters)pair.Public).GetEncoded();
        return (Convert.ToBase64String(priv), Convert.ToBase64String(pub));
    }

    public SignedLeaseEnvelope SignLease(SignedLeasePayload payload)
    {
        var canonicalBytes = SerializeCanonical(payload);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, _privateKey);
        signer.BlockUpdate(canonicalBytes, 0, canonicalBytes.Length);
        var sig = signer.GenerateSignature();
        return new SignedLeaseEnvelope(payload, Convert.ToBase64String(sig), "Ed25519");
    }

    public static bool VerifyLease(SignedLeaseEnvelope envelope, string pinnedPublicKeyBase64)
    {
        if (envelope?.Lease == null || string.IsNullOrWhiteSpace(envelope.SignatureBase64))
        {
            return false;
        }

        try
        {
            var pubBytes = Convert.FromBase64String(pinnedPublicKeyBase64.Trim());
            var pubKey = new Ed25519PublicKeyParameters(pubBytes, 0);
            var sigBytes = Convert.FromBase64String(envelope.SignatureBase64.Trim());
            var canonicalBytes = SerializeCanonical(envelope.Lease);

            var verifier = new Ed25519Signer();
            verifier.Init(forSigning: false, pubKey);
            verifier.BlockUpdate(canonicalBytes, 0, canonicalBytes.Length);
            return verifier.VerifySignature(sigBytes);
        }
        catch
        {
            return false;
        }
    }

    public static byte[] SerializeCanonical(SignedLeasePayload payload)
    {
        var json = JsonSerializer.Serialize(payload, CanonicalJsonOptions);
        return Encoding.UTF8.GetBytes($"cb-lease-v1:{json}");
    }

    public SignedUpdateEnvelope SignRelease(AppReleasePayload payload)
    {
        var canonicalBytes = SerializeReleaseCanonical(payload);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, _privateKey);
        signer.BlockUpdate(canonicalBytes, 0, canonicalBytes.Length);
        var sig = signer.GenerateSignature();
        return new SignedUpdateEnvelope(payload, Convert.ToBase64String(sig), "Ed25519");
    }

    public static bool VerifyRelease(SignedUpdateEnvelope envelope, string pinnedPublicKeyBase64)
    {
        if (envelope?.Release == null || string.IsNullOrWhiteSpace(envelope.SignatureBase64))
        {
            return false;
        }

        try
        {
            var pubBytes = Convert.FromBase64String(pinnedPublicKeyBase64.Trim());
            var pubKey = new Ed25519PublicKeyParameters(pubBytes, 0);
            var sigBytes = Convert.FromBase64String(envelope.SignatureBase64.Trim());
            var canonicalBytes = SerializeReleaseCanonical(envelope.Release);

            var verifier = new Ed25519Signer();
            verifier.Init(forSigning: false, pubKey);
            verifier.BlockUpdate(canonicalBytes, 0, canonicalBytes.Length);
            return verifier.VerifySignature(sigBytes);
        }
        catch
        {
            return false;
        }
    }

    public static byte[] SerializeReleaseCanonical(AppReleasePayload payload)
    {
        var json = JsonSerializer.Serialize(payload, CanonicalJsonOptions);
        return Encoding.UTF8.GetBytes($"cb-release-v1:{json}");
    }
}
