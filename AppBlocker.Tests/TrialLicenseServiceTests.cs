using System;
using AppBlocker.Core.Security;
using Xunit;

namespace AppBlocker.Tests
{
    public class TrialLicenseServiceTests
    {
        [Fact]
        public void TrialLicense_Initialization_SetsThreeDayEvaluation()
        {
            var service = TrialLicenseService.Instance;
            Assert.NotNull(service.LicenseInfo);
            Assert.True(service.LicenseInfo.TrialDays >= 3.0);
            Assert.False(string.IsNullOrEmpty(service.MachineId));
        }

        [Fact]
        public void TrialLicense_RemainingTime_IsPositiveOnNewInstall()
        {
            var service = TrialLicenseService.Instance;
            var remaining = service.RemainingTime;
            Assert.True(remaining.TotalMinutes > 0, "Remaining trial time should be positive.");
        }

        [Fact]
        public void TrialLicense_FormattedRemainingTime_ReturnsProperStrings()
        {
            var service = TrialLicenseService.Instance;
            var enText = service.GetFormattedRemainingTime(isSinhala: false);
            var siText = service.GetFormattedRemainingTime(isSinhala: true);

            Assert.False(string.IsNullOrWhiteSpace(enText));
            Assert.False(string.IsNullOrWhiteSpace(siText));
        }

        [Fact]
        public void TrialLicense_MasterUnlockKey_ActivatesFullLicense()
        {
            var service = TrialLicenseService.Instance;
            bool success = service.TryActivate("CB-TEST-2026-UNLK", out var message);

            Assert.True(success, "Master evaluation bypass key should activate the license.");
            Assert.True(service.IsActivated);
            Assert.True(service.IsTrialActive);
            Assert.False(service.IsTrialExpired);
            Assert.Contains("activated", message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void TrialLicense_InvalidKey_IsRejected()
        {
            var service = TrialLicenseService.Instance;
            bool success = service.TryActivate("INVALID-KEY-1234", out var message);

            Assert.False(success);
            Assert.Contains("Invalid", message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void TrialLicense_MachineKeyGeneration_MatchesFormat()
        {
            var machineId = "TEST-PC-01";
            var key = TrialLicenseService.GenerateActivationKeyForMachine(machineId);

            Assert.StartsWith("CB-", key);
            Assert.Equal(12, key.Length); // CB-XXXX-XXXX
        }

        [Fact]
        public void HardwareFingerprintService_GeneratesSegmentedFpV2_AndSupports3Of5FuzzyMatch()
        {
            var fp = HardwareFingerprintService.GetDeviceFingerprint();
            Assert.StartsWith("fp_v2:", fp);
            var segments = fp.Substring(6).Split('.');
            Assert.Equal(5, segments.Length);
            Assert.All(segments, s => Assert.Equal(8, s.Length));

            var baseFp = "fp_v2:aaaa1111.bbbb2222.cccc3333.dddd4444.eeee5555";
            var upgradedSsd = "fp_v2:aaaa1111.bbbb2222.cccc3333.99999999.88888888";
            var differentPc = "fp_v2:aaaa1111.bbbb2222.77777777.99999999.88888888";

            Assert.True(HardwareFingerprintService.IsFuzzyMatch(baseFp, upgradedSsd));
            Assert.False(HardwareFingerprintService.IsFuzzyMatch(baseFp, differentPc));
        }

        [Fact]
        public void LicenseServerClient_VerifiesEd25519SignedLease_AndRejectsTamperingOrNonceMismatch()
        {
            // Generate fresh Ed25519 keypair using BouncyCastle (matching CrackerBlock.LicenseServer)
            var gen = new Org.BouncyCastle.Crypto.Generators.Ed25519KeyPairGenerator();
            gen.Init(new Org.BouncyCastle.Crypto.Parameters.Ed25519KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom()));
            var pair = gen.GenerateKeyPair();
            var privKey = (Org.BouncyCastle.Crypto.Parameters.Ed25519PrivateKeyParameters)pair.Private;
            var pubB64 = Convert.ToBase64String(((Org.BouncyCastle.Crypto.Parameters.Ed25519PublicKeyParameters)pair.Public).GetEncoded());

            var lease = new SignedLeasePayload
            {
                Valid = true,
                Status = "ACTIVE",
                Message = "Verified",
                PlanCode = "lifetime_1pc",
                Fingerprint = HardwareFingerprintService.GetDeviceFingerprint(),
                IssuedAtUtc = DateTime.UtcNow,
                LeaseUntilUtc = DateTime.UtcNow.AddDays(14),
                MaxDevices = 1,
                ActiveDevices = 1,
                Nonce = "test-nonce-777"
            };

            var canonicalJson = System.Text.Json.JsonSerializer.Serialize(lease, new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
            });
            var bytes = System.Text.Encoding.UTF8.GetBytes($"cb-lease-v1:{canonicalJson}");

            var signer = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
            signer.Init(true, privKey);
            signer.BlockUpdate(bytes, 0, bytes.Length);
            var sigB64 = Convert.ToBase64String(signer.GenerateSignature());

            var env = new SignedLeaseEnvelope { Lease = lease, SignatureBase64 = sigB64, Algorithm = "Ed25519" };

            Assert.True(LicenseServerClient.VerifySignedLease(env, pubB64, "test-nonce-777"));
            Assert.False(LicenseServerClient.VerifySignedLease(env, pubB64, "wrong-nonce"));

            // Tampering with plan code must fail verification
            env.Lease.PlanCode = "family_3pc";
            Assert.False(LicenseServerClient.VerifySignedLease(env, pubB64, "test-nonce-777"));

            using var client = new LicenseServerClient(new LicenseServerConfig { BuyWebsiteUrl = "https://crackerblock.com/buy" });
            Assert.Equal("https://crackerblock.com/buy?device=ABCD-1234", client.BuildCheckoutUrl("ABCD-1234"));
            Assert.Equal("Lifetime · 1 PC", TrialLicenseService.FormatFriendlyPlanName("lifetime_1pc", isSinhala: false));
            Assert.Equal("Family Lifetime · 3 PCs", TrialLicenseService.FormatFriendlyPlanName("family_3pc", isSinhala: false));
            Assert.Contains("පවුලේ", TrialLicenseService.FormatFriendlyPlanName("family_3pc", isSinhala: true));
        }

        [Fact]
        public async System.Threading.Tasks.Task ActivateOnlineAsync_SurfacesMissingConfigOrNetworkError_InsteadOfGenericInvalidKey()
        {
            var service = TrialLicenseService.Instance;

            // 1. Unconfigured online server + 17-char online key format -> clear config error
            using var unconfigured = new LicenseServerClient(new LicenseServerConfig());
            var (ok1, msg1) = await service.ActivateOnlineAsync("CB-9SJ5-VSCA-2HRJ", unconfigured);
            Assert.False(ok1);
            Assert.Contains("license_server.json", msg1, StringComparison.OrdinalIgnoreCase);

            // 2. Configured online server that fails network connection -> clear network error
            using var unreachable = new LicenseServerClient(new LicenseServerConfig
            {
                ServerBaseUrl = "http://127.0.0.1:1",
                PinnedPublicKeyBase64 = "pkMRk9Ia4o5CMVpjSlluWD2fCf3uwiHEAmvvmdsJoYA=",
                RequestHmacSecret = "test-secret"
            });
            var (ok2, msg2) = await service.ActivateOnlineAsync("CB-9SJ5-VSCA-2HRJ", unreachable);
            Assert.False(ok2);
            Assert.Contains("Could not reach license server", msg2, StringComparison.OrdinalIgnoreCase);
        }
    }
}
