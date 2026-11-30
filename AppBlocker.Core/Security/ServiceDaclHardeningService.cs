using System;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace AppBlocker.Core.Security
{
    /// <summary>
    /// Applies and restores a hardened Windows Service Security Descriptor (SDDL) on AppBlockerService.
    /// When hardened, LocalSystem (SY) retains full control while Builtin Administrators (BA) and
    /// Authenticated Users (AU) cannot Stop (WP), Pause (DT), Disable/Change Config (DC), Delete (SD),
    /// or Modify DACL (WD) from services.msc, sc.exe, or PowerShell.
    /// Only LocalSystem (after Master PIN / Recovery Key verification via AuthorizeShutdown IPC) restores
    /// the standard Administrator DACL for legitimate stop/uninstall operations.
    /// </summary>
    public static class ServiceDaclHardeningService
    {
        public const string DefaultServiceName = "AppBlockerService";

        /// <summary>
        /// SY: Full Control | BA: Query + Start only (No Stop WP, No Pause DT, No Config DC, No Delete SD, No WriteDAC WD) | AU: Read-only
        /// </summary>
        public const string HardenedServiceSddl =
            "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLOCRRC;;;BA)(A;;CCLCSWLOCRRC;;;AU)";

        /// <summary>
        /// Standard Windows Service DACL granting Administrators full control for clean stop/uninstall.
        /// </summary>
        public const string DefaultServiceSddl =
            "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";

        [SupportedOSPlatform("windows")]
        public static bool IsRunningAsLocalSystem()
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return identity.IsSystem;
            }
            catch
            {
                return false;
            }
        }

        public static bool ApplyHardenedDacl(string serviceName = DefaultServiceName, Action<string>? logger = null)
        {
            if (!OperatingSystem.IsWindows() || !IsRunningAsLocalSystem())
            {
                return false;
            }

            return ApplySddlInternal(serviceName, HardenedServiceSddl, "hardened", logger);
        }

        public static bool RestoreDefaultDacl(string serviceName = DefaultServiceName, Action<string>? logger = null)
        {
            if (!OperatingSystem.IsWindows() || !IsRunningAsLocalSystem())
            {
                return false;
            }

            return ApplySddlInternal(serviceName, DefaultServiceSddl, "default", logger);
        }

        [SupportedOSPlatform("windows")]
        private static bool ApplySddlInternal(string serviceName, string sddl, string label, Action<string>? logger)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = $"sdset \"{serviceName}\" \"{sddl}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    return false;
                }

                proc.WaitForExit(5000);
                bool ok = proc.ExitCode == 0;
                logger?.Invoke($"[ServiceDacl] Applied {label} DACL to '{serviceName}' (ExitCode={proc.ExitCode}).");
                return ok;
            }
            catch (Exception ex)
            {
                logger?.Invoke($"[ServiceDacl] Failed to apply {label} DACL to '{serviceName}': {ex.Message}");
                return false;
            }
        }
    }
}
