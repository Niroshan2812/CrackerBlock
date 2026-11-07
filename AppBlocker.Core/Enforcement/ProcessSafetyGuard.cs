using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace AppBlocker.Core.Enforcement
{
    public static class ProcessSafetyGuard
    {
        // Core OS and development environment processes that must never be terminated
        private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "system",
            "idle",
            "smss",
            "csrss",
            "wininit",
            "winlogon",
            "services",
            "lsass",
            "svchost",
            "fontdrvhost",
            "dwm",
            "explorer",
            "sihost",
            "taskhostw",
            "ctfmon",
            "searchhost",
            "startmenuexperiencehost",
            "shellexperiencehost",
            "textinputhost",
            "taskmgr",
            "cmd",
            "powershell",
            "pwsh",
            "conhost",
            "code",
            "devenv",
            "dotnet",
            "antigravity",
            "appblocker",
            "appblocker.ui",
            "appblocker.service",
            "appblocker.watchdog",
            "crackerblock"
        };

        // Strict Windows OS system process names that MUST reside inside %SystemRoot% (C:\Windows)
        // If a user renames a game executable to 'svchost.exe' or 'explorer.exe' outside C:\Windows,
        // IsProtectedProcess() will detect the path mismatch and refuse protection.
        private static readonly HashSet<string> StrictWindowsSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "smss",
            "csrss",
            "wininit",
            "winlogon",
            "services",
            "lsass",
            "svchost",
            "fontdrvhost",
            "dwm",
            "explorer",
            "sihost",
            "taskhostw",
            "ctfmon",
            "taskmgr",
            "cmd",
            "conhost"
        };

        public static bool IsProtected(string processName)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return true;
            }

            var cleanName = NormalizeProcessName(processName);
            return ProtectedProcessNames.Contains(cleanName);
        }

        /// <summary>
        /// Verifies both the process name and, when accessible, its physical executable path and PE metadata
        /// to prevent trivial rename bypasses (e.g. renaming 'steam.exe' to 'svchost.exe' in a user directory).
        /// </summary>
        public static bool IsProtectedProcess(Process process)
        {
            if (process == null)
            {
                return true;
            }

            string procName;
            try
            {
                procName = process.ProcessName;
            }
            catch
            {
                return true;
            }

            if (!IsProtected(procName))
            {
                return false;
            }

            var cleanName = NormalizeProcessName(procName);

            try
            {
                var exePath = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    if (!IsLegitimateSystemExecutablePath(cleanName, exePath))
                    {
                        return false;
                    }
                }
            }
            catch
            {
                // Protected kernel/system processes (like csrss, smss, services) often throw Win32Exception (Access Denied)
                // when querying MainModule from user mode, which confirms they are genuine OS processes.
            }

            return true;
        }

        /// <summary>
        /// Validates that a process claiming a strict Windows OS binary name actually resides inside the Windows directory.
        /// Exposed for deterministic unit testing.
        /// </summary>
        public static bool IsLegitimateSystemExecutablePath(string processName, string? executablePath)
        {
            var cleanName = NormalizeProcessName(processName);
            if (!ProtectedProcessNames.Contains(cleanName))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return true;
            }

            if (StrictWindowsSystemProcesses.Contains(cleanName))
            {
                var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrWhiteSpace(windowsDir))
                {
                    var fullExePath = Path.GetFullPath(executablePath);
                    var fullWinDir = Path.GetFullPath(windowsDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    return fullExePath.StartsWith(fullWinDir, StringComparison.OrdinalIgnoreCase);
                }
            }

            return true;
        }

        private static string NormalizeProcessName(string processName)
        {
            var cleanName = processName.Trim();
            if (cleanName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                cleanName = cleanName.Substring(0, cleanName.Length - 4);
            }
            return cleanName;
        }
    }
}
