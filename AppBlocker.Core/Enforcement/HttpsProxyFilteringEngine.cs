using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AppBlocker.Core.Abstractions;
using AppBlocker.Core.Data;
using AppBlocker.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;
using Titanium.Web.Proxy;
using Titanium.Web.Proxy.EventArguments;
using Titanium.Web.Proxy.Http;
using Titanium.Web.Proxy.Models;

namespace AppBlocker.Core.Enforcement
{
    public class HttpsProxyFilteringEngine : IWebFilteringProvider, IDisposable
    {
        public TargetPlatform Platform => TargetPlatform.Windows;
        private readonly ProxyServer _proxyServer;
        private readonly ExplicitProxyEndPoint _explicitEndPoint;
        private readonly List<WebRule> _activeRules = new();
        private readonly List<CustomSchedule> _customSchedules = new();
        private readonly object _rulesLock = new();
        private readonly Action<string>? _logger;
        private readonly int _proxyPort;
        private bool _isRunning = false;
        private bool _disposed = false;

        private bool _isPaused = false;
        public bool IsFocusModeActive { get; set; } = false;
        public SafeChildModeService? SafeChildMode { get; set; }
        public bool IsProxyListening => _isRunning && _proxyServer.ProxyRunning;

        public bool HasActiveFilteringRules()
        {
            if (SafeChildMode != null && SafeChildMode.IsEnabled)
            {
                return true;
            }

            lock (_rulesLock)
            {
                return _activeRules.Count > 0;
            }
        }

        /// <summary>
        /// Synchronizes Windows WinINet proxy state with actual listener health and active rules.
        /// Never routes traffic to 127.0.0.1:18888 unless the proxy is genuinely listening AND
        /// at least one website rule or Safe Child Mode is active.
        /// </summary>
        public void SyncSystemProxyState()
        {
            bool shouldEnable = IsProxyListening && !_isPaused && HasActiveFilteringRules();
            ConfigureWindowsProxy(enable: shouldEnable, $"127.0.0.1:{_proxyPort}");
        }

        public bool IsPaused
        {
            get => _isPaused;
            set
            {
                if (_isPaused != value)
                {
                    _isPaused = value;
                    if (_isRunning)
                    {
                        SyncSystemProxyState();
                    }
                }
            }
        }

        public event Action<string, string?>? WebAccessIntercepted;

        public HttpsProxyFilteringEngine(int proxyPort = 18888, Action<string>? logger = null)
        {
            _proxyPort = proxyPort;
            _logger = logger;
            _proxyServer = new ProxyServer();

            // Configure Certificate Authority for SSL Decryption & Trusted Interception.
            // Pin rootCert.pfx inside C:\ProgramData\AppBlocker\ so Program Files stays 100% read-only
            // and in-place upgrades preserve the trusted Root CA without browser certificate errors.
            AppBlockerDbContext.EnsureDatabaseDirectory();
            _proxyServer.CertificateManager.PfxFilePath = System.IO.Path.Combine(AppBlockerDbContext.DefaultDbDirectory, "rootCert.pfx");
            _proxyServer.CertificateManager.RootCertificateName = "AppBlocker Guardian Root CA";
            _proxyServer.CertificateManager.RootCertificateIssuerName = "AppBlocker Guardian Security";
            _proxyServer.CertificateManager.CertificateValidDays = 365;

            _explicitEndPoint = new ExplicitProxyEndPoint(IPAddress.Loopback, _proxyPort, decryptSsl: true);
            _proxyServer.AddEndPoint(_explicitEndPoint);

            _proxyServer.BeforeRequest += OnBeforeRequestAsync;
        }

        public void LoadRules(IEnumerable<WebRule> rules)
        {
            lock (_rulesLock)
            {
                _activeRules.Clear();
                if (rules != null)
                {
                    _activeRules.AddRange(rules.Where(r => r.IsActive));
                }
            }
            if (_isRunning)
            {
                SyncSystemProxyState();
            }
            _logger?.Invoke($"HttpsProxyFilteringEngine updated with {_activeRules.Count} active rule(s).");
        }

        public void UpdateCustomSchedules(IEnumerable<CustomSchedule> schedules)
        {
            lock (_rulesLock)
            {
                _customSchedules.Clear();
                _customSchedules.AddRange(schedules);
            }
        }

