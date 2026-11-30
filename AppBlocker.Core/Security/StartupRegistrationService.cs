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
        public const string AppName = "CrackerBlockGuardian";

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
                                    userKey.SetValue(AppName, $"\"{exePath}\" --tray", RegistryValueKind.String);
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
                    key.SetValue(AppName, $"\"{exePath}\" --tray", RegistryValueKind.String);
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
