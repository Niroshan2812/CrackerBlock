using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace AppBlocker.Core.Security
{
    public static class StartupRegistrationService
    {
        public const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string StartupApprovedRunKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        public const string AppName = "CrackerBlockGuardian";
        public const string StartupArg = "--startup";

        private static string OptOutFlagPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AppBlocker",
            "startup_opt_out.flag");

        public static bool IsUserOptedOutOfStartup()
        {
            try { return File.Exists(OptOutFlagPath); }
            catch { return false; }
        }

        /// <summary>
        /// Automatically registers visible UI auto-launch on Windows startup on first run
        /// (unless the user explicitly disabled it in Settings). Also updates the registered path
        /// if the release folder moved or still uses legacy --tray.
        /// </summary>
        public static bool EnsureDefaultStartupEnabled(string? customExecutablePath = null)
        {
            if (!OperatingSystem.IsWindows() || IsUserOptedOutOfStartup())
            {
                return false;
            }

            return SetLaunchOnStartup(true, customExecutablePath);
        }

        [SupportedOSPlatform("windows")]
        private static bool IsRunningAsLocalSystem()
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

        public static string? ResolveDashboardExecutablePath()
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;

            var candidates = new[]
            {
                Path.GetFullPath(Path.Combine(baseDir, "..", "Dashboard", "AppBlocker.UI.exe")),
                Path.Combine(baseDir, "AppBlocker.UI.exe"),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\AppBlocker.UI\bin\Release\net9.0-windows\AppBlocker.UI.exe")),
                Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\AppBlocker.UI\bin\Debug\net9.0-windows\AppBlocker.UI.exe"))
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        public static bool IsLaunchOnStartupEnabled()
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                if (IsRunningAsLocalSystem())
                {
                    // When queried from the Windows Service (LocalSystem), inspect interactive user hives
                    foreach (var sid in Registry.Users.GetSubKeyNames())
                    {
                        if (sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) &&
                            !sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                using var userKey = Registry.Users.OpenSubKey($@"{sid}\{RunRegistryKey}", writable: false);
                                if (userKey?.GetValue(AppName) != null)
                                {
                                    return true;
                                }
                            }
                            catch { }
                        }
                    }
                    return false;
                }

                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, writable: false);
                return key?.GetValue(AppName) != null;
            }
            catch
            {
                return false;
            }
        }

        public static bool SetLaunchOnStartup(bool enable, string? customExecutablePath = null)
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                string? exePath = customExecutablePath;
                if (enable && string.IsNullOrEmpty(exePath))
                {
                    var currentPath = Environment.ProcessPath;
                    if (string.IsNullOrEmpty(currentPath))
                    {
                        try
                        {
                            currentPath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                        }
                        catch { }
                    }

                    // Never register AppBlocker.Service.exe as the interactive tray UI startup entry
                    if (!string.IsNullOrEmpty(currentPath) &&
                        Path.GetFileName(currentPath).Contains("AppBlocker.Service", StringComparison.OrdinalIgnoreCase))
                    {
                        exePath = ResolveDashboardExecutablePath();
                    }
                    else
                    {
                        exePath = currentPath;
                    }
                }

                if (enable && string.IsNullOrEmpty(exePath))
                {
                    return false;
                }

                // Record or clear explicit user opt-out so auto-registration respects user preference
                try
                {
                    var flagPath = OptOutFlagPath;
                    var flagDir = Path.GetDirectoryName(flagPath);
                    if (enable)
                    {
                        if (File.Exists(flagPath)) File.Delete(flagPath);
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(flagDir) && !Directory.Exists(flagDir)) Directory.CreateDirectory(flagDir);
                        File.WriteAllText(flagPath, "disabled");
                    }
                }
                catch { }

                if (IsRunningAsLocalSystem())
                {
                    bool updatedAny = false;
                    foreach (var sid in Registry.Users.GetSubKeyNames())
                    {
                        if (sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) &&
                            !sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                using var userKey = Registry.Users.OpenSubKey($@"{sid}\{RunRegistryKey}", writable: true);
                                if (userKey == null) continue;

                                if (enable)
                                {
                                    userKey.SetValue(AppName, $"\"{exePath}\" {StartupArg}", RegistryValueKind.String);
                                    try
                                    {
                                        using var approvedKey = Registry.Users.OpenSubKey($@"{sid}\{StartupApprovedRunKey}", writable: true);
                                        approvedKey?.DeleteValue(AppName, false);
                                    }
                                    catch { }
                                }
                                else
                                {
                                    userKey.DeleteValue(AppName, false);
                                }
                                updatedAny = true;
                            }
                            catch { }
                        }
                    }
                    return updatedAny;
                }

                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, writable: true);
                if (key == null)
                {
                    return false;
                }

                if (enable)
                {
                    key.SetValue(AppName, $"\"{exePath}\" {StartupArg}", RegistryValueKind.String);
                    try
                    {
                        using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRunKey, writable: true);
                        approvedKey?.DeleteValue(AppName, false);
                    }
                    catch { }
                    return true;
                }
                else
                {
                    key.DeleteValue(AppName, false);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
