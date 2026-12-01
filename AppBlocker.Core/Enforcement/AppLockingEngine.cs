using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AppBlocker.Core.Abstractions;
using AppBlocker.Core.Data;
using AppBlocker.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AppBlocker.Core.Enforcement
{
    public class AppLockingEngine : IAppEnforcementProvider
    {
        public TargetPlatform Platform => TargetPlatform.Windows;
        public Task<int> EnforceOnceAsync(CancellationToken cancellationToken = default) => RunScanCycleAsync(cancellationToken);
        private readonly List<AppRule> _activeRules = new();
        private readonly List<CustomSchedule> _customSchedules = new();
        private readonly object _rulesLock = new();
        private readonly ConcurrentDictionary<string, DateTime> _temporarilyUnlockedApps = new(StringComparer.OrdinalIgnoreCase);
        private readonly Action<string>? _logger;

        public bool IsPaused { get; set; } = false;
        public bool IsFocusModeActive { get; set; } = false;
        public bool IsStrictNuclearMode { get; set; } = false;
        public bool HasActiveWebFiltering { get; set; } = false;
        public SafeChildModeService? SafeChildMode { get; set; }
        public event Action<string, int, string>? ProcessTerminated;

        public AppLockingEngine(Action<string>? logger = null)
        {
            _logger = logger;
        }

        public async Task LoadRulesAsync()
        {
            try
            {
                await using var db = AppBlockerDbContext.CreateContext();
                var rules = await db.AppRules.Where(r => r.IsActive).ToListAsync();
                var schedules = await db.CustomSchedules.Where(s => s.IsActive).ToListAsync();

                lock (_rulesLock)
                {
                    _activeRules.Clear();
                    _activeRules.AddRange(rules);
                    _customSchedules.Clear();
                    _customSchedules.AddRange(schedules);
                }

                _logger?.Invoke($"AppLockingEngine loaded {rules.Count} active rule(s) and {schedules.Count} custom schedule(s).");
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Error loading app rules: {ex.Message}");
            }
        }

        public void SetRules(IEnumerable<AppRule> rules)
        {
            lock (_rulesLock)
            {
                _activeRules.Clear();
                _activeRules.AddRange(rules.Where(r => r.IsActive));
            }
        }

        public void UpdateCustomSchedules(IEnumerable<CustomSchedule> schedules)
        {
            lock (_rulesLock)
            {
                _customSchedules.Clear();
                _customSchedules.AddRange(schedules);
            }
        }

        public IReadOnlyList<AppRule> GetActiveRules()
        {
            lock (_rulesLock)
            {
                return _activeRules.ToList();
            }
        }

        public void TemporaryUnlockApp(string processName, TimeSpan duration)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return;
            }

            var cleanName = Path.GetFileNameWithoutExtension(processName).Trim().ToLowerInvariant();
            if (duration <= TimeSpan.Zero)
            {
                _temporarilyUnlockedApps.TryRemove(cleanName, out _);
                _logger?.Invoke($"Process '{cleanName}' relocked immediately.");
                return;
            }

            var expiry = DateTime.UtcNow.Add(duration);
            _temporarilyUnlockedApps[cleanName] = expiry;
            _logger?.Invoke($"Process '{cleanName}' temporarily unlocked until {expiry:yyyy-MM-dd HH:mm:ss} UTC.");
        }

        public bool IsTemporarilyUnlocked(string processName)
        {
            var cleanName = Path.GetFileNameWithoutExtension(processName).Trim().ToLowerInvariant();
            if (_temporarilyUnlockedApps.TryGetValue(cleanName, out var expiry))
            {
                if (DateTime.UtcNow < expiry)
                {
                    return true;
                }
                // Expired
                _temporarilyUnlockedApps.TryRemove(cleanName, out _);
            }
            return false;
        }

        public async Task<int> RunScanCycleAsync(CancellationToken cancellationToken = default)
        {
            if (IsPaused)
            {
                return 0;
            }

            List<AppRule> currentRules;
            List<CustomSchedule> currentCustomSchedules;
            lock (_rulesLock)
            {
                if (_activeRules.Count == 0 &&
                    !HasActiveWebFiltering &&
                    !(IsFocusModeActive && IsStrictNuclearMode) &&
                    (SafeChildMode == null || !SafeChildMode.IsEnabled))
                {
                    return 0;
                }
                currentRules = _activeRules.ToList();
                currentCustomSchedules = _customSchedules.ToList();
            }

            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Failed to enumerate running processes: {ex.Message}");
                return 0;
            }

            int terminatedCount = 0;
            var now = DateTime.Now;

            foreach (var process in processes)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    var procName = process.ProcessName;

                    // 1. Safety Guard: Never terminate genuine protected Windows OS and developer processes
                    if (ProcessSafetyGuard.IsProtectedProcess(process))
                    {
                        continue;
                    }

                    // Extract PE metadata (OriginalFilename, ExePath, ProductName) to defeat executable rename & Tor Browser bypasses
                    var (originalFileName, processPath, productName) = TryGetProcessMetadata(process);

                    // 2. Check temporary unlock state
                    if (IsTemporarilyUnlocked(procName) ||
                        (!string.IsNullOrWhiteSpace(originalFileName) && IsTemporarilyUnlocked(originalFileName)))
                    {
                        continue;
                    }

                    // 2a. Anti-Bypass Tor Guard: Whenever website filtering (or Safe Child VPN bypass block) is active,
                    // block Tor daemon (tor.exe / lyrebird.exe / obfs4proxy.exe) and Tor Browser's bundled firefox.exe
                    // because Tor ignores Windows System Proxy and tunnels around website blocks.
                    bool shouldBlockTorBypass = HasActiveWebFiltering ||
                        (SafeChildMode != null && SafeChildMode.IsEnabled && SafeChildMode.BlockVpnAndBypass);
                    if (shouldBlockTorBypass &&
                        SafeChildModeService.IsTorBypassProcess(procName, originalFileName, processPath, productName, out var torReason))
                    {
                        var pid = process.Id;
                        try
                        {
                            process.Kill(entireProcessTree: true);
                            process.WaitForExit(1000);
                            terminatedCount++;

                            _logger?.Invoke($"[BYPASS BLOCKED] Terminated Tor circumvention process '{procName}' (PID: {pid}). Reason: {torReason}");
                            ProcessTerminated?.Invoke(procName, pid, "Anti-Bypass Guard");
                            await LogTerminationAsync(procName, pid, $"Anti-Bypass Guard ({torReason})");
                            continue;
                        }
                        catch (Exception killEx)
                        {
                            _logger?.Invoke($"Failed to terminate Tor bypass process '{procName}' (PID: {pid}): {killEx.Message}");
                        }
                    }

                    // 2b. During Strict Nuclear Mode, restrict mmc.exe (services.msc) to prevent service tampering
                    if (IsFocusModeActive && IsStrictNuclearMode &&
                        (string.Equals(procName, "mmc", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(originalFileName, "mmc", StringComparison.OrdinalIgnoreCase)))
                    {
                        var pid = process.Id;
                        try
                        {
                            process.Kill();
                            process.WaitForExit(1000);
                            terminatedCount++;
                            _logger?.Invoke($"[NUCLEAR MODE] Terminated system snap-in '{procName}' (PID: {pid}) during Strict Nuclear Mode.");
                            ProcessTerminated?.Invoke(procName, pid, "Strict Nuclear Mode");
                            await LogTerminationAsync(procName, pid, "Strict Nuclear Mode");
                            continue;
                        }
                        catch { }
                    }

                    // 2b. Check Safe Child Shield restriction (e.g. addictive games like Roblox, Steam, Valorant, Minecraft)
                    if (SafeChildMode != null &&
                        (SafeChildMode.IsProcessRestricted(procName, out var childReason) ||
                         (!string.IsNullOrWhiteSpace(originalFileName) && SafeChildMode.IsProcessRestricted(originalFileName, out childReason))))
                    {
                        var pid = process.Id;
                        try
                        {
                            process.Kill();
                            process.WaitForExit(1000);
                            terminatedCount++;

                            _logger?.Invoke($"[SAFE CHILD] Terminated restricted game: '{procName}' (PID: {pid}). Reason: {childReason}");
                            ProcessTerminated?.Invoke(procName, pid, "Safe Child Shield");
                            await LogTerminationAsync(procName, pid, "Safe Child Shield");
                            continue;
                        }
                        catch (Exception killEx)
                        {
                            _logger?.Invoke($"Failed to terminate child-restricted process '{procName}' (PID: {pid}): {killEx.Message}");
                        }
                    }

                    // 3. Match against active rules
                    var matchingRule = currentRules.FirstOrDefault(rule => IsProcessMatchingRule(process, rule));
                    if (matchingRule != null)
                    {
                        // 4. Verify schedule
                        if (ScheduleTypes.IsRuleCurrentlyActive(matchingRule.ScheduleType, now, currentCustomSchedules, IsFocusModeActive))
                        {
                            var pid = process.Id;
                            try
                            {
                                process.Kill();
                                process.WaitForExit(1000);
                                terminatedCount++;

                                _logger?.Invoke($"[BLOCKED APP] Terminated restricted process: '{procName}' (PID: {pid}). Schedule: {matchingRule.ScheduleType}");

                                ProcessTerminated?.Invoke(procName, pid, matchingRule.ScheduleType);

                                // Log to database
                                await LogTerminationAsync(procName, pid, matchingRule.ScheduleType);
                            }
                            catch (Exception killEx)
                            {
                                _logger?.Invoke($"Failed to terminate matched process '{procName}' (PID: {pid}): {killEx.Message}");
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore processes that exited during enumeration or access denied
                }
                finally
                {
                    process.Dispose();
                }
            }

            return terminatedCount;
        }

        private static bool IsProcessMatchingRule(Process process, AppRule rule)
        {
            var ruleTargetName = Path.GetFileNameWithoutExtension(rule.ProcessName).Trim();
            bool nameMatches = string.Equals(process.ProcessName, ruleTargetName, StringComparison.OrdinalIgnoreCase);

            string? processPath = null;
            string? originalFileName = null;
            try
            {
                var mainModule = process.MainModule;
                if (mainModule != null)
                {
                    processPath = mainModule.FileName;
                    var rawOrig = mainModule.FileVersionInfo?.OriginalFilename;
                    if (!string.IsNullOrWhiteSpace(rawOrig))
                    {
                        originalFileName = Path.GetFileNameWithoutExtension(rawOrig).Trim();
                    }
                }
            }
            catch
            {
                // Access denied to MainModule on elevated/protected processes; fall back to process name match
            }

            // Anti-Rename Check 1: Match by exact ExePath if specified in the rule
            if (!string.IsNullOrWhiteSpace(rule.ExePath) && !string.IsNullOrWhiteSpace(processPath))
            {
                if (string.Equals(processPath, rule.ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            // Anti-Rename Check 2: Match by PE Header OriginalFilename even if user renamed the .exe on disk
            if (!string.IsNullOrWhiteSpace(originalFileName) &&
                string.Equals(originalFileName, ruleTargetName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (nameMatches)
            {
                // If an exact ExePath is specified in the rule and processPath is readable, verify path match
                if (!string.IsNullOrWhiteSpace(rule.ExePath) && !string.IsNullOrWhiteSpace(processPath))
                {
                    return string.Equals(processPath, rule.ExePath, StringComparison.OrdinalIgnoreCase);
                }

                return true;
            }

            return false;
        }

        private static (string? OriginalFileName, string? ExePath, string? ProductName) TryGetProcessMetadata(Process process)
        {
            try
            {
                var mainModule = process.MainModule;
                if (mainModule == null) return (null, null, null);

                var exePath = mainModule.FileName;
                var versionInfo = mainModule.FileVersionInfo;
                var orig = versionInfo?.OriginalFilename;
                var cleanOrig = !string.IsNullOrWhiteSpace(orig)
                    ? Path.GetFileNameWithoutExtension(orig).Trim()
                    : null;
                var productName = versionInfo?.ProductName;
                return (cleanOrig, exePath, productName);
            }
            catch { }
            return (null, null, null);
        }

        private static async Task LogTerminationAsync(string processName, int pid, string scheduleType)
        {
            try
            {
                await using var db = AppBlockerDbContext.CreateContext();
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Blocked App",
                    Description = $"Terminated restricted process '{processName}' (PID: {pid}). Schedule: {scheduleType}."
                });
                await db.SaveChangesAsync();
            }
            catch
            {
                // Best effort log
            }
        }
    }
}
