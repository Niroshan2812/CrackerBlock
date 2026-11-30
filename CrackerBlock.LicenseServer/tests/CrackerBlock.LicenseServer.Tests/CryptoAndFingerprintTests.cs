using CrackerBlock.LicenseServer.Crypto;
using CrackerBlock.LicenseServer.Models;
using CrackerBlock.LicenseServer.Services;
using Xunit;

namespace CrackerBlock.LicenseServer.Tests;

public class CryptoAndFingerprintTests
{
    [Fact]
    public void Ed25519Signer_SignsAndVerifiesLease_AndRejectsTampering()
    {
        var signer = new Ed25519LicenseSigner();
        var payload = new SignedLeasePayload(
            Valid: true,
            Status: "ACTIVE",
            Message: "OK",
            PlanCode: "lifetime_1pc",
            Fingerprint: "fp_v2:11111111.22222222.33333333.44444444.55555555",
            IssuedAtUtc: DateTime.UtcNow,
            ExpiresAtUtc: null,
            LeaseUntilUtc: DateTime.UtcNow.AddDays(14),
            MaxDevices: 1,
            ActiveDevices: 1,
            Nonce: "nonce-abc-123");

        var envelope = signer.SignLease(payload);
        Assert.True(Ed25519LicenseSigner.VerifyLease(envelope, signer.PublicKeyBase64));

        // Tampering with even a single field must invalidate signature
        var tampered = envelope with { Lease = payload with { PlanCode = "family_3pc" } };
        Assert.False(Ed25519LicenseSigner.VerifyLease(tampered, signer.PublicKeyBase64));

        // Verifying against a different public key must fail
        var otherSigner = new Ed25519LicenseSigner();
        Assert.False(Ed25519LicenseSigner.VerifyLease(envelope, otherSigner.PublicKeyBase64));
    }

    [Fact]
    public void FingerprintMatcher_SupportsFuzzy3Of5Segments_AndRejectsDifferentPc()
    {
        var original = "fp_v2:aaaa1111.bbbb2222.cccc3333.dddd4444.eeee5555";
        var ssdAndOsUpgraded = "fp_v2:aaaa1111.bbbb2222.cccc3333.99999999.88888888"; // 3 of 5 match
        var differentPc = "fp_v2:aaaa1111.bbbb2222.77777777.99999999.88888888";      // only 2 of 5 match

        Assert.True(FingerprintMatcher.IsValidFormat(original));
        Assert.True(FingerprintMatcher.IsMatch(original, original));
        Assert.True(FingerprintMatcher.IsMatch(original, ssdAndOsUpgraded));
        Assert.False(FingerprintMatcher.IsMatch(original, differentPc));
    }

    [Fact]
    public void RequestHmacValidator_AcceptsFreshValidSignature_AndRejectsStaleOrTampered()
    {
        var validator = new RequestHmacValidator("super-secret-hmac-key-for-testing-123456");
        var now = DateTimeOffset.UtcNow;
        var ts = now.ToUnixTimeSeconds().ToString();
        var body = """{"licenseKey":"CB-ABCD-EFGH-JKLM"}""";
        var sig = validator.ComputeSignature("POST", "/cb/v1/hb", ts, body);

        Assert.True(validator.Validate("POST", "/cb/v1/hb", ts, sig, body, now));
        Assert.False(validator.Validate("POST", "/cb/v1/hb", ts, sig, body + " ", now));
        Assert.False(validator.Validate("POST", "/cb/v1/activate", ts, sig, body, now));

        // Replay attack 10 minutes later must be rejected
        Assert.False(validator.Validate("POST", "/cb/v1/hb", ts, sig, body, now.AddMinutes(10)));
    }

    [Fact]
    public void KeyHasher_GeneratesExpectedFormat_AndNormalizesHyphensAndCase()
    {
        var key = KeyHasher.GenerateLicenseKey();
        Assert.StartsWith("CB-", key);
        Assert.Equal(17, key.Length);

        var hasher = new KeyHasher("test-pepper-value");
        var h1 = hasher.ComputeKeyHash(key);
        var h2 = hasher.ComputeKeyHash(key.ToLowerInvariant().Replace("-", ""));
        Assert.Equal(h1, h2);
        Assert.Equal(key[..7], KeyHasher.ExtractPrefix(key));
    }

    [Fact]
    public void PayHereService_ComputesConsistentCheckoutAndWebhookMd5Hashes()
    {
        var h1 = PayHereService.ComputeCheckoutHash("1211149", "CB-lifetime_1pc-1234", "4490.00", "LKR", "SECRET123");
        var h2 = PayHereService.ComputeCheckoutHash("1211149", "CB-lifetime_1pc-1234", "4490.00", "LKR", "SECRET123");
        Assert.Equal(32, h1.Length);
        Assert.Equal(h1, h2);

        var w1 = PayHereService.ComputeWebhookMd5Sig("1211149", "CB-lifetime_1pc-1234", "4490.00", "LKR", "2", "SECRET123");
        var wWrong = PayHereService.ComputeWebhookMd5Sig("1211149", "CB-lifetime_1pc-1234", "4490.00", "LKR", "2", "WRONG");
        Assert.NotEqual(w1, wWrong);
    }
}
