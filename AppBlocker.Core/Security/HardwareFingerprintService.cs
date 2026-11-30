using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace AppBlocker.Core.Security
{
    /// <summary>
    /// Cross-platform segmented hardware fingerprint generator matching CrackerBlock.LicenseServer's fp_v2 format:
    /// fp_v2:&lt;enclave8&gt;.&lt;cpu8&gt;.&lt;mb8&gt;.&lt;disk8&gt;.&lt;os8&gt;
    /// Supports 3-of-5 fuzzy matching so SSD/OS upgrades do not break a legitimate paid license.
    /// </summary>
    public static class HardwareFingerprintService
    {
        public const int MinimumFuzzyMatches = 3;

        private static readonly HashSet<string> PlaceholderValues = new(StringComparer.OrdinalIgnoreCase)
        {
            "TO BE FILLED BY O.E.M.",
            "DEFAULT STRING",
            "NONE",
            "N/A",
            "NOT APPLICABLE",
            "SYSTEM SERIAL NUMBER",
            "BASE BOARD SERIAL NUMBER",
            "CHASSIS SERIAL NUMBER",
            "00000000-0000-0000-0000-000000000000",
            "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF",
            "UNKNOWN"
        };

        private static string? _cachedFingerprint;

        public static string GetDeviceFingerprint()
        {
            if (!string.IsNullOrEmpty(_cachedFingerprint))
            {
                return _cachedFingerprint;
            }

            string enclave = string.Empty;
            string cpu = string.Empty;
            string motherboard = string.Empty;
            string disk = string.Empty;
            string osFamily = GetNormalizedOsArch();

            if (OperatingSystem.IsWindows())
            {
                enclave = FirstNonBlank(
                    ReadRegistryValue(@"SOFTWARE\Microsoft\Cryptography", "MachineGuid"),
                    CleanValue(Environment.MachineName));

                cpu = FirstNonBlank(
                    ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"),
                    ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "Identifier"),
                    CleanValue(Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")));

                motherboard = JoinClean("|",
                    ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardManufacturer"),
                    ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardProduct"),
                    ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName"),
                    ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemSKU"));

                disk = FirstNonBlank(
                    ReadRegistryValue(@"SYSTEM\CurrentControlSet\Services\disk\Enum", "0"));
            }
            else
            {
                enclave = CleanValue(Environment.MachineName);
            }

            _cachedFingerprint = "fp_v2:" + string.Join(".",
                HashSegment("enclave", enclave),
                HashSegment("cpu", cpu),
                HashSegment("mb", motherboard),
                HashSegment("disk", disk),
                HashSegment("os", osFamily));

            return _cachedFingerprint;
        }

        public static bool IsFuzzyMatch(string storedFingerprint, string incomingFingerprint)
        {
            if (string.IsNullOrWhiteSpace(storedFingerprint) || string.IsNullOrWhiteSpace(incomingFingerprint))
            {
                return false;
            }

            var a = storedFingerprint.Trim();
            var b = incomingFingerprint.Trim();

            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (a.StartsWith("fp_v2:", StringComparison.OrdinalIgnoreCase) &&
                b.StartsWith("fp_v2:", StringComparison.OrdinalIgnoreCase))
            {
                var segA = a.Substring(6).Split('.');
                var segB = b.Substring(6).Split('.');
                if (segA.Length == 5 && segB.Length == 5)
                {
                    int matches = 0;
                    for (int i = 0; i < 5; i++)
                    {
                        if (!string.Equals(segA[i], "00000000", StringComparison.Ordinal) &&
                            string.Equals(segA[i], segB[i], StringComparison.OrdinalIgnoreCase))
                        {
                            matches++;
                        }
                    }
                    return matches >= MinimumFuzzyMatches;
                }
            }

            return false;
        }

        public static string HashSegment(string label, string? value)
        {
            var normalized = (value ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(normalized))
            {
                return "00000000";
            }

            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"v2:{label}|{normalized}"));
            return Convert.ToHexString(bytes).Substring(0, 8).ToLowerInvariant();
        }

        private static string GetNormalizedOsArch()
        {
            var prefix = OperatingSystem.IsWindows() ? "windows"
                : OperatingSystem.IsMacOS() ? "darwin"
                : "linux";

            var arch = RuntimeInformation.OSArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.Arm64 => "arm64",
                Architecture.X86 => "x86",
                _ => RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()
            };

            return $"{prefix}-{arch}";
        }

        [SupportedOSPlatform("windows")]
        private static string ReadRegistryValue(string subKeyPath, string valueName)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subKeyPath, writable: false);
                var val = key?.GetValue(valueName)?.ToString();
                return CleanValue(val);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string CleanValue(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var trimmed = raw.Trim();
            return PlaceholderValues.Contains(trimmed) ? string.Empty : trimmed;
        }

        private static string FirstNonBlank(params string[] values)
        {
            foreach (var v in values)
            {
                if (!string.IsNullOrWhiteSpace(v)) return v;
            }
            return string.Empty;
        }

        private static string JoinClean(string separator, params string[] values)
        {
            var clean = values.Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
            return clean.Length == 0 ? string.Empty : string.Join(separator, clean);
        }
    }
}
