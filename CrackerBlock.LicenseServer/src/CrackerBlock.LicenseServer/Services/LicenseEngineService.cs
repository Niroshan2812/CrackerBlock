using CrackerBlock.LicenseServer.Configuration;
using CrackerBlock.LicenseServer.Crypto;
using CrackerBlock.LicenseServer.Data;
using CrackerBlock.LicenseServer.Models;

namespace CrackerBlock.LicenseServer.Services;

public sealed class LicenseEngineService
{
    private readonly EncryptedLicenseRepository _repo;
    private readonly KeyHasher _keyHasher;
    private readonly Ed25519LicenseSigner _signer;
    private readonly ServerOptions _options;

    public LicenseEngineService(
        EncryptedLicenseRepository repo,
        KeyHasher keyHasher,
        Ed25519LicenseSigner signer,
        ServerOptions options)
    {
        _repo = repo;
        _keyHasher = keyHasher;
        _signer = signer;
        _options = options;
    }

    public AdminCreateLicenseResponse IssueLicense(AdminCreateLicenseRequest req)
    {
        var plan = _repo.GetPlan(req.PlanCode)
            ?? throw new InvalidOperationException($"Unknown plan code '{req.PlanCode}'.");

        var rawKey = KeyHasher.GenerateLicenseKey();
        var hash = _keyHasher.ComputeKeyHash(rawKey);
        var prefix = KeyHasher.ExtractPrefix(rawKey);
        var now = DateTime.UtcNow;

        int? durationDays = req.CustomDurationDays ?? plan.DurationDays;
        int maxDevices = req.CustomMaxDevices ?? plan.MaxDevices;
        DateTime? expiresAt = durationDays.HasValue ? now.AddDays(durationDays.Value) : null;

        var record = new LicenseRecord(
            Id: Guid.NewGuid().ToString("N"),
            KeyHash: hash,
            KeyPrefix: prefix,
            PlanCode: plan.Code,
            CustomerEmail: req.CustomerEmail.Trim(),
            Status: "ACTIVE",
            MaxDevices: maxDevices,
            TransfersUsed: 0,
            ExpiresAtUtc: expiresAt,
            CreatedAtUtc: now,
            Notes: req.Notes);

        _repo.CreateLicense(record);

        return new AdminCreateLicenseResponse(
            record.Id,
            rawKey,
            record.KeyPrefix,
            record.PlanCode,
            record.ExpiresAtUtc,
            record.MaxDevices);
    }

