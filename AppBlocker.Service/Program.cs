using System;
using AppBlocker.Core.Data;
using AppBlocker.Core.Security;
using AppBlocker.Service;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);

// Enable running as a Windows Service (runs as LocalSystem)
builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "AppBlockerService";
});

// Register custom lifetime so genuine Windows OS shutdown (OnShutdown) signals CleanShutdown,
// whereas unauthorized services.msc Stop (OnStop) does not disarm the Watchdog
if (OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService())
{
    builder.Services.AddSingleton<IHostLifetime, CrackerBlockServiceLifetime>();
}

// Configure services
builder.Services.AddSingleton<IPinSecurityService, PinSecurityService>();
if (OperatingSystem.IsWindows())
{
    builder.Services.AddHostedService<Worker>();
}

var host = builder.Build();

// Ensure SQLite database & tables exist at startup
try
{
    AppBlockerDbContext.InitializeDatabase();
    Console.WriteLine($"[AppBlocker.Service] Database initialized at: {AppBlockerDbContext.DefaultDbPath}");
}
catch (Exception ex)
{
    Console.WriteLine($"[AppBlocker.Service] Database initialization warning: {ex.Message}");
}

await host.RunAsync();
