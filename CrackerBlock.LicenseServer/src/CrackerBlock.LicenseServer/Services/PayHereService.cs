using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CrackerBlock.LicenseServer.Configuration;
using CrackerBlock.LicenseServer.Data;
using CrackerBlock.LicenseServer.Models;

namespace CrackerBlock.LicenseServer.Services;

/// <summary>
/// Implements official PayHere Checkout hash generation and PayHere notify_url MD5 signature verification
/// with strict idempotent payment deduplication and automatic license issuance.
/// </summary>
public sealed class PayHereService
{
    private readonly ServerOptions _options;
    private readonly EncryptedLicenseRepository _repo;
    private readonly LicenseEngineService _engine;
    private readonly LicenseEmailService _emailService;
    private readonly ILogger<PayHereService> _logger;

    public PayHereService(
        ServerOptions options,
        EncryptedLicenseRepository repo,
        LicenseEngineService engine,
        LicenseEmailService emailService,
        ILogger<PayHereService> logger)
    {
        _options = options;
        _repo = repo;
        _engine = engine;
        _emailService = emailService;
        _logger = logger;
    }

    public CheckoutInitResponse CreateCheckoutInit(CheckoutInitRequest req)
    {
        var plan = _repo.GetPlan(req.PlanCode)
            ?? throw new InvalidOperationException($"Unknown plan '{req.PlanCode}'.");

        if (!plan.IsActive)
            throw new InvalidOperationException($"Plan '{req.PlanCode}' is no longer active.");

        if (string.IsNullOrWhiteSpace(_options.PayHereMerchantId) || string.IsNullOrWhiteSpace(_options.PayHereMerchantSecret))
            throw new InvalidOperationException("PayHere merchant credentials are not configured on the server.");

        // Embed plan code cleanly in order_id for webhook correlation: CB-<planCode>-<12hex>
        var orderId = $"CB-{plan.Code}-{Guid.NewGuid():N}"[..Math.Min(36, 16 + plan.Code.Length)];
        var amountFormatted = plan.PriceLkr.ToString("0.00", CultureInfo.InvariantCulture);
        const string currency = "LKR";

        var hash = ComputeCheckoutHash(_options.PayHereMerchantId, orderId, amountFormatted, currency, _options.PayHereMerchantSecret);
        var checkoutUrl = _options.PayHereSandbox
            ? "https://sandbox.payhere.lk/pay/checkout"
            : "https://www.payhere.lk/pay/checkout";

        return new CheckoutInitResponse(
            MerchantId: _options.PayHereMerchantId,
            OrderId: orderId,
            AmountFormatted: amountFormatted,
            Currency: currency,
            Hash: hash,
            ItemName: plan.Name,
            CheckoutUrl: checkoutUrl);
    }

