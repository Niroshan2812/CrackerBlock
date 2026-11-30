using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace AppBlocker.Core.Security
{
    public enum TrialStatus
    {
        Active = 0,
        Expired = 1,
        ClockTampered = 2,
        Activated = 3,
        Revoked = 4
    }

    public class TrialLicenseInfo
    {
        public DateTime InstallDateUtc { get; set; }
        public double TrialDays { get; set; } = 3.0;
        public DateTime ExpirationDateUtc { get; set; }
        public DateTime LastSeenUtc { get; set; }
        public bool IsActivated { get; set; }
        public bool IsRevoked { get; set; }
        public string? ActivationKey { get; set; }
        public string? PlanCode { get; set; }
        public string MachineId { get; set; } = string.Empty;
        public string HardwareFingerprint { get; set; } = string.Empty;
        public DateTime? LeaseUntilUtc { get; set; }
        public DateTime? LastHeartbeatUtc { get; set; }
        public SignedLeaseEnvelope? CachedSignedLease { get; set; }
        public string Signature { get; set; } = string.Empty;
    }

    public class TrialLicenseService
    {
        private static readonly Lazy<TrialLicenseService> _lazyInstance = new(() => new TrialLicenseService());
        public static TrialLicenseService Instance => _lazyInstance.Value;

        private const double DefaultTrialDays = 3.0; // 3 Days evaluation period
        private const string HmacKey = "CrackerBlock_Trial_HMAC_Key_99182";
        private const string SecretSalt = "CrackerBlock_Trial_HMAC_Secret_2026_x89f!";
        private const string ActivationSalt = "CB_SECRET_ACTIVATION_SALT_2026";
        private const string RegistrySubKey = @"Software\AppBlocker";

        // SHA-256 digests of master evaluation keys (prevents plaintext key extraction via binary strings inspection)
        private static readonly string[] MasterKeyDigests = new[]
        {
            "92884512B83EF8DB5B8F0B48F49F8DBBC7EB8F7ED2BBCBDC742E1C190F5F385F",
            "FDF6779714078811856E41B0DB9940B0EE1B1D3A8F47CAF46D05CE46EE9FECC6",
            "8DE9C0FCB17B3616A5B73DC994F484D67301D0C8B700E88527B1DF6C0352E9A7"
        };

        private readonly string _licenseFilePath;
        private readonly object _lock = new();
        private TrialLicenseInfo _info;

        public TrialLicenseInfo LicenseInfo
        {
            get
            {
                lock (_lock)
                {
                    return _info;
                }
            }
        }

        public TrialLicenseService()
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var dir = Path.Combine(programData, "AppBlocker");
            if (!Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); } catch { }
            }

            _licenseFilePath = Path.Combine(dir, "license.dat");
            _info = LoadOrCreateLicense();
        }

        public TrialStatus Status => GetCurrentStatus();

        public bool IsTrialActive => Status == TrialStatus.Active || Status == TrialStatus.Activated;
        public bool IsTrialExpired => Status == TrialStatus.Expired || Status == TrialStatus.ClockTampered || Status == TrialStatus.Revoked;
        public bool IsActivated => _info.IsActivated && !_info.IsRevoked;
        public string HardwareFingerprint => string.IsNullOrWhiteSpace(_info.HardwareFingerprint)
            ? HardwareFingerprintService.GetDeviceFingerprint()
            : _info.HardwareFingerprint;

        public TimeSpan RemainingTime
        {
            get
            {
                lock (_lock)
                {
                    if (_info.IsActivated) return TimeSpan.FromDays(3650); // Effectively lifetime
                    var now = DateTime.UtcNow;
                    return _info.ExpirationDateUtc > now ? _info.ExpirationDateUtc - now : TimeSpan.Zero;
                }
            }
        }

        public string MachineId => _info.MachineId;

        public TrialStatus GetCurrentStatus()
        {
            lock (_lock)
            {
                if (_info.IsRevoked)
                {
                    return TrialStatus.Revoked;
                }

                var now = DateTime.UtcNow;

                // Anti-tamper 1: Clock rollback check (more than 2 hours in the past)
                if (now < _info.LastSeenUtc - TimeSpan.FromHours(2))
                {
                    return TrialStatus.ClockTampered;
                }

                if (_info.IsActivated)
                {
                    // If activated via online License Server Ed25519 lease, enforce hardware fuzzy match, term expiry & 14-day offline lease grace
                    if (_info.CachedSignedLease != null)
                    {
                        var cfg = LicenseServerConfig.LoadDefault();
                        if (!string.IsNullOrWhiteSpace(cfg.PinnedPublicKeyBase64) &&
                            !LicenseServerClient.VerifySignedLease(_info.CachedSignedLease, cfg.PinnedPublicKeyBase64))
                        {
                            return TrialStatus.Revoked;
                        }

                        var currentFp = HardwareFingerprintService.GetDeviceFingerprint();
                        if (!string.IsNullOrWhiteSpace(_info.CachedSignedLease.Lease.Fingerprint) &&
                            !HardwareFingerprintService.IsFuzzyMatch(_info.CachedSignedLease.Lease.Fingerprint, currentFp))
                        {
                            return TrialStatus.Expired;
                        }

                        if (_info.CachedSignedLease.Lease.ExpiresAtUtc.HasValue && now >= _info.CachedSignedLease.Lease.ExpiresAtUtc.Value)
                        {
                            return TrialStatus.Expired;
                        }

                        if (_info.LeaseUntilUtc.HasValue && now >= _info.LeaseUntilUtc.Value)
                        {
                            return TrialStatus.Expired;
                        }
                    }

                    if (now > _info.LastSeenUtc)
                    {
                        _info.LastSeenUtc = now;
                        SaveLicenseToDiskAndRegistry();
                    }

                    return TrialStatus.Activated;
                }

                // Anti-tamper 2: Trial expiration check
                if (now >= _info.ExpirationDateUtc)
                {
                    return TrialStatus.Expired;
                }

                // Update last seen heartbeat if valid
                if (now > _info.LastSeenUtc)
                {
                    _info.LastSeenUtc = now;
                    SaveLicenseToDiskAndRegistry();
                }

                return TrialStatus.Active;
            }
        }

        public string GetFormattedRemainingTime(bool isSinhala)
        {
            var status = Status;

            if (status == TrialStatus.Activated)
            {
                var friendlyPlan = FormatFriendlyPlanName(_info.PlanCode, isSinhala);
                var planSuffix = string.IsNullOrWhiteSpace(friendlyPlan) ? string.Empty : $" ({friendlyPlan})";
                return isSinhala ? $"පූර්ණ බලපත්‍රය සක්‍රීයයි{planSuffix}" : $"Full License Active{planSuffix}";
            }

            if (status == TrialStatus.Revoked)
            {
                return isSinhala ? "බලපත්‍රය අවලංගු කර ඇත" : "License Revoked";
            }

            if (status == TrialStatus.ClockTampered)
            {
                return isSinhala ? "ඔරලෝසුව වෙනස් කර ඇත (අවලංගුයි)" : "Clock Tampered - Expired";
            }

            if (status == TrialStatus.Expired)
            {
                return isSinhala ? "පරීක්ෂණ කාලය අවසන්" : "Testing Period Expired";
            }

            var rem = RemainingTime;
            if (rem.TotalDays >= 1.0)
            {
                int days = (int)rem.TotalDays;
                int hours = rem.Hours;
                return isSinhala 
                    ? $"දින {days}, පැය {hours} ඉතිරිව ඇත"
                    : $"{days}d {hours}h remaining";
            }
            else
            {
                int hours = rem.Hours;
                int minutes = rem.Minutes;
                return isSinhala
                    ? $"පැය {hours}, මිනිත්තු {minutes} ඉතිරිව ඇත"
                    : $"{hours}h {minutes}m remaining";
            }
        }

        public static string FormatFriendlyPlanName(string? planCode, bool isSinhala)
        {
            if (string.IsNullOrWhiteSpace(planCode)) return string.Empty;

            return planCode.Trim().ToLowerInvariant() switch
            {
                "yearly_1pc"          => isSinhala ? "වසර 1 · 1 PC" : "1-Year · 1 PC",
                "lifetime_launch_1pc" => isSinhala ? "ජීවිත කාලීන · 1 PC" : "Lifetime Founder · 1 PC",
                "lifetime_1pc"        => isSinhala ? "ජීවිත කාලීන · 1 PC" : "Lifetime · 1 PC",
                "family_3pc"          => isSinhala ? "පවුලේ ජීවිත කාලීන · 3 PCs" : "Family Lifetime · 3 PCs",
                _                     => planCode.Trim()
            };
        }

        public bool TryActivate(string activationKey, out string message)
        {
            if (string.IsNullOrWhiteSpace(activationKey))
            {
                message = "Activation key cannot be empty.";
                return false;
            }

            var cleanKey = activationKey.Trim().ToUpperInvariant();

            lock (_lock)
            {
                // 1. Check Master Unlock Key SHA-256 Digests
                using var sha = SHA256.Create();
                var inputDigest = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(cleanKey)));
                foreach (var digest in MasterKeyDigests)
                {
                    if (string.Equals(inputDigest, digest, StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyActivation(cleanKey);
                        message = "Full license activated successfully with Master Evaluation Key!";
                        return true;
                    }
                }

                // 2. Check Algorithmic Machine-bound Key: CB-XXXX-XXXX
                var expectedMachineKey = GenerateActivationKeyForMachine(_info.MachineId);
                if (string.Equals(cleanKey, expectedMachineKey, StringComparison.OrdinalIgnoreCase))
                {
                    ApplyActivation(cleanKey);
                    message = "Full license activated successfully for this device!";
                    return true;
                }

                message = "Invalid activation key. Please check the key and try again.";
                return false;
            }
        }

        public static string GenerateActivationKeyForMachine(string machineId)
        {
            var raw = $"{machineId.Trim().ToUpperInvariant()}_{ActivationSalt}";
            using var sha = SHA256.Create();
            var hash = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(raw)));
            // Format: CB-1234-5678
            return $"CB-{hash[..4]}-{hash.Substring(4, 4)}";
        }

        public static string GetCurrentMachineId()
        {
            try
            {
                var raw = $"{Environment.MachineName}_{Environment.OSVersion.VersionString}";
                using var sha = SHA256.Create();
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
                var hex = Convert.ToHexString(bytes);
                return $"{hex[..4]}-{hex.Substring(4, 4)}";
            }
            catch
            {
                return "CB-DEV-0001";
            }
        }

        public async System.Threading.Tasks.Task<(bool Success, string Message)> ActivateOnlineAsync(
            string activationKey,
            LicenseServerClient? customClient = null,
            System.Threading.CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(activationKey))
            {
                return (false, "Activation key cannot be empty.");
            }

            var cleanKey = activationKey.Trim().ToUpperInvariant();
            var client = customClient ?? new LicenseServerClient();
            var shouldDispose = customClient == null;

            try
            {
                if (client.Config.IsOnlineSyncConfigured)
                {
                    var fp = HardwareFingerprintService.GetDeviceFingerprint();
                    var result = await client.ActivateAsync(cleanKey, fp, Environment.MachineName, ct);

                    if (result.NetworkSucceeded)
                    {
                        if (!result.SignatureVerified || result.Envelope == null)
                        {
                            return (false, string.IsNullOrWhiteSpace(result.ErrorMessage)
                                ? "Failed to verify license server cryptographic signature."
                                : result.ErrorMessage);
                        }

                        var lease = result.Envelope.Lease;
                        if (lease.Valid)
                        {
                            ApplySignedOnlineLease(cleanKey, fp, result.Envelope);
                            return (true, string.IsNullOrWhiteSpace(lease.Message)
                                ? $"Full license activated ({lease.PlanCode})!"
                                : lease.Message);
                        }

                        return (false, string.IsNullOrWhiteSpace(lease.Message)
                            ? $"Activation denied ({lease.Status})."
                            : lease.Message);
                    }

                    // Network failed while online server is configured: still allow local offline
                    // master/machine keys, but otherwise surface the real network error instead of
                    // masking it behind "Invalid activation key".
                    if (TryActivate(cleanKey, out var offlineOkMsg))
                    {
                        return (true, offlineOkMsg);
                    }

                    var netErr = string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "Network error"
                        : result.ErrorMessage;
                    return (false, $"Could not reach license server: {netErr}");
                }
            }
            finally
            {
                if (shouldDispose) client.Dispose();
            }

            // Online server is not configured: try local evaluation/machine-bound offline keys
            var ok = TryActivate(cleanKey, out var msg);
            if (!ok)
            {
                if (!string.IsNullOrWhiteSpace(client.Config.LoadError))
                {
                    return (false, $"License server config error: {client.Config.LoadError}");
                }

                // Online server keys use 17-char format CB-XXXX-XXXX-XXXX (3 dashes)
                if (cleanKey.Length == 17 && cleanKey.StartsWith("CB-", StringComparison.Ordinal))
                {
                    return (false, "Online license server is not configured (license_server.json missing or incomplete).");
                }
            }

            return (ok, msg);
        }

        public async System.Threading.Tasks.Task<(bool Synced, string Status, string Message)> SyncHeartbeatAsync(
            LicenseServerClient? customClient = null,
            System.Threading.CancellationToken ct = default)
        {
            string? key;
            bool hasSignedLease;
            lock (_lock)
            {
                key = _info.ActivationKey;
                hasSignedLease = _info.CachedSignedLease != null;
            }

            if (string.IsNullOrWhiteSpace(key) || !hasSignedLease)
            {
                return (false, "SKIPPED", "No online-activated license present.");
            }

            var client = customClient ?? new LicenseServerClient();
            var shouldDispose = customClient == null;

            try
            {
                if (!client.Config.IsOnlineSyncConfigured)
                {
                    return (false, "OFFLINE_MODE", "License server not configured.");
                }

                var fp = HardwareFingerprintService.GetDeviceFingerprint();
                var result = await client.HeartbeatAsync(key, fp, "2.0.0", ct);

                if (!result.NetworkSucceeded)
                {
                    return (false, "OFFLINE_GRACE", $"Offline grace active: {result.ErrorMessage}");
                }

                if (!result.SignatureVerified || result.Envelope == null)
                {
                    return (false, "SIGNATURE_INVALID", result.ErrorMessage);
                }

                var lease = result.Envelope.Lease;
                if (lease.Valid)
                {
                    ApplySignedOnlineLease(key, fp, result.Envelope);
                    return (true, "ACTIVE", lease.Message);
                }

                if (string.Equals(lease.Status, "REVOKED", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_lock)
                    {
                        _info.IsRevoked = true;
                        _info.IsActivated = false;
                        _info.CachedSignedLease = result.Envelope;
                        _info.LastHeartbeatUtc = DateTime.UtcNow;
                        _info.Signature = ComputeSignature(_info.InstallDateUtc, _info.ExpirationDateUtc, _info.TrialDays, _info.IsActivated, _info.MachineId);
                        SaveLicenseToDiskAndRegistry();
                    }
                    return (true, "REVOKED", lease.Message);
                }

                if (string.Equals(lease.Status, "EXPIRED", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(lease.Status, "FINGERPRINT_MISMATCH", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_lock)
                    {
                        _info.IsActivated = false;
                        _info.CachedSignedLease = result.Envelope;
                        _info.LastHeartbeatUtc = DateTime.UtcNow;
                        _info.Signature = ComputeSignature(_info.InstallDateUtc, _info.ExpirationDateUtc, _info.TrialDays, _info.IsActivated, _info.MachineId);
                        SaveLicenseToDiskAndRegistry();
                    }
                    return (true, lease.Status, lease.Message);
                }

                return (false, lease.Status, lease.Message);
            }
            finally
            {
                if (shouldDispose) client.Dispose();
            }
        }

        public async System.Threading.Tasks.Task<(bool Success, string Message)> DeactivateOnlineAsync(
            LicenseServerClient? customClient = null,
            System.Threading.CancellationToken ct = default)
        {
            string? key;
            lock (_lock)
            {
                key = _info.ActivationKey;
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                return (false, "No active license key on this device.");
            }

            var client = customClient ?? new LicenseServerClient();
            var shouldDispose = customClient == null;

            try
            {
                if (client.Config.IsOnlineSyncConfigured)
                {
                    var fp = HardwareFingerprintService.GetDeviceFingerprint();
                    var result = await client.DeactivateAsync(key, fp, ct);
                    if (!result.NetworkSucceeded)
                    {
                        return (false, $"Cannot reach license server to release device slot: {result.ErrorMessage}");
                    }

                    if (!result.SignatureVerified || result.Envelope == null)
                    {
                        return (false, "Failed to verify license server deactivation response.");
                    }

                    if (!string.Equals(result.Envelope.Lease.Status, "DEACTIVATED", StringComparison.OrdinalIgnoreCase))
                    {
                        return (false, result.Envelope.Lease.Message);
                    }
                }

                lock (_lock)
                {
                    _info.IsActivated = false;
                    _info.IsRevoked = false;
                    _info.ActivationKey = null;
                    _info.PlanCode = null;
                    _info.CachedSignedLease = null;
                    _info.LeaseUntilUtc = null;
                    _info.Signature = ComputeSignature(_info.InstallDateUtc, _info.ExpirationDateUtc, _info.TrialDays, _info.IsActivated, _info.MachineId);
                    SaveLicenseToDiskAndRegistry();
                }

                return (true, "Device deactivated! You can now activate your license key on another PC.");
            }
            finally
            {
                if (shouldDispose) client.Dispose();
            }
        }

        private void ApplySignedOnlineLease(string key, string fingerprint, SignedLeaseEnvelope envelope)
        {
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                _info.IsActivated = true;
                _info.IsRevoked = false;
                _info.ActivationKey = key;
                _info.PlanCode = envelope.Lease.PlanCode;
                _info.HardwareFingerprint = fingerprint;
                _info.LeaseUntilUtc = envelope.Lease.LeaseUntilUtc ?? now.AddDays(14);
                _info.LastHeartbeatUtc = now;
                _info.LastSeenUtc = now;
                _info.CachedSignedLease = envelope;
                if (envelope.Lease.ExpiresAtUtc.HasValue)
                {
                    _info.ExpirationDateUtc = envelope.Lease.ExpiresAtUtc.Value;
                }
                _info.Signature = ComputeSignature(_info.InstallDateUtc, _info.ExpirationDateUtc, _info.TrialDays, _info.IsActivated, _info.MachineId);
                SaveLicenseToDiskAndRegistry();
            }
        }

        private void ApplyActivation(string key)
        {
            _info.IsActivated = true;
            _info.IsRevoked = false;
            _info.ActivationKey = key;
            _info.HardwareFingerprint = HardwareFingerprintService.GetDeviceFingerprint();
            _info.Signature = ComputeSignature(_info.InstallDateUtc, _info.ExpirationDateUtc, _info.TrialDays, _info.IsActivated, _info.MachineId);
            SaveLicenseToDiskAndRegistry();
        }

        private TrialLicenseInfo LoadOrCreateLicense()
        {
            lock (_lock)
            {
                var machineId = GetCurrentMachineId();

                // 1. Try load from file
                if (File.Exists(_licenseFilePath))
                {
                    try
                    {
                        var json = File.ReadAllText(_licenseFilePath);
                        var loaded = JsonSerializer.Deserialize<TrialLicenseInfo>(json);
                        if (loaded != null && ValidateSignature(loaded))
                        {
                            return loaded;
                        }
                    }
                    catch
                    {
                        // File corrupted or tampered
                    }
                }

                // 2. Try load from Registry Backup if file was deleted to prevent trial reset
                var regInstallDate = ReadRegistryInstallDate();
                if (regInstallDate.HasValue)
                {
                    var recovered = new TrialLicenseInfo
                    {
                        InstallDateUtc = regInstallDate.Value,
                        TrialDays = DefaultTrialDays,
                        ExpirationDateUtc = regInstallDate.Value.AddDays(DefaultTrialDays),
                        LastSeenUtc = DateTime.UtcNow,
                        IsActivated = false,
                        MachineId = machineId
                    };
                    recovered.Signature = ComputeSignature(recovered.InstallDateUtc, recovered.ExpirationDateUtc, recovered.TrialDays, recovered.IsActivated, recovered.MachineId);
                    SaveLicense(recovered);
                    return recovered;
                }

                // 3. New Installation: Initialize 3-Day Evaluation
                var now = DateTime.UtcNow;
                var newLicense = new TrialLicenseInfo
                {
                    InstallDateUtc = now,
                    TrialDays = DefaultTrialDays,
                    ExpirationDateUtc = now.AddDays(DefaultTrialDays),
                    LastSeenUtc = now,
                    IsActivated = false,
                    MachineId = machineId
                };
                newLicense.Signature = ComputeSignature(newLicense.InstallDateUtc, newLicense.ExpirationDateUtc, newLicense.TrialDays, newLicense.IsActivated, newLicense.MachineId);

                SaveLicense(newLicense);
                WriteRegistryInstallDate(newLicense.InstallDateUtc);

                return newLicense;
            }
        }

        private void SaveLicenseToDiskAndRegistry()
        {
            SaveLicense(_info);
            WriteRegistryInstallDate(_info.InstallDateUtc);
        }

        private void SaveLicense(TrialLicenseInfo info)
        {
            try
            {
                var dir = Path.GetDirectoryName(_licenseFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var json = JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_licenseFilePath, json);
            }
            catch
            {
                // Silently ignore disk write issues
            }
        }

        private static bool ValidateSignature(TrialLicenseInfo info)
        {
            var expected = ComputeSignature(info.InstallDateUtc, info.ExpirationDateUtc, info.TrialDays, info.IsActivated, info.MachineId);
            return string.Equals(expected, info.Signature, StringComparison.OrdinalIgnoreCase);
        }

        private static string ComputeSignature(DateTime installDate, DateTime expireDate, double days, bool activated, string machineId)
        {
            var raw = $"{installDate:O}|{expireDate:O}|{days}|{activated}|{machineId}|{SecretSalt}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(HmacKey));
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(raw)));
        }

        private static DateTime? ReadRegistryInstallDate()
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    // 1. Check machine-wide HKLM first (protected against standard user deletion)
                    try
                    {
                        using var hklmKey = Registry.LocalMachine.OpenSubKey(RegistrySubKey, false);
                        var hklmVal = hklmKey?.GetValue("InstallDateUtc") as string;
                        if (!string.IsNullOrEmpty(hklmVal) && DateTime.TryParse(hklmVal, out var parsedHklm))
                        {
                            return parsedHklm.ToUniversalTime();
                        }
                    }
                    catch { }

                    // 2. Fallback to HKCU
                    using var key = Registry.CurrentUser.OpenSubKey(RegistrySubKey, false);
                    var val = key?.GetValue("InstallDateUtc") as string;
                    if (!string.IsNullOrEmpty(val) && DateTime.TryParse(val, out var parsed))
                    {
                        return parsed.ToUniversalTime();
                    }
                }
            }
            catch { }
            return null;
        }

        private static void WriteRegistryInstallDate(DateTime installDate)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    var iso = installDate.ToString("O");
                    try
                    {
                        using var hklmKey = Registry.LocalMachine.CreateSubKey(RegistrySubKey, true);
                        hklmKey?.SetValue("InstallDateUtc", iso);
                    }
                    catch { }

                    using var key = Registry.CurrentUser.CreateSubKey(RegistrySubKey, true);
                    key?.SetValue("InstallDateUtc", iso);
                }
            }
            catch { }
        }
    }
}
