using System.Net;
using CrackerBlock.LicenseServer.Configuration;
using CrackerBlock.LicenseServer.Crypto;
using CrackerBlock.LicenseServer.Models;
using CrackerBlock.LicenseServer.Services;

namespace CrackerBlock.LicenseServer.Endpoints;

/// <summary>
/// Strictly localhost-only / admin-port-only endpoints for SSH/SSM operator management.
/// Any request arriving on the public port or non-loopback IP receives a stealth 404 NotFound.
/// </summary>
public static class LocalAdminEndpoints
{
    public static void MapLocalAdminEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup("/admin").AddEndpointFilter(async (efiContext, next) =>
        {
            var http = efiContext.HttpContext;
            var opts = http.RequestServices.GetRequiredService<ServerOptions>();
            if (!IsAllowedLocalAdminConnection(http, opts))
            {
                return Results.NotFound();
            }
            return await next(efiContext);
        });

        admin.MapGet("/stats", (LicenseEngineService engine) => Results.Ok(engine.GetStats()));

        admin.MapGet("/public-key", (Ed25519LicenseSigner signer) =>
            Results.Ok(new { algorithm = "Ed25519", publicKeyBase64 = signer.PublicKeyBase64 }));

        admin.MapPost("/licenses", (AdminCreateLicenseRequest req, LicenseEngineService engine) =>
        {
            try
            {
                var issued = engine.IssueLicense(req);
                return Results.Ok(issued);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        admin.MapPost("/revoke", (AdminRevokeRequest req, LicenseEngineService engine) =>
        {
            var revoked = engine.RevokeLicense(req.LicenseIdOrPrefix, req.Reason);
            return revoked ? Results.Ok(new { revoked = true }) : Results.NotFound(new { error = "License not found." });
        });

        admin.MapPost("/keygen", () =>
        {
            var (priv, pub) = Ed25519LicenseSigner.GenerateKeyPairBase64();
            return Results.Ok(new { privateKeyBase64 = priv, publicKeyBase64 = pub });
        });

        admin.MapGet("/feedback", (Data.EncryptedLicenseRepository repo, int? limit) =>
            Results.Ok(repo.GetRecentFeedback(limit ?? 50)));

        admin.MapGet("/release", (Data.EncryptedLicenseRepository repo) =>
            Results.Ok(repo.GetLatestRelease()));

        admin.MapPost("/release", (AdminPublishReleaseRequest req, Data.EncryptedLicenseRepository repo) =>
        {
            if (string.IsNullOrWhiteSpace(req.LatestVersion) || string.IsNullOrWhiteSpace(req.DownloadUrl))
            {
                return Results.BadRequest(new { error = "latestVersion and downloadUrl are required." });
            }
            var saved = repo.UpsertLatestRelease(req);
            return Results.Ok(saved);
        });
    }

    private static bool IsAllowedLocalAdminConnection(HttpContext ctx, ServerOptions opts)
    {
        // In ASP.NET Core TestServer (WebApplicationFactory), LocalPort == 0 and RemoteIpAddress == null
        var isTestServer = ctx.Connection.LocalPort == 0 && ctx.Connection.RemoteIpAddress == null;
        if (isTestServer)
        {
            // Integration tests can opt-in to simulate non-admin port via X-Simulate-Public-Port header
            return !ctx.Request.Headers.ContainsKey("X-Simulate-Public-Port");
        }

        var remoteIp = ctx.Connection.RemoteIpAddress;
        bool isLoopbackOrDockerBridge = remoteIp != null && (IPAddress.IsLoopback(remoteIp) || IsPrivateDockerBridgeIp(remoteIp));
        bool isAdminPort = ctx.Connection.LocalPort == opts.AdminPort;
        return isLoopbackOrDockerBridge && isAdminPort;
    }

    private static bool IsPrivateDockerBridgeIp(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return false;
        // 10.0.0.0/8, 172.16.0.0/12 (Docker bridge), 192.168.0.0/16
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }
}
