using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace AppBlocker.Core.Security
{
    public sealed class LicenseServerConfig
    {
        /// <summary>
        /// Stealth License Server base URL (e.g., https://sync.crackerblock.com).
        /// Leave empty for offline-only/local development builds.
        /// </summary>
        public string ServerBaseUrl { get; set; } = string.Empty;

        /// <summary>
        /// Pinned 32-byte Ed25519 Public Key (Base64) from CrackerBlock.LicenseServer (/admin/public-key).
        /// Safe to embed in client builds — verifies server responses and offline leases without allowing forgery.
        /// </summary>
        public string PinnedPublicKeyBase64 { get; set; } = string.Empty;

        /// <summary>
        /// Client request envelope HMAC secret matching CB_REQUEST_HMAC_SECRET on the License Server.
        /// </summary>
        public string RequestHmacSecret { get; set; } = string.Empty;

        /// <summary>
        /// Public checkout website URL opened in the user's real browser when clicking "Buy / Upgrade License".
        /// </summary>
        public string BuyWebsiteUrl { get; set; } = "https://crackerblock.com/buy";

        [System.Text.Json.Serialization.JsonIgnore]
        public string? LoadedFromPath { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string? LoadError { get; set; }

        public bool IsOnlineSyncConfigured =>
            !string.IsNullOrWhiteSpace(ServerBaseUrl) &&
            !string.IsNullOrWhiteSpace(PinnedPublicKeyBase64) &&
            !string.IsNullOrWhiteSpace(RequestHmacSecret);

        public static LicenseServerConfig LoadDefault()
        {
            var config = new LicenseServerConfig();

            // 1. Search candidate license_server.json paths in priority order:
            //    a) %ProgramData%\AppBlocker\license_server.json (machine-wide override)
            //    b) <AppBaseDir>\license_server.json (alongside Dashboard/Service EXE)
            //    c) <AppBaseDir>\..\license_server.json (Release_v2.0 root folder)
            var candidates = new[]
            {
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "AppBlocker",
                    "license_server.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "license_server.json"),
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "license_server.json"))
            };

            var readOpts = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };

            foreach (var cfgPath in candidates)
            {
                try
                {
                    if (!File.Exists(cfgPath)) continue;

                    var rawText = File.ReadAllText(cfgPath, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                    var loaded = JsonSerializer.Deserialize<LicenseServerConfig>(rawText, readOpts);
                    if (loaded != null)
                    {
                        loaded.ServerBaseUrl = (loaded.ServerBaseUrl ?? string.Empty).Trim();
                        loaded.PinnedPublicKeyBase64 = (loaded.PinnedPublicKeyBase64 ?? string.Empty).Trim();
                        loaded.RequestHmacSecret = (loaded.RequestHmacSecret ?? string.Empty).Trim();
                        loaded.BuyWebsiteUrl = string.IsNullOrWhiteSpace(loaded.BuyWebsiteUrl)
                            ? "https://crackerblock.com/buy"
                            : loaded.BuyWebsiteUrl.Trim();
                        loaded.LoadedFromPath = cfgPath;
                        config = loaded;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    config.LoadError = $"Failed to parse {Path.GetFileName(cfgPath)}: {ex.Message}";
                }
            }

            // 2. Environment variable overrides (convenient for testing/staging against EC2 or localhost)
            var envUrl = Environment.GetEnvironmentVariable("CB_LICENSE_SERVER_URL");
            var envPub = Environment.GetEnvironmentVariable("CB_LICENSE_PUBLIC_KEY_B64");
            var envHmac = Environment.GetEnvironmentVariable("CB_LICENSE_HMAC_SECRET");
            var envBuy = Environment.GetEnvironmentVariable("CB_BUY_WEBSITE_URL");

            if (!string.IsNullOrWhiteSpace(envUrl)) config.ServerBaseUrl = envUrl.Trim();
            if (!string.IsNullOrWhiteSpace(envPub)) config.PinnedPublicKeyBase64 = envPub.Trim();
            if (!string.IsNullOrWhiteSpace(envHmac)) config.RequestHmacSecret = envHmac.Trim();
            if (!string.IsNullOrWhiteSpace(envBuy)) config.BuyWebsiteUrl = envBuy.Trim();

            return config;
        }
    }

    public sealed class SignedLeasePayload
    {
        public bool Valid { get; set; }
        public string Status { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public string PlanCode { get; set; } = string.Empty;
        public string Fingerprint { get; set; } = string.Empty;
        public DateTime IssuedAtUtc { get; set; }
        public DateTime? ExpiresAtUtc { get; set; }
        public DateTime? LeaseUntilUtc { get; set; }
        public int MaxDevices { get; set; }
        public int ActiveDevices { get; set; }
        public string Nonce { get; set; } = string.Empty;
    }

    public sealed class SignedLeaseEnvelope
    {
        public SignedLeasePayload Lease { get; set; } = new();
        public string SignatureBase64 { get; set; } = string.Empty;
        public string Algorithm { get; set; } = "Ed25519";
    }

    public sealed class LicenseServerCallResult
    {
        public bool NetworkSucceeded { get; set; }
        public bool SignatureVerified { get; set; }
        public SignedLeaseEnvelope? Envelope { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    public sealed class AppReleasePayload
    {
        public string LatestVersion { get; set; } = string.Empty;
        public bool UpdateAvailable { get; set; }
        public string ReleaseNotes { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public bool IsMandatory { get; set; }
        public DateTime PublishedAtUtc { get; set; }
        public string Nonce { get; set; } = string.Empty;
    }

    public sealed class SignedUpdateEnvelope
    {
        public AppReleasePayload Release { get; set; } = new();
        public string SignatureBase64 { get; set; } = string.Empty;
        public string Algorithm { get; set; } = "Ed25519";
    }

    public sealed class UpdateCheckResult
    {
        public bool Success { get; set; }
        public bool SignatureVerified { get; set; }
        public AppReleasePayload? Release { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// Signed HTTP client communicating with CrackerBlock.LicenseServer (/cb/v1/activate, /cb/v1/hb, /cb/v1/deactivate).
    /// Verifies every server response against the pinned Ed25519 public key and anti-replay nonce.
    /// </summary>
    public sealed class LicenseServerClient : IDisposable
    {
        private static readonly JsonSerializerOptions CanonicalJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };

        private static readonly JsonSerializerOptions ReadJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly HttpClient _http;
        private readonly bool _ownsHttpClient;

        public LicenseServerConfig Config { get; }

        public LicenseServerClient(LicenseServerConfig? config = null, HttpClient? httpClient = null)
        {
            Config = config ?? LicenseServerConfig.LoadDefault();
            if (httpClient != null)
            {
                _http = httpClient;
                _ownsHttpClient = false;
            }
            else
            {
                // Always bypass Windows system proxy (UseProxy = false) so license activation and
                // heartbeats connect directly over TLS and never loop through CrackerBlock's own
                // local HTTPS filtering proxy (127.0.0.1:18888).
                var handler = new HttpClientHandler
                {
                    UseProxy = false
                };
                _http = new HttpClient(handler, disposeHandler: true)
                {
                    Timeout = TimeSpan.FromSeconds(15)
                };
                _ownsHttpClient = true;
            }
        }

        public string BuildCheckoutUrl(string machineId)
        {
            var baseBuy = string.IsNullOrWhiteSpace(Config.BuyWebsiteUrl)
                ? "https://crackerblock.com/buy"
                : Config.BuyWebsiteUrl.TrimEnd('/');
            var separator = baseBuy.Contains('?') ? "&" : "?";
            return $"{baseBuy}{separator}device={Uri.EscapeDataString(machineId ?? string.Empty)}";
        }

        public Task<LicenseServerCallResult> ActivateAsync(string licenseKey, string fingerprint, string deviceName, CancellationToken ct = default)
        {
            var nonce = Guid.NewGuid().ToString("N");
            var body = new
            {
                licenseKey = licenseKey.Trim(),
                fingerprint = fingerprint.Trim(),
                deviceName = string.IsNullOrWhiteSpace(deviceName) ? Environment.MachineName : deviceName.Trim(),
                nonce
            };
            return SendSignedPostAsync("/cb/v1/activate", body, nonce, ct);
        }

        public Task<LicenseServerCallResult> HeartbeatAsync(string licenseKey, string fingerprint, string appVersion = "2.0.0", CancellationToken ct = default)
        {
            var nonce = Guid.NewGuid().ToString("N");
            var body = new
            {
                licenseKey = licenseKey.Trim(),
                fingerprint = fingerprint.Trim(),
                nonce,
                appVersion
            };
            return SendSignedPostAsync("/cb/v1/hb", body, nonce, ct);
        }

        public Task<LicenseServerCallResult> DeactivateAsync(string licenseKey, string fingerprint, CancellationToken ct = default)
        {
            var nonce = Guid.NewGuid().ToString("N");
            var body = new
            {
                licenseKey = licenseKey.Trim(),
                fingerprint = fingerprint.Trim(),
                nonce
            };
            return SendSignedPostAsync("/cb/v1/deactivate", body, nonce, ct);
        }

        public async Task<(bool Success, string Message)> SubmitFeedbackAsync(
            string category,
            string message,
            string? contactEmail,
            string appVersion,
            string deviceId,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return (false, "Feedback message cannot be empty.");
            }

            if (!Config.IsOnlineSyncConfigured)
            {
                return (false, "Online server is not configured (license_server.json missing).");
            }

            try
            {
                const string path = "/cb/v1/feedback";
                var payload = new
                {
                    category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(),
                    message = message.Trim(),
                    contactEmail = string.IsNullOrWhiteSpace(contactEmail) ? null : contactEmail.Trim(),
                    appVersion = string.IsNullOrWhiteSpace(appVersion) ? "2.0.0" : appVersion.Trim(),
                    deviceId = string.IsNullOrWhiteSpace(deviceId) ? "unknown" : deviceId.Trim(),
                    osVersion = Environment.OSVersion.VersionString
                };

                var rawJson = JsonSerializer.Serialize(payload, CanonicalJsonOptions);
                var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                var sig = ComputeRequestHmac("POST", path, ts, rawJson, Config.RequestHmacSecret);

                using var req = new HttpRequestMessage(HttpMethod.Post, Config.ServerBaseUrl.TrimEnd('/') + path)
                {
                    Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
                };
                req.Headers.Add("X-CB-Timestamp", ts);
                req.Headers.Add("X-CB-Signature", sig);

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    return (false, $"Feedback server rejected request (HTTP {(int)resp.StatusCode}).");
                }

                return (true, "Thank you! Your feedback was delivered securely.");
            }
            catch (Exception ex)
            {
                var detail = ex.InnerException != null ? $"{ex.Message} ({ex.InnerException.Message})" : ex.Message;
                return (false, $"Could not send feedback: {detail}");
            }
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken ct = default)
        {
            if (!Config.IsOnlineSyncConfigured)
            {
                return new UpdateCheckResult { Success = false, ErrorMessage = "Update server is not configured." };
            }

            try
            {
                const string path = "/cb/v1/update-check";
                var nonce = Guid.NewGuid().ToString("N");
                var payload = new
                {
                    currentVersion = string.IsNullOrWhiteSpace(currentVersion) ? "2.0.0" : currentVersion.Trim(),
                    nonce
                };

                var rawJson = JsonSerializer.Serialize(payload, CanonicalJsonOptions);
                var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                var sig = ComputeRequestHmac("POST", path, ts, rawJson, Config.RequestHmacSecret);

                using var req = new HttpRequestMessage(HttpMethod.Post, Config.ServerBaseUrl.TrimEnd('/') + path)
                {
                    Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
                };
                req.Headers.Add("X-CB-Timestamp", ts);
                req.Headers.Add("X-CB-Signature", sig);

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult { Success = false, ErrorMessage = $"Update check rejected (HTTP {(int)resp.StatusCode})." };
                }

                var respJson = await resp.Content.ReadAsStringAsync(ct);
                var envelope = JsonSerializer.Deserialize<SignedUpdateEnvelope>(respJson, ReadJsonOptions);
                if (envelope?.Release == null)
                {
                    return new UpdateCheckResult { Success = false, ErrorMessage = "Malformed update server response." };
                }

                bool verified = VerifySignedUpdate(envelope, Config.PinnedPublicKeyBase64, nonce);
                return new UpdateCheckResult
                {
                    Success = verified,
                    SignatureVerified = verified,
                    Release = verified ? envelope.Release : null,
                    ErrorMessage = verified ? string.Empty : "Cryptographic Ed25519 signature verification failed for update manifest!"
                };
            }
            catch (Exception ex)
            {
                var detail = ex.InnerException != null ? $"{ex.Message} ({ex.InnerException.Message})" : ex.Message;
                return new UpdateCheckResult { Success = false, ErrorMessage = detail };
            }
        }

        public static bool VerifySignedUpdate(SignedUpdateEnvelope? envelope, string pinnedPublicKeyBase64, string? expectedNonce = null)
        {
            if (envelope?.Release == null ||
                string.IsNullOrWhiteSpace(envelope.SignatureBase64) ||
                string.IsNullOrWhiteSpace(pinnedPublicKeyBase64))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(expectedNonce) &&
                !string.Equals(envelope.Release.Nonce, expectedNonce, StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                var pubBytes = Convert.FromBase64String(pinnedPublicKeyBase64.Trim());
                var sigBytes = Convert.FromBase64String(envelope.SignatureBase64.Trim());
                var canonicalJson = JsonSerializer.Serialize(envelope.Release, CanonicalJsonOptions);
                var canonicalBytes = Encoding.UTF8.GetBytes($"cb-release-v1:{canonicalJson}");

                var pubKey = new Ed25519PublicKeyParameters(pubBytes, 0);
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

        private async Task<LicenseServerCallResult> SendSignedPostAsync(string path, object payload, string expectedNonce, CancellationToken ct)
        {
            if (!Config.IsOnlineSyncConfigured)
            {
                return new LicenseServerCallResult
                {
                    NetworkSucceeded = false,
                    ErrorMessage = "Online license server is not configured."
                };
            }

            try
            {
                var rawJson = JsonSerializer.Serialize(payload, CanonicalJsonOptions);
                var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                var sig = ComputeRequestHmac("POST", path, ts, rawJson, Config.RequestHmacSecret);

                var fullUrl = Config.ServerBaseUrl.TrimEnd('/') + path;
                using var req = new HttpRequestMessage(HttpMethod.Post, fullUrl)
                {
                    Content = new StringContent(rawJson, Encoding.UTF8, "application/json")
                };
                req.Headers.Add("X-CB-Timestamp", ts);
                req.Headers.Add("X-CB-Signature", sig);

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    return new LicenseServerCallResult
                    {
                        NetworkSucceeded = true,
                        SignatureVerified = false,
                        ErrorMessage = $"License server rejected request (HTTP {(int)resp.StatusCode})."
                    };
                }

                var respJson = await resp.Content.ReadAsStringAsync(ct);
                var envelope = JsonSerializer.Deserialize<SignedLeaseEnvelope>(respJson, ReadJsonOptions);
                if (envelope == null || envelope.Lease == null)
                {
                    return new LicenseServerCallResult
                    {
                        NetworkSucceeded = true,
                        SignatureVerified = false,
                        ErrorMessage = "Malformed license server response."
                    };
                }

                bool verified = VerifySignedLease(envelope, Config.PinnedPublicKeyBase64, expectedNonce);
                return new LicenseServerCallResult
                {
                    NetworkSucceeded = true,
                    SignatureVerified = verified,
                    Envelope = envelope,
                    ErrorMessage = verified ? string.Empty : "Cryptographic Ed25519 signature or anti-replay nonce verification failed!"
                };
            }
            catch (Exception ex)
            {
                var detail = ex.InnerException != null
                    ? $"{ex.Message} ({ex.InnerException.Message})"
                    : ex.Message;
                return new LicenseServerCallResult
                {
                    NetworkSucceeded = false,
                    SignatureVerified = false,
                    ErrorMessage = detail
                };
            }
        }

        public static string ComputeRequestHmac(string method, string path, string unixTimestamp, string rawBody, string secret)
        {
            var canonical = $"{method.ToUpperInvariant()}\n{path}\n{unixTimestamp}\n{rawBody}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(canonical)));
        }

        /// <summary>
        /// Verifies the Ed25519 signature on a SignedLeaseEnvelope against the pinned 32-byte public key.
        /// Matches CrackerBlock.LicenseServer.Crypto.Ed25519LicenseSigner.SerializeCanonical byte-for-byte.
        /// </summary>
        public static bool VerifySignedLease(SignedLeaseEnvelope? envelope, string pinnedPublicKeyBase64, string? expectedNonce = null)
        {
            if (envelope?.Lease == null ||
                string.IsNullOrWhiteSpace(envelope.SignatureBase64) ||
                string.IsNullOrWhiteSpace(pinnedPublicKeyBase64))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(expectedNonce) &&
                !string.Equals(envelope.Lease.Nonce, expectedNonce, StringComparison.Ordinal))
            {
                return false;
            }

            try
            {
                var pubBytes = Convert.FromBase64String(pinnedPublicKeyBase64.Trim());
                var sigBytes = Convert.FromBase64String(envelope.SignatureBase64.Trim());
                var canonicalJson = JsonSerializer.Serialize(envelope.Lease, CanonicalJsonOptions);
                var canonicalBytes = Encoding.UTF8.GetBytes($"cb-lease-v1:{canonicalJson}");

                var pubKey = new Ed25519PublicKeyParameters(pubBytes, 0);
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

        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _http.Dispose();
            }
        }
    }
}
