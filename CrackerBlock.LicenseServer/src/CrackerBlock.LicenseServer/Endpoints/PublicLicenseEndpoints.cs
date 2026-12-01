using System.Text;
using System.Text.Json;
using CrackerBlock.LicenseServer.Crypto;
using CrackerBlock.LicenseServer.Models;
using CrackerBlock.LicenseServer.Services;

namespace CrackerBlock.LicenseServer.Endpoints;

public static class PublicLicenseEndpoints
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public static void MapPublicLicenseEndpoints(this WebApplication app)
    {
        app.MapPost("/cb/v1/activate", async (HttpContext ctx, RequestHmacValidator hmac, LicenseEngineService engine) =>
        {
            var (ok, body) = await VerifySignedRequestAsync(ctx, hmac);
            if (!ok) return Results.NotFound(); // Stealth: never leak auth hints to scanners

            var req = JsonSerializer.Deserialize<ActivateRequest>(body, JsonOpts);
            if (req == null) return Results.BadRequest();

            var envelope = engine.Activate(req);
            return Results.Ok(envelope);
        });

        app.MapPost("/cb/v1/hb", async (HttpContext ctx, RequestHmacValidator hmac, LicenseEngineService engine) =>
        {
            var (ok, body) = await VerifySignedRequestAsync(ctx, hmac);
            if (!ok) return Results.NotFound();

            var req = JsonSerializer.Deserialize<HeartbeatRequest>(body, JsonOpts);
            if (req == null) return Results.BadRequest();

            var envelope = engine.Heartbeat(req);
            return Results.Ok(envelope);
        });

        app.MapPost("/cb/v1/deactivate", async (HttpContext ctx, RequestHmacValidator hmac, LicenseEngineService engine) =>
        {
            var (ok, body) = await VerifySignedRequestAsync(ctx, hmac);
            if (!ok) return Results.NotFound();

            var req = JsonSerializer.Deserialize<DeactivateRequest>(body, JsonOpts);
            if (req == null) return Results.BadRequest();

            var envelope = engine.Deactivate(req);
            return Results.Ok(envelope);
        });

        // Public buy-page helper (computes PayHere hash server-side so Merchant Secret is never exposed in JS)
        app.MapPost("/cb/v1/checkout-init", (CheckoutInitRequest req, PayHereService payHere) =>
        {
            try
            {
                var resp = payHere.CreateCheckoutInit(req);
                return Results.Ok(resp);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireCors("WebsiteOnly");

        // Signed User Feedback collection (stored in encrypted SQLCipher DB, readable via admin CLI)
        app.MapPost("/cb/v1/feedback", async (HttpContext ctx, RequestHmacValidator hmac, Data.EncryptedLicenseRepository repo) =>
        {
            var (ok, body) = await VerifySignedRequestAsync(ctx, hmac);
            if (!ok) return Results.NotFound();

            var req = JsonSerializer.Deserialize<FeedbackRequest>(body, JsonOpts);
            if (req == null || string.IsNullOrWhiteSpace(req.Message))
            {
                return Results.BadRequest(new { error = "Feedback message cannot be empty." });
            }

            var trimmedMsg = req.Message.Trim();
            if (trimmedMsg.Length > 2000) trimmedMsg = trimmedMsg[..2000];

            var record = new FeedbackRecord(
                Id: Guid.NewGuid().ToString("N")[..12],
                Category: string.IsNullOrWhiteSpace(req.Category) ? "General" : req.Category.Trim(),
                Message: trimmedMsg,
                ContactEmail: string.IsNullOrWhiteSpace(req.ContactEmail) ? null : req.ContactEmail.Trim(),
                AppVersion: string.IsNullOrWhiteSpace(req.AppVersion) ? "unknown" : req.AppVersion.Trim(),
                DeviceId: string.IsNullOrWhiteSpace(req.DeviceId) ? "unknown" : req.DeviceId.Trim(),
                OsVersion: string.IsNullOrWhiteSpace(req.OsVersion) ? "Windows" : req.OsVersion.Trim(),
                CreatedAtUtc: DateTime.UtcNow);

            repo.SaveFeedback(record);
            return Results.Ok(new { accepted = true, feedbackId = record.Id, message = "Thank you! Your feedback has been received." });
        });

        // Signed Ed25519 Software Update Check (clients verify signature against pinned Ed25519 public key)
        app.MapPost("/cb/v1/update-check", async (HttpContext ctx, RequestHmacValidator hmac, Data.EncryptedLicenseRepository repo, Ed25519LicenseSigner signer) =>
        {
            var (ok, body) = await VerifySignedRequestAsync(ctx, hmac);
            if (!ok) return Results.NotFound();

            var req = JsonSerializer.Deserialize<UpdateCheckRequest>(body, JsonOpts);
            if (req == null) return Results.BadRequest();

            var latest = repo.GetLatestRelease();
            bool updateAvailable = IsNewerVersion(latest.LatestVersion, req.CurrentVersion);

            var payload = new AppReleasePayload(
                LatestVersion: latest.LatestVersion,
                UpdateAvailable: updateAvailable,
                ReleaseNotes: latest.ReleaseNotes,
                DownloadUrl: latest.DownloadUrl,
                Sha256: latest.Sha256,
                IsMandatory: latest.IsMandatory,
                PublishedAtUtc: latest.PublishedAtUtc,
                Nonce: req.Nonce ?? string.Empty);

            return Results.Ok(signer.SignRelease(payload));
        });
    }

    private static bool IsNewerVersion(string latestVersion, string currentVersion)
    {
        if (Version.TryParse(latestVersion?.Trim().TrimStart('v', 'V'), out var latest) &&
            Version.TryParse(currentVersion?.Trim().TrimStart('v', 'V'), out var current))
        {
            return latest > current;
        }
        return false;
    }

    private static async Task<(bool Ok, string RawBody)> VerifySignedRequestAsync(HttpContext ctx, RequestHmacValidator hmac)
    {
        using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
        var rawBody = await reader.ReadToEndAsync();
        var ts = ctx.Request.Headers[RequestHmacValidator.TimestampHeader].FirstOrDefault();
        var sig = ctx.Request.Headers[RequestHmacValidator.SignatureHeader].FirstOrDefault();

        bool valid = hmac.Validate(ctx.Request.Method, ctx.Request.Path.Value ?? string.Empty, ts, sig, rawBody);
        return (valid, rawBody);
    }
}