        public async Task LoadRulesFromDatabaseAsync()
        {
            try
            {
                await using var db = AppBlockerDbContext.CreateContext();
                var rules = await db.WebRules.Where(r => r.IsActive).ToListAsync();
                var schedules = await db.CustomSchedules.Where(s => s.IsActive).ToListAsync();

                lock (_rulesLock)
                {
                    _activeRules.Clear();
                    _activeRules.AddRange(rules);
                    _customSchedules.Clear();
                    _customSchedules.AddRange(schedules);
                }

                if (_isRunning)
                {
                    SyncSystemProxyState();
                }

                _logger?.Invoke($"HttpsProxyFilteringEngine updated with {rules.Count} active rule(s) and {schedules.Count} custom schedule(s).");
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Error loading rules into proxy engine: {ex.Message}");
            }
        }

        public void Start()
        {
            if (_isRunning) return;

            try
            {
                bool isSystem = IsRunningAsLocalSystem();

                // Ensure Root CA is generated and installed in Trusted Root Certification Authorities.
                // Under LocalSystem (Session 0), trust at Machine level only so we never stall or fail
                // touching LocalSystem's CurrentUser root store during Windows boot.
                _proxyServer.CertificateManager.EnsureRootCertificate(
                    userTrustRootCertificate: !isSystem,
                    machineTrustRootCertificate: true);

                _proxyServer.Start();
                _isRunning = true;

                // Only enable Windows system proxy when the listener is alive AND web rules or Safe Child Mode need it.
                // On fresh installs (0 web rules, Safe Child OFF), keep direct internet untouched (ProxyEnable = 0).
                SyncSystemProxyState();

                _logger?.Invoke($"HttpsProxyFilteringEngine listening on port {_proxyPort}. System proxy engaged={HasActiveFilteringRules() && !_isPaused}.");
            }
            catch (Exception ex)
            {
                _isRunning = false;
                // Fail-safe: never leave Windows pointing to a dead proxy port if startup fails
                ConfigureWindowsProxy(enable: false, $"127.0.0.1:{_proxyPort}");
                _logger?.Invoke($"Failed to start HttpsProxyFilteringEngine: {ex.Message}");
            }
        }

        public void Stop()
        {
            if (!_isRunning) return;

            try
            {
                _proxyServer.DisableAllSystemProxies();
                ConfigureWindowsProxy(enable: false);
                _proxyServer.Stop();
                _isRunning = false;
                _logger?.Invoke("HttpsProxyFilteringEngine stopped and system proxy settings cleanly restored.");
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Error stopping proxy: {ex.Message}");
            }
        }

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        private const int INTERNET_OPTION_SETTINGS_CHANGED = 39;
        private const int INTERNET_OPTION_REFRESH = 37;

        public static void NotifyWinINet()
        {
            try
            {
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_SETTINGS_CHANGED, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, INTERNET_OPTION_REFRESH, IntPtr.Zero, 0);
            }
            catch { }
        }

