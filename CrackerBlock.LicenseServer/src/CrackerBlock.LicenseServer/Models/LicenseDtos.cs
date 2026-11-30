namespace CrackerBlock.LicenseServer.Models;

public sealed record PlanRecord(
    string Code,
    string Name,
    decimal PriceLkr,
    int? DurationDays,
    int MaxDevices,
    bool IsActive);

public sealed record LicenseRecord(
    string Id,
    string KeyHash,
    string KeyPrefix,
    string PlanCode,
    string CustomerEmail,
    string Status,          // ACTIVE, REVOKED, EXPIRED
    int MaxDevices,
    int TransfersUsed,
    DateTime? ExpiresAtUtc,
    DateTime CreatedAtUtc,
    string? Notes);

public sealed record ActivationRecord(
    string Id,
    string LicenseId,
    string Fingerprint,
    string DeviceName,
    DateTime ActivatedAtUtc,
    DateTime LastHeartbeatUtc,
    bool IsActive);

public sealed record PaymentRecord(
    string Id,
    string PayHerePaymentId,
    string OrderId,
    string PlanCode,
    decimal AmountLkr,
    string Currency,
    int StatusCode,
    string CustomerEmail,
    string? LicenseId,
    DateTime ReceivedAtUtc);

// ---- Public Signed App Requests & Responses ----

public sealed record ActivateRequest(
    string LicenseKey,
    string Fingerprint,
    string DeviceName,
    string Nonce);

public sealed record HeartbeatRequest(
    string LicenseKey,
    string Fingerprint,
    string Nonce,
    string? AppVersion = null);

public sealed record DeactivateRequest(
    string LicenseKey,
    string Fingerprint,
    string Nonce);

public sealed record SignedLeasePayload(
    bool Valid,
    string Status,            // ACTIVE, REVOKED, EXPIRED, DEVICE_LIMIT_REACHED, INVALID_KEY, FINGERPRINT_MISMATCH
    string Message,
    string PlanCode,
    string Fingerprint,
    DateTime IssuedAtUtc,
    DateTime? ExpiresAtUtc,
    DateTime? LeaseUntilUtc,
    int MaxDevices,
    int ActiveDevices,
    string Nonce);

public sealed record SignedLeaseEnvelope(
    SignedLeasePayload Lease,
    string SignatureBase64,
    string Algorithm = "Ed25519");

// ---- PayHere Checkout Init ----

public sealed record CheckoutInitRequest(
    string PlanCode,
    string CustomerEmail,
    string? DeviceId = null);

public sealed record CheckoutInitResponse(
    string MerchantId,
    string OrderId,
    string AmountFormatted,
    string Currency,
    string Hash,
    string ItemName,
    string CheckoutUrl);

// ---- Localhost-Only Admin DTOs ----

public sealed record AdminCreateLicenseRequest(
    string PlanCode,
    string CustomerEmail,
    string? Notes = null,
    int? CustomDurationDays = null,
    int? CustomMaxDevices = null);

public sealed record AdminCreateLicenseResponse(
    string LicenseId,
    string LicenseKey,
    string KeyPrefix,
    string PlanCode,
    DateTime? ExpiresAtUtc,
    int MaxDevices);

public sealed record AdminRevokeRequest(
    string LicenseIdOrPrefix,
    string Reason);

public sealed record AdminStatsResponse(
    int TotalLicenses,
    int ActiveLicenses,
    int RevokedLicenses,
    int ActiveDevices,
    int TotalPayments,
    decimal TotalRevenueLkr,
    string PublicKeyBase64);