    public SignedLeaseEnvelope Activate(ActivateRequest req)
    {
        var now = DateTime.UtcNow;
        var nonce = req.Nonce ?? string.Empty;

        if (string.IsNullOrWhiteSpace(req.LicenseKey) || !FingerprintMatcher.IsValidFormat(req.Fingerprint))
        {
            return SignFailure("INVALID_REQUEST", "License key and valid hardware fingerprint are required.", req.Fingerprint ?? "", nonce, now);
        }

        var keyHash = _keyHasher.ComputeKeyHash(req.LicenseKey);
        var license = _repo.GetLicenseByHash(keyHash);
        if (license == null)
        {
            return SignFailure("INVALID_KEY", "License key not recognized.", req.Fingerprint, nonce, now);
        }

        if (!string.Equals(license.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return SignFailure(license.Status, $"License is currently {license.Status}.", req.Fingerprint, nonce, now, license);
        }

        if (license.ExpiresAtUtc.HasValue && now >= license.ExpiresAtUtc.Value)
        {
            _repo.UpdateLicenseStatus(license.Id, "EXPIRED");
            return SignFailure("EXPIRED", "License term has expired.", req.Fingerprint, nonce, now, license);
        }

        var activeDevices = _repo.GetActiveActivations(license.Id);
        var existingMatch = activeDevices.FirstOrDefault(a => FingerprintMatcher.IsMatch(a.Fingerprint, req.Fingerprint));

        if (existingMatch != null)
        {
            _repo.TouchActivationHeartbeat(existingMatch.Id, req.Fingerprint.Trim(), now);
            return SignSuccess(license, req.Fingerprint.Trim(), activeDevices.Count, nonce, now, "Device re-verified and lease refreshed.");
        }

        if (activeDevices.Count >= license.MaxDevices)
        {
            return SignFailure(
                "DEVICE_LIMIT_REACHED",
                $"Maximum active devices ({license.MaxDevices}) reached for this license. Deactivate an old PC first.",
                req.Fingerprint,
                nonce,
                now,
                license,
                activeDevices.Count);
        }

        var newAct = new ActivationRecord(
            Id: Guid.NewGuid().ToString("N"),
            LicenseId: license.Id,
            Fingerprint: req.Fingerprint.Trim(),
            DeviceName: string.IsNullOrWhiteSpace(req.DeviceName) ? "Windows PC" : req.DeviceName.Trim(),
            ActivatedAtUtc: now,
            LastHeartbeatUtc: now,
            IsActive: true);

        _repo.AddActivation(newAct);

        return SignSuccess(license, req.Fingerprint.Trim(), activeDevices.Count + 1, nonce, now, "License activated successfully.");
    }

    public SignedLeaseEnvelope Heartbeat(HeartbeatRequest req)
    {
        var now = DateTime.UtcNow;
        var nonce = req.Nonce ?? string.Empty;

        if (string.IsNullOrWhiteSpace(req.LicenseKey) || !FingerprintMatcher.IsValidFormat(req.Fingerprint))
        {
            return SignFailure("INVALID_REQUEST", "License key and valid hardware fingerprint are required.", req.Fingerprint ?? "", nonce, now);
        }

        var keyHash = _keyHasher.ComputeKeyHash(req.LicenseKey);
        var license = _repo.GetLicenseByHash(keyHash);
        if (license == null)
        {
            return SignFailure("INVALID_KEY", "License key not found.", req.Fingerprint, nonce, now);
        }

        if (!string.Equals(license.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
        {
            return SignFailure(license.Status, $"License status is {license.Status}.", req.Fingerprint, nonce, now, license);
        }

        if (license.ExpiresAtUtc.HasValue && now >= license.ExpiresAtUtc.Value)
        {
            _repo.UpdateLicenseStatus(license.Id, "EXPIRED");
            return SignFailure("EXPIRED", "License term has expired.", req.Fingerprint, nonce, now, license);
        }

        var activeDevices = _repo.GetActiveActivations(license.Id);
        var match = activeDevices.FirstOrDefault(a => FingerprintMatcher.IsMatch(a.Fingerprint, req.Fingerprint));
        if (match == null)
        {
            return SignFailure("FINGERPRINT_MISMATCH", "This device is not activated under this license.", req.Fingerprint, nonce, now, license, activeDevices.Count);
        }

        _repo.TouchActivationHeartbeat(match.Id, req.Fingerprint.Trim(), now);
        return SignSuccess(license, req.Fingerprint.Trim(), activeDevices.Count, nonce, now, "Heartbeat verified. Offline lease extended.");
    }

    public SignedLeaseEnvelope Deactivate(DeactivateRequest req)
    {
        var now = DateTime.UtcNow;
        var nonce = req.Nonce ?? string.Empty;

        var keyHash = _keyHasher.ComputeKeyHash(req.LicenseKey);
        var license = _repo.GetLicenseByHash(keyHash);
        if (license == null)
        {
            return SignFailure("INVALID_KEY", "License key not found.", req.Fingerprint ?? "", nonce, now);
        }

        if (license.TransfersUsed >= _options.MaxDeviceTransfers)
        {
            return SignFailure("TRANSFER_LIMIT_REACHED", $"Maximum device transfers ({_options.MaxDeviceTransfers}) used.", req.Fingerprint ?? "", nonce, now, license);
        }

        var activeDevices = _repo.GetActiveActivations(license.Id);
        var match = activeDevices.FirstOrDefault(a => FingerprintMatcher.IsMatch(a.Fingerprint, req.Fingerprint ?? ""));
        if (match == null)
        {
            return SignFailure("FINGERPRINT_MISMATCH", "Device is not currently activated on this license.", req.Fingerprint ?? "", nonce, now, license, activeDevices.Count);
        }

        _repo.DeactivateDevice(match.Id);
        _repo.IncrementTransfersUsed(license.Id);

        var payload = new SignedLeasePayload(
            Valid: false,
            Status: "DEACTIVATED",
            Message: "Device deactivated successfully. Slot released for transfer.",
            PlanCode: license.PlanCode,
            Fingerprint: req.Fingerprint ?? "",
            IssuedAtUtc: now,
            ExpiresAtUtc: license.ExpiresAtUtc,
            LeaseUntilUtc: null,
            MaxDevices: license.MaxDevices,
            ActiveDevices: Math.Max(0, activeDevices.Count - 1),
            Nonce: nonce);

        return _signer.SignLease(payload);
    }

    public bool RevokeLicense(string licenseIdOrPrefix, string reason)
    {
        var lic = _repo.GetLicenseByIdOrPrefix(licenseIdOrPrefix);
        if (lic == null) return false;
        return _repo.UpdateLicenseStatus(lic.Id, "REVOKED", $"Revoked: {reason}");
    }

    public AdminStatsResponse GetStats()
    {
        var s = _repo.GetSummaryStats();
        return new AdminStatsResponse(s.Total, s.Active, s.Revoked, s.ActiveDevices, s.TotalPayments, s.TotalRevenueLkr, _signer.PublicKeyBase64);
    }

    private SignedLeaseEnvelope SignSuccess(LicenseRecord lic, string fingerprint, int activeDevices, string nonce, DateTime now, string msg)
    {
        var leaseUntil = now.AddDays(_options.OfflineLeaseDays);
        if (lic.ExpiresAtUtc.HasValue && lic.ExpiresAtUtc.Value < leaseUntil)
        {
            leaseUntil = lic.ExpiresAtUtc.Value;
        }

        var payload = new SignedLeasePayload(
            Valid: true,
            Status: "ACTIVE",
            Message: msg,
            PlanCode: lic.PlanCode,
            Fingerprint: fingerprint,
            IssuedAtUtc: now,
            ExpiresAtUtc: lic.ExpiresAtUtc,
            LeaseUntilUtc: leaseUntil,
            MaxDevices: lic.MaxDevices,
            ActiveDevices: activeDevices,
            Nonce: nonce);

        return _signer.SignLease(payload);
    }

    private SignedLeaseEnvelope SignFailure(string status, string message, string fingerprint, string nonce, DateTime now, LicenseRecord? lic = null, int activeDevices = 0)
    {
        var payload = new SignedLeasePayload(
            Valid: false,
            Status: status,
            Message: message,
            PlanCode: lic?.PlanCode ?? string.Empty,
            Fingerprint: fingerprint,
            IssuedAtUtc: now,
            ExpiresAtUtc: lic?.ExpiresAtUtc,
            LeaseUntilUtc: null,
            MaxDevices: lic?.MaxDevices ?? 0,
            ActiveDevices: activeDevices,
            Nonce: nonce);

        return _signer.SignLease(payload);
    }
}
