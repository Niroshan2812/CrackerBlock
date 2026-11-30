using System.Security.Cryptography;
using System.Text;
using CrackerBlock.LicenseServer.Configuration;
using CrackerBlock.LicenseServer.Services;

namespace CrackerBlock.LicenseServer.Endpoints;

public static class PayHereWebhookEndpoints
{
    public static void MapPayHereWebhookEndpoints(this WebApplication app)
    {
        // Unguessable secret path segment prevents public discovery
        app.MapPost("/wh/{slug}/payhere", async (string slug, HttpContext ctx, ServerOptions opts, PayHereService payHere) =>
        {
            var expectedBytes = Encoding.UTF8.GetBytes(opts.PayHereWebhookSlug);
            var actualBytes = Encoding.UTF8.GetBytes(slug);
            if (expectedBytes.Length != actualBytes.Length || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
            {
                return Results.NotFound();
            }

            if (!ctx.Request.HasFormContentType)
            {
                return Results.BadRequest();
            }

            var form = await ctx.Request.ReadFormAsync();
            var (accepted, reason, keyPrefix, sandboxIssuedKey) = await payHere.ProcessWebhookAsync(form);
            if (!accepted)
            {
                return Results.BadRequest(new { status = "rejected", reason });
            }

            if (!string.IsNullOrWhiteSpace(sandboxIssuedKey))
            {
                return Results.Ok(new { status = "ok", reason, keyPrefix, sandboxIssuedKey });
            }

            return Results.Ok(new { status = "ok", reason });
        });
    }
}
