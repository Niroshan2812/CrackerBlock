using System.Runtime.Versioning;
using AppBlocker.Core.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AppBlocker.Service
{
    /// <summary>
    /// Custom Windows Service lifetime that distinguishes genuine OS shutdown/reboot (OnShutdown)
    /// from unauthorized user/admin SCM stop attempts (services.msc -> Stop / sc stop).
    /// Only genuine OS shutdown signals CleanShutdown automatically; manual SCM stops require
    /// prior Master PIN / Recovery Key authorization via AuthorizeShutdown IPC.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public sealed class CrackerBlockServiceLifetime : WindowsServiceLifetime
    {
        private readonly ILogger<CrackerBlockServiceLifetime> _logger;

        public CrackerBlockServiceLifetime(
            IHostEnvironment environment,
            IHostApplicationLifetime applicationLifetime,
            ILoggerFactory loggerFactory,
            IOptions<HostOptions> optionsAccessor,
            IOptions<WindowsServiceLifetimeOptions> windowsServiceOptionsAccessor)
            : base(environment, applicationLifetime, loggerFactory, optionsAccessor, windowsServiceOptionsAccessor)
        {
            _logger = loggerFactory.CreateLogger<CrackerBlockServiceLifetime>();
            CanShutdown = true;
        }

        protected override void OnShutdown()
        {
            _logger.LogInformation("Windows OS shutdown/reboot detected (SERVICE_CONTROL_SHUTDOWN). Signaling authorized clean shutdown.");
            WatchdogCoordinator.SignalCleanShutdown();
            base.OnShutdown();
        }
    }
}
