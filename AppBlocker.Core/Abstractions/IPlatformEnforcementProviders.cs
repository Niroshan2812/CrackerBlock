using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AppBlocker.Core.Models;

namespace AppBlocker.Core.Abstractions
{
    public enum TargetPlatform
    {
        Windows,
        MacOS,
        Android
    }

    /// <summary>
    /// Cross-platform abstraction for OS-level application blocking enforcement:
    /// - Windows: Process Guard / ETW + PE OriginalFilename & Path verification
    /// - macOS: Apple EndpointSecurity System Extension (ES_EVENT_TYPE_AUTH_EXEC)
    /// - Android: AccessibilityService (TYPE_WINDOW_STATE_CHANGED) + System Overlay
    /// </summary>
    public interface IAppEnforcementProvider
    {
        TargetPlatform Platform { get; }
        bool IsPaused { get; set; }
        bool IsFocusModeActive { get; set; }
        Task LoadRulesAsync();
        void SetRules(IEnumerable<AppRule> rules);
        void TemporaryUnlockApp(string appIdentifier, TimeSpan duration);
        bool IsTemporarilyUnlocked(string appIdentifier);
        Task<int> EnforceOnceAsync(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Cross-platform abstraction for OS-level website and network filtering:
    /// - Windows: Local HTTPS Proxy / Windows Filtering Platform (WFP) SNI & DNS filter
    /// - macOS: Apple NetworkExtension (NEFilterDataProvider & NEDNSProxyProvider)
    /// - Android: On-Device Loopback VpnService (DNS Sinkhole + SafeSearch DNS CNAME Rewrite + TLS SNI)
    /// </summary>
    public interface IWebFilteringProvider : IDisposable
    {
        TargetPlatform Platform { get; }
        bool IsPaused { get; set; }
        bool IsFocusModeActive { get; set; }
        void Start();
        void Stop();
        void LoadRules(IEnumerable<WebRule> rules);
        Task LoadRulesFromDatabaseAsync();
    }

    /// <summary>
    /// Cross-platform abstraction for browser anti-bypass hardening:
    /// - Windows: HKLM / HKCU Group Policy Registry keys (Chrome, Edge, Brave, Firefox)
    /// - macOS: /Library/Managed Preferences/*.plist enterprise profiles
    /// - Android: AccessibilityService URL bar & YouTube Shorts node inspection + DoH IP blocking
    /// </summary>
    public interface IBrowserHardeningProvider
    {
        TargetPlatform Platform { get; }
        bool ApplyHardening(bool disableIncognito = true, bool disableDnsOverHttps = true, bool lockFirefoxProxy = true);
        bool RestoreDefaults();
        (bool IncognitoDisabled, bool DnsOverHttpsDisabled, bool FirefoxProxyLocked) GetCurrentStatus();
    }
}

