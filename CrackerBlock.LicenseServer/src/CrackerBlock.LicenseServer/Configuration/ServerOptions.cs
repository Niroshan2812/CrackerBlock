namespace CrackerBlock.LicenseServer.Configuration;

public sealed class ServerOptions
{
    public bool ProductionMode { get; set; } = false;
    public string DatabasePath { get; set; } = "/app/data/cb_licenses.db";
    public string SqlCipherKey { get; set; } = "DEV_ONLY_SQLCIPHER_KEY_CHANGE_IN_PROD";
    public string Ed25519PrivateKeyBase64 { get; set; } = string.Empty;
    public string RequestHmacSecret { get; set; } = "DEV_ONLY_REQUEST_HMAC_SECRET_CHANGE_IN_PROD";
    public string KeyHashPepper { get; set; } = "DEV_ONLY_KEY_PEPPER_CHANGE_IN_PROD";
    public string PayHereMerchantId { get; set; } = string.Empty;
    public string PayHereMerchantSecret { get; set; } = string.Empty;
    public string PayHereWebhookSlug { get; set; } = "dev-payhere-hook";
    public bool PayHereSandbox { get; set; } = true;
    public string AllowedWebsiteOrigin { get; set; } = "https://crackerblock.com";
    public int OfflineLeaseDays { get; set; } = 14;
    public int MaxDeviceTransfers { get; set; } = 2;
    public int PublicPort { get; set; } = 5000;
    public int AdminPort { get; set; } = 5051;

    // Optional SMTP / AWS SES email delivery
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public string SmtpUsername { get; set; } = string.Empty;
    public string SmtpPassword { get; set; } = string.Empty;
    public string SmtpFromEmail { get; set; } = "licenses@crackerblock.com";
    public string SmtpFromName { get; set; } = "CrackerBlock Guardian";

    public static ServerOptions LoadFromEnvironment(IConfiguration config)
    {
        var opts = new ServerOptions();
        config.GetSection("LicenseServer").Bind(opts);

        string? Env(string name) => Environment.GetEnvironmentVariable(name);

        if (bool.TryParse(Env("CB_PRODUCTION_MODE"), out var prod)) opts.ProductionMode = prod;
        if (!string.IsNullOrWhiteSpace(Env("CB_DB_PATH"))) opts.DatabasePath = Env("CB_DB_PATH")!;
        if (!string.IsNullOrWhiteSpace(Env("CB_SQLCIPHER_KEY"))) opts.SqlCipherKey = Env("CB_SQLCIPHER_KEY")!;
        if (!string.IsNullOrWhiteSpace(Env("CB_ED25519_PRIVATE_KEY_B64"))) opts.Ed25519PrivateKeyBase64 = Env("CB_ED25519_PRIVATE_KEY_B64")!;
        if (!string.IsNullOrWhiteSpace(Env("CB_REQUEST_HMAC_SECRET"))) opts.RequestHmacSecret = Env("CB_REQUEST_HMAC_SECRET")!;
        if (!string.IsNullOrWhiteSpace(Env("CB_KEY_HASH_PEPPER"))) opts.KeyHashPepper = Env("CB_KEY_HASH_PEPPER")!;
        if (!string.IsNullOrWhiteSpace(Env("PAYHERE_MERCHANT_ID"))) opts.PayHereMerchantId = Env("PAYHERE_MERCHANT_ID")!;
        if (!string.IsNullOrWhiteSpace(Env("PAYHERE_MERCHANT_SECRET"))) opts.PayHereMerchantSecret = Env("PAYHERE_MERCHANT_SECRET")!;
        if (!string.IsNullOrWhiteSpace(Env("PAYHERE_WEBHOOK_SLUG"))) opts.PayHereWebhookSlug = Env("PAYHERE_WEBHOOK_SLUG")!;
        if (bool.TryParse(Env("PAYHERE_SANDBOX"), out var sb)) opts.PayHereSandbox = sb;
        if (!string.IsNullOrWhiteSpace(Env("CB_ALLOWED_WEBSITE_ORIGIN"))) opts.AllowedWebsiteOrigin = Env("CB_ALLOWED_WEBSITE_ORIGIN")!;
        if (int.TryParse(Env("CB_OFFLINE_LEASE_DAYS"), out var lease) && lease > 0) opts.OfflineLeaseDays = lease;
        if (int.TryParse(Env("CB_MAX_DEVICE_TRANSFERS"), out var transfers) && transfers >= 0) opts.MaxDeviceTransfers = transfers;
        if (int.TryParse(Env("CB_PUBLIC_PORT"), out var pubPort) && pubPort > 0) opts.PublicPort = pubPort;
        if (int.TryParse(Env("CB_ADMIN_PORT"), out var admPort) && admPort > 0) opts.AdminPort = admPort;
        if (!string.IsNullOrWhiteSpace(Env("SMTP_HOST"))) opts.SmtpHost = Env("SMTP_HOST")!;
        if (int.TryParse(Env("SMTP_PORT"), out var smtpPort) && smtpPort > 0) opts.SmtpPort = smtpPort;
        if (!string.IsNullOrWhiteSpace(Env("SMTP_USERNAME"))) opts.SmtpUsername = Env("SMTP_USERNAME")!;
        if (!string.IsNullOrWhiteSpace(Env("SMTP_PASSWORD"))) opts.SmtpPassword = Env("SMTP_PASSWORD")!;
        if (!string.IsNullOrWhiteSpace(Env("SMTP_FROM_EMAIL"))) opts.SmtpFromEmail = Env("SMTP_FROM_EMAIL")!;
        if (!string.IsNullOrWhiteSpace(Env("SMTP_FROM_NAME"))) opts.SmtpFromName = Env("SMTP_FROM_NAME")!;

        return opts;
    }

    public void EnforceProductionSecretGuard()
    {
        if (!ProductionMode) return;

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SqlCipherKey) || SqlCipherKey.Contains("DEV_ONLY") || SqlCipherKey.Length < 32)
            errors.Add("CB_SQLCIPHER_KEY must be a random secret (>= 32 chars) in production.");
        if (string.IsNullOrWhiteSpace(Ed25519PrivateKeyBase64))
            errors.Add("CB_ED25519_PRIVATE_KEY_B64 must be configured in production.");
        if (string.IsNullOrWhiteSpace(RequestHmacSecret) || RequestHmacSecret.Contains("DEV_ONLY") || RequestHmacSecret.Length < 32)
            errors.Add("CB_REQUEST_HMAC_SECRET must be a random secret (>= 32 chars) in production.");
        if (string.IsNullOrWhiteSpace(KeyHashPepper) || KeyHashPepper.Contains("DEV_ONLY") || KeyHashPepper.Length < 24)
            errors.Add("CB_KEY_HASH_PEPPER must be a random secret (>= 24 chars) in production.");
        if (string.IsNullOrWhiteSpace(PayHereWebhookSlug) || PayHereWebhookSlug.Contains("dev-payhere") || PayHereWebhookSlug.Length < 16)
            errors.Add("PAYHERE_WEBHOOK_SLUG must be an unguessable random slug (>= 16 chars) in production.");

        if (errors.Count > 0)
        {
            throw new InvalidOperationException("PRODUCTION_SECRET_GUARD refused startup:\n - " + string.Join("\n - ", errors));
        }
    }
}