        private static bool IsRunningAsLocalSystem()
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                return identity.IsSystem;
            }
            catch
            {
                return false;
            }
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static bool ApplyProxyStateToKey(RegistryKey key, bool enable, string proxyServer)
        {
            bool changed = false;
            var currentEnabled = key.GetValue("ProxyEnable") as int? ?? 0;
            var currentServer = key.GetValue("ProxyServer") as string ?? string.Empty;

            if (enable)
            {
                if (currentEnabled != 1)
                {
                    key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
                    changed = true;
                }
                if (!string.Equals(currentServer, proxyServer, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue("ProxyServer", proxyServer, RegistryValueKind.String);
                    changed = true;
                }
            }
            else
            {
                bool pointsToCrackerBlock = currentServer.Contains("18888", StringComparison.OrdinalIgnoreCase);
                if (pointsToCrackerBlock || (currentEnabled == 1 && string.IsNullOrWhiteSpace(currentServer)))
                {
                    if (currentEnabled != 0)
                    {
                        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                        changed = true;
                    }
                    if (pointsToCrackerBlock)
                    {
                        try
                        {
                            key.DeleteValue("ProxyServer", throwOnMissingValue: false);
                            changed = true;
                        }
                        catch { }
                    }
                }
            }

            return changed;
        }

        public static void ConfigureWindowsProxy(bool enable, string proxyServer = "127.0.0.1:18888")
        {
            if (!OperatingSystem.IsWindows()) return;

            bool isSystem = IsRunningAsLocalSystem();
            bool anyChanged = false;

            // When enabling as LocalSystem, skip HKCU (which maps to HKU\.DEFAULT / S-1-5-18) so Windows boot/system services stay unproxied.
            // When disabling, always clean HKCU as well as .DEFAULT / S-1-5-18 to guarantee full cleanup.
            if (!enable || !isSystem)
            {
                try
                {
                    using var hkcu = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                    if (hkcu != null && ApplyProxyStateToKey(hkcu, enable, proxyServer))
                    {
                        anyChanged = true;
                    }
                }
                catch { }
            }

            try
            {
                using var hklm = Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                if (hklm != null && ApplyProxyStateToKey(hklm, enable, proxyServer))
                {
                    anyChanged = true;
                }
            }
            catch { }

            if (!enable)
            {
                // Explicitly clean LocalSystem / .DEFAULT hives so OS boot services never hang on a dead loopback proxy
                foreach (var sysHive in new[] { ".DEFAULT", "S-1-5-18" })
                {
                    try
                    {
                        using var sysKey = Registry.Users.OpenSubKey($@"{sysHive}\Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                        if (sysKey != null && ApplyProxyStateToKey(sysKey, enable: false, proxyServer))
                        {
                            anyChanged = true;
                        }
                    }
                    catch { }
                }
            }

            try
            {
                using var users = Registry.Users;
                foreach (var subKeyName in users.GetSubKeyNames())
                {
                    if (subKeyName.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) &&
                        !subKeyName.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            using var userKey = users.OpenSubKey($@"{subKeyName}\Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                            if (userKey != null && ApplyProxyStateToKey(userKey, enable, proxyServer))
                            {
                                anyChanged = true;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            if (anyChanged)
            {
                NotifyWinINet();
            }
        }

        private async Task OnBeforeRequestAsync(object sender, SessionEventArgs e)
        {
            await Task.CompletedTask;
            if (IsPaused)
            {
                return;
            }

            try
            {
                var uri = e.HttpClient.Request.RequestUri;
                if (uri == null || string.IsNullOrWhiteSpace(uri.Host))
                {
                    return;
                }

                var host = uri.Host;
                var now = DateTime.Now;

                // 0. Safe Child Shield Interception & SafeSearch Enforcement
                if (SafeChildMode != null && SafeChildMode.IsEnabled)
                {
                    if (SafeChildMode.TryEnforceSafeSearch(uri, out var safeSearchUri) && !string.IsNullOrEmpty(safeSearchUri))
                    {
                        var safeHeaders = new Dictionary<string, HttpHeader>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Location"] = new HttpHeader("Location", safeSearchUri),
                            ["Cache-Control"] = new HttpHeader("Cache-Control", "no-cache, no-store, must-revalidate")
                        };
                        e.GenericResponse("<!DOCTYPE html><html><body>Redirecting to SafeSearch...</body></html>", HttpStatusCode.Redirect, safeHeaders);
                        return;
                    }

                    if (SafeChildMode.IsHostRestricted(host, out var childReason))
                    {
                        _logger?.Invoke($"[SAFE CHILD BLOCKED] {host} restricted: {childReason}");
                        WebAccessIntercepted?.Invoke(host, null);

                        var childBlockHtml = $@"<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <title>Safe Child Shield - Content Restricted</title>
    <style>
        body {{ background: #0F111A; color: #F8FAFC; font-family: Segoe UI, Roboto, sans-serif; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }}
        .card {{ background: #1A1D2D; border: 1.5px solid #8B5CF6; border-radius: 16px; padding: 44px; text-align: center; max-width: 520px; box-shadow: 0 10px 40px rgba(139,92,246,0.25); }}
        .icon {{ font-size: 54px; margin-bottom: 16px; }}
        h1 {{ margin: 0 0 10px 0; font-size: 24px; color: #A78BFA; }}
        p {{ color: #94A3B8; font-size: 14.5px; line-height: 1.6; margin: 0 0 24px 0; }}
        .badge {{ background: #261E40; color: #06B6D4; padding: 8px 18px; border-radius: 20px; font-size: 13px; font-weight: bold; border: 1px solid #06B6D4; display: inline-block; }}
    </style>
</head>
<body>
    <div class=""card"">
        <div class=""icon"">👶🛡️</div>
        <h1>Safe Child Shield Active</h1>
        <p>Access to <strong>{WebUtility.HtmlEncode(host)}</strong> has been blocked to protect you from <strong>{WebUtility.HtmlEncode(childReason)}</strong>.</p>
        <div class=""badge"">CrackerBlock Parental Protection</div>
    </div>
</body>
</html>";

                        e.GenericResponse(childBlockHtml, HttpStatusCode.Forbidden, new Dictionary<string, HttpHeader>
                        {
                            ["Cache-Control"] = new HttpHeader("Cache-Control", "no-cache, no-store, must-revalidate")
                        });
                        return;
                    }
                }

                WebRule? matchedRule = null;
                lock (_rulesLock)
                {
                    matchedRule = _activeRules.FirstOrDefault(r => 
                        ScheduleTypes.IsRuleCurrentlyActive(r.ScheduleType, now, _customSchedules, IsFocusModeActive) &&
                        IsHostMatchingRule(host, r.UrlOrKeyword));
                }

                if (matchedRule != null)
                {
                    var redirectUrl = matchedRule.RedirectUrl?.Trim();
                    WebAccessIntercepted?.Invoke(host, redirectUrl);

                    if (!string.IsNullOrWhiteSpace(redirectUrl))
                    {
                        // Normalize target redirect URL scheme and block dangerous schemes (e.g. javascript:, data:)
                        if (!redirectUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                            !redirectUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        {
                            if (redirectUrl.Contains(':'))
                            {
                                // Reject non-HTTP(S) schemes such as javascript: or data:
                                return;
                            }
                            redirectUrl = "https://" + redirectUrl;
                        }

                        if (!Uri.TryCreate(redirectUrl, UriKind.Absolute, out var targetUri) ||
                            (targetUri.Scheme != Uri.UriSchemeHttp && targetUri.Scheme != Uri.UriSchemeHttps))
                        {
                            return;
                        }

                        // Prevent infinite redirect loop if redirectUrl target matches current host
                        if (string.Equals(targetUri.Host, host, StringComparison.OrdinalIgnoreCase))
                        {
                            return; // Do not redirect back to the blocked host
                        }

                        var safeRedirectUri = targetUri.AbsoluteUri;
                        var htmlEncodedRedirect = WebUtility.HtmlEncode(safeRedirectUri);
                        var jsEncodedRedirect = System.Text.Json.JsonSerializer.Serialize(safeRedirectUri);

                        _logger?.Invoke($"[PROXY REDIRECT] {host} -> {safeRedirectUri}");

                        var redirectHtml = $@"<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <meta http-equiv=""refresh"" content=""0; url={htmlEncodedRedirect}"">
    <title>AppBlocker Redirecting...</title>
    <script>window.location.replace({jsEncodedRedirect});</script>
</head>
<body style=""background:#0F111A;color:#F8FAFC;font-family:Segoe UI,Roboto,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;margin:0;"">
    <div style=""text-align:center;background:#1A1D2D;padding:32px;border-radius:12px;border:1px solid #282C42;"">
        <h2 style=""margin:0 0 10px 0;color:#06B6D4;"">🛡️ AppBlocker Redirect</h2>
        <p style=""color:#94A3B8;margin:0 0 16px 0;"">Navigating to designated URL:</p>
        <p><a href=""{htmlEncodedRedirect}"" style=""color:#8B5CF6;font-weight:bold;text-decoration:none;"">{htmlEncodedRedirect}</a></p>
    </div>
</body>
</html>";

                        var headers = new Dictionary<string, HttpHeader>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Location"] = new HttpHeader("Location", safeRedirectUri),
                            ["Cache-Control"] = new HttpHeader("Cache-Control", "no-cache, no-store, must-revalidate")
                        };

                        e.GenericResponse(redirectHtml, HttpStatusCode.Found, headers);
                    }
                    else
                    {
                        // Direct block without redirect
                        _logger?.Invoke($"[PROXY BLOCK] {host} restricted.");

                        var blockHtml = $@"<!DOCTYPE html>
<html>
<head>
    <meta charset=""utf-8"">
    <title>AppBlocker - Access Restricted</title>
    <style>
        body {{ background: #0F111A; color: #F8FAFC; font-family: Segoe UI, Roboto, sans-serif; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; }}
        .card {{ background: #1A1D2D; border: 1px solid #282C42; border-radius: 14px; padding: 40px; text-align: center; max-width: 480px; box-shadow: 0 10px 30px rgba(0,0,0,0.5); }}
        .icon {{ font-size: 48px; margin-bottom: 16px; }}
        h1 {{ margin: 0 0 10px 0; font-size: 22px; color: #EF4444; }}
        p {{ color: #94A3B8; font-size: 14px; line-height: 1.5; margin: 0 0 20px 0; }}
        .badge {{ background: #261E40; color: #8B5CF6; padding: 6px 14px; border-radius: 20px; font-size: 12px; font-weight: bold; border: 1px solid #8B5CF6; display: inline-block; }}
    </style>
</head>
<body>
    <div class=""card"">
        <div class=""icon"">🛡️</div>
        <h1>Website Access Restricted</h1>
        <p><strong>{WebUtility.HtmlEncode(host)}</strong> has been blocked according to your AppBlocker Guardian policy.</p>
        <div class=""badge"">AppBlocker Enterprise Enforcement</div>
    </div>
</body>
</html>";

                        e.GenericResponse(blockHtml, HttpStatusCode.Forbidden, new Dictionary<string, HttpHeader>
                        {
                            ["Cache-Control"] = new HttpHeader("Cache-Control", "no-cache, no-store, must-revalidate")
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Invoke($"Error processing proxy request: {ex.Message}");
            }
        }

        public static bool IsHostMatchingRule(string host, string ruleTarget)
        {
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(ruleTarget))
            {
                return false;
            }

            var cleanRule = WebFilteringEngine.NormalizeDomain(ruleTarget);
            var rawHost = host.Trim().ToLowerInvariant();
            var cleanHost = WebFilteringEngine.NormalizeDomain(host);

            if (string.IsNullOrEmpty(cleanRule) || string.IsNullOrEmpty(cleanHost))
            {
                return false;
            }

            // 1. Direct match (e.g. "youtube.com" == "youtube.com")
            if (string.Equals(cleanHost, cleanRule, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rawHost, cleanRule, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 2. Keyword match: If rule contains no dots (e.g. "wikipedia", "reddit", "facebook")
            if (!cleanRule.Contains('.'))
            {
                var hostSegments = rawHost.Split('.');
                if (hostSegments.Any(s => string.Equals(s, cleanRule, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            // 3. Subdomain match (e.g. "en.wikipedia.org" ends with ".wikipedia.org", "www.youtube.com" ends with ".youtube.com")
            if (rawHost.EndsWith("." + cleanRule, StringComparison.OrdinalIgnoreCase) ||
                cleanHost.EndsWith("." + cleanRule, StringComparison.OrdinalIgnoreCase) ||
                cleanRule.EndsWith("." + cleanHost, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 4. Cluster expansion match (e.g. "googlevideo.com" for "youtube.com", "wikimedia.org" for "wikipedia.org")
            var expanded = WebFilteringEngine.ExpandDomain(cleanRule);
            if (expanded.Any(d =>
            {
                var cleanD = WebFilteringEngine.NormalizeDomain(d);
                return string.Equals(cleanHost, cleanD, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(rawHost, d, StringComparison.OrdinalIgnoreCase) ||
                       rawHost.EndsWith("." + cleanD, StringComparison.OrdinalIgnoreCase) ||
                       rawHost.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
            }))
            {
                return true;
            }

            // 5. Cross-TLD / Core Second-Level Domain (SLD) Matching
            // (e.g. "www.wikipidea.com" matches "www.wikipidea.org", "wikipedia.com" matches "wikipedia.org")
            var (ruleSld, _) = WebFilteringEngine.ExtractDomainParts(cleanRule);
            var (hostSld, _) = WebFilteringEngine.ExtractDomainParts(rawHost);

            if (!string.IsNullOrEmpty(ruleSld) &&
                ruleSld.Length >= 4 &&
                string.Equals(ruleSld, hostSld, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                Stop();
                _proxyServer?.Dispose();
            }
        }
    }
}
