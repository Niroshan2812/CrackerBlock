using System.Net;
using CrackerBlock.LicenseServer.Configuration;
using CrackerBlock.LicenseServer.Crypto;
using CrackerBlock.LicenseServer.Data;
using CrackerBlock.LicenseServer.Endpoints;
using CrackerBlock.LicenseServer.Services;

var builder = WebApplication.CreateBuilder(args);

var options = ServerOptions.LoadFromEnvironment(builder.Configuration);
options.EnforceProductionSecretGuard();

// Dual-port Kestrel:
// - PublicPort (default 5000): Reverse-proxied behind Nginx TLS for signed app & PayHere calls
// - AdminPort  (default 5051): Exposed ONLY via docker-compose "127.0.0.1:5051:5051" for SSH/SSM operator access
//   (binds ListenAnyIP inside container so Docker bridge forwarding from host 127.0.0.1:5051 succeeds)
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false; // Stealth: omit "Server: Kestrel"
    kestrel.ListenAnyIP(options.PublicPort);
    kestrel.ListenAnyIP(options.AdminPort);
});

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(new Ed25519LicenseSigner(options.Ed25519PrivateKeyBase64));
builder.Services.AddSingleton(new KeyHasher(options.KeyHashPepper));
builder.Services.AddSingleton(new RequestHmacValidator(options.RequestHmacSecret));
builder.Services.AddSingleton(new EncryptedLicenseRepository(options.DatabasePath, options.SqlCipherKey));
builder.Services.AddSingleton<LicenseEmailService>();
builder.Services.AddSingleton<LicenseEngineService>();
builder.Services.AddSingleton<PayHereService>();

builder.Services.AddCors(cors =>
{
    var origins = options.AllowedWebsiteOrigin
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    cors.AddPolicy("WebsiteOnly", policy =>
    {
        policy.WithOrigins(origins)
              .WithMethods("POST")
              .WithHeaders("Content-Type");
    });
});

var app = builder.Build();

app.UseCors();

// Map ONLY the minimal stealth routes — zero Swagger, zero UI, zero index page
app.MapPublicLicenseEndpoints();
app.MapPayHereWebhookEndpoints();
app.MapLocalAdminEndpoints();

// Catch-all stealth 404 (empty body, no information leakage)
app.MapFallback(() => Results.StatusCode(StatusCodes.Status404NotFound));

var signer = app.Services.GetRequiredService<Ed25519LicenseSigner>();
app.Logger.LogInformation("CrackerBlock Stealth License Server started. PublicPort={PublicPort}, AdminPort=127.0.0.1:{AdminPort}, ProductionMode={Prod}",
    options.PublicPort, options.AdminPort, options.ProductionMode);
app.Logger.LogInformation("Pinned Ed25519 Public Key (embed in CrackerBlock Desktop): {PubKey}", signer.PublicKeyBase64);

app.Run();

public partial class Program { }