    public async Task<(bool Accepted, string Reason, string? IssuedKeyPrefix, string? SandboxIssuedKey)> ProcessWebhookAsync(IFormCollection form)
    {
        var merchantId = form["merchant_id"].ToString().Trim();
        var orderId = form["order_id"].ToString().Trim();
        var paymentId = form["payment_id"].ToString().Trim();
        var payHereAmount = form["payhere_amount"].ToString().Trim();
        var payHereCurrency = form["payhere_currency"].ToString().Trim();
        var statusCodeStr = form["status_code"].ToString().Trim();
        var md5Sig = form["md5sig"].ToString().Trim();
        var customPlan = form["custom_1"].ToString().Trim();
        var customerEmail = form["custom_2"].ToString().Trim();
        if (string.IsNullOrWhiteSpace(customerEmail))
        {
            customerEmail = form["email"].ToString().Trim();
        }

        if (string.IsNullOrWhiteSpace(merchantId) || string.IsNullOrWhiteSpace(orderId) ||
            string.IsNullOrWhiteSpace(paymentId) || string.IsNullOrWhiteSpace(md5Sig))
        {
            return (false, "Missing required PayHere webhook fields.", null, null);
        }

        if (!string.Equals(merchantId, _options.PayHereMerchantId, StringComparison.Ordinal))
        {
            _logger.LogWarning("[PayHere] Rejected webhook with mismatched merchant_id.");
            return (false, "Merchant ID mismatch.", null, null);
        }

        // Verify official PayHere md5sig using constant-time comparison
        var expectedSig = ComputeWebhookMd5Sig(merchantId, orderId, payHereAmount, payHereCurrency, statusCodeStr, _options.PayHereMerchantSecret);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expectedSig),
                Encoding.ASCII.GetBytes(md5Sig.ToUpperInvariant())))
        {
            _logger.LogWarning("[PayHere] Rejected webhook with invalid md5sig for order {OrderId}.", orderId);
            return (false, "Invalid PayHere signature.", null, null);
        }

        if (!int.TryParse(statusCodeStr, out var statusCode) ||
            !decimal.TryParse(payHereAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var paidAmount))
        {
            return (false, "Invalid amount or status_code.", null, null);
        }

        // Idempotency check: never issue duplicate keys on PayHere webhook retries
        var existing = _repo.GetPaymentByPayHereId(paymentId);
        if (existing != null)
        {
            _logger.LogInformation("[PayHere] Duplicate webhook ignored for payment_id {PaymentId}.", paymentId);
            return (true, "Duplicate payment already processed.", null, null);
        }

        // Resolve plan from custom_1 or order_id prefix (CB-<planCode>-<hex>)
        var planCode = !string.IsNullOrWhiteSpace(customPlan) ? customPlan : ExtractPlanFromOrderId(orderId);
        var plan = _repo.GetPlan(planCode);

        // PayHere status_code == 2 means payment succeeded
        if (statusCode != 2)
        {
            _repo.RecordPaymentIdempotent(new PaymentRecord(
                Guid.NewGuid().ToString("N"), paymentId, orderId, planCode, paidAmount, payHereCurrency, statusCode, customerEmail, null, DateTime.UtcNow));
            return (true, $"Non-success payment status ({statusCode}) recorded.", null, null);
        }

        if (plan == null)
        {
            _logger.LogError("[PayHere] Paid order {OrderId} referenced unknown plan '{PlanCode}'.", orderId, planCode);
            return (false, $"Unknown plan '{planCode}'.", null, null);
        }

        if (!string.Equals(payHereCurrency, "LKR", StringComparison.OrdinalIgnoreCase) || paidAmount < plan.PriceLkr)
        {
            _logger.LogWarning("[PayHere] Underpaid or wrong currency for order {OrderId}: {Amount} {Currency} (expected {Expected} LKR).",
                orderId, paidAmount, payHereCurrency, plan.PriceLkr);
            return (false, "Payment amount or currency mismatch.", null, null);
        }

        var issued = _engine.IssueLicense(new AdminCreateLicenseRequest(
            PlanCode: plan.Code,
            CustomerEmail: string.IsNullOrWhiteSpace(customerEmail) ? "unknown@payhere.lk" : customerEmail,
            Notes: $"PayHere Payment {paymentId} / Order {orderId}"));

        _repo.RecordPaymentIdempotent(new PaymentRecord(
            Id: Guid.NewGuid().ToString("N"),
            PayHerePaymentId: paymentId,
            OrderId: orderId,
            PlanCode: plan.Code,
            AmountLkr: paidAmount,
            Currency: payHereCurrency,
            StatusCode: statusCode,
            CustomerEmail: customerEmail,
            LicenseId: issued.LicenseId,
            ReceivedAtUtc: DateTime.UtcNow));

        await _emailService.SendLicenseIssuedEmailAsync(customerEmail, issued.LicenseKey, plan.Name, issued.ExpiresAtUtc, issued.MaxDevices);
        _logger.LogInformation("[PayHere] Issued license {Prefix} for order {OrderId} (LKR {Amount}).", issued.KeyPrefix, orderId, paidAmount);

        // In Sandbox testing mode only, return the issued key to allow end-to-end validation without SMTP.
        // In Live production mode (PayHereSandbox == false), never expose plaintext keys in webhook HTTP responses.
        var sandboxKey = _options.PayHereSandbox ? issued.LicenseKey : null;
        return (true, "License issued and delivered.", issued.KeyPrefix, sandboxKey);
    }

    public static string ComputeCheckoutHash(string merchantId, string orderId, string amountFormatted, string currency, string merchantSecret)
    {
        var secretHash = ComputeMd5HexUpper(merchantSecret);
        return ComputeMd5HexUpper($"{merchantId}{orderId}{amountFormatted}{currency}{secretHash}");
    }

    public static string ComputeWebhookMd5Sig(string merchantId, string orderId, string payHereAmount, string payHereCurrency, string statusCode, string merchantSecret)
    {
        var secretHash = ComputeMd5HexUpper(merchantSecret);
        return ComputeMd5HexUpper($"{merchantId}{orderId}{payHereAmount}{payHereCurrency}{statusCode}{secretHash}");
    }

    private static string ComputeMd5HexUpper(string input)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes);
    }

    private static string ExtractPlanFromOrderId(string orderId)
    {
        // Format: CB-<planCode>-<hex>
        if (!orderId.StartsWith("CB-", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        var rest = orderId[3..];
        var lastDash = rest.LastIndexOf('-');
        return lastDash > 0 ? rest[..lastDash] : rest;
    }
}
