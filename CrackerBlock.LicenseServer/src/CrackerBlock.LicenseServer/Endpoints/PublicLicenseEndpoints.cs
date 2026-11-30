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
