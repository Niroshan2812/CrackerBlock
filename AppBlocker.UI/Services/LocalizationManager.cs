using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Markup;

namespace AppBlocker.UI.Services
{
    public enum AppLanguage
    {
        English = 0,
        Sinhala = 1
    }

    public class LocalizationManager : INotifyPropertyChanged
    {
        private static readonly Lazy<LocalizationManager> _lazyInstance = new(() => new LocalizationManager());
        public static LocalizationManager Instance => _lazyInstance.Value;

        private AppLanguage _currentLanguage = AppLanguage.English;
        private readonly string _settingsFilePath;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event Action<AppLanguage>? LanguageChanged;

        public AppLanguage CurrentLanguage
        {
            get => _currentLanguage;
            set
            {
                if (_currentLanguage != value)
                {
                    _currentLanguage = value;
                    SaveLanguagePreference();
                    NotifyLanguageChanged();
                }
            }
        }

        public bool IsEnglish => _currentLanguage == AppLanguage.English;
        public bool IsSinhala => _currentLanguage == AppLanguage.Sinhala;

        public string CurrentLanguageCode => _currentLanguage == AppLanguage.Sinhala ? "si" : "en";
        public string CurrentLanguageDisplay => _currentLanguage == AppLanguage.Sinhala ? "🇱🇰 සිංහල" : "🇺🇸 English";
        public string SwitchLanguageTooltip => _currentLanguage == AppLanguage.Sinhala ? "Switch to English" : "සිංහල භාෂාවට මාරු වන්න";

        /// <summary>
        /// Indexer for WPF dynamic binding: {Binding [Key], Source={x:Static services:LocalizationManager.Instance}}
        /// or via {loc:Loc Key} markup extension.
        /// </summary>
        public string this[string key] => Get(key);

        public LocalizationManager()
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var dir = Path.Combine(programData, "AppBlocker");
            _settingsFilePath = Path.Combine(dir, "ui_language.txt");

            LoadLanguagePreference();
        }

        public void SetLanguage(AppLanguage language)
        {
            CurrentLanguage = language;
        }

        public void ToggleLanguage()
        {
            CurrentLanguage = _currentLanguage == AppLanguage.English ? AppLanguage.Sinhala : AppLanguage.English;
        }

        public string Get(string key, params object[] args)
        {
            if (string.IsNullOrWhiteSpace(key)) return string.Empty;

            var dict = _currentLanguage == AppLanguage.Sinhala ? SinhalaTranslations : EnglishTranslations;
            if (!dict.TryGetValue(key, out var translation))
            {
                // Fallback to English if missing in Sinhala
                if (!EnglishTranslations.TryGetValue(key, out translation))
                {
                    translation = key;
                }
            }

            if (args != null && args.Length > 0)
            {
                try
                {
                    return string.Format(translation, args);
                }
                catch
                {
                    return translation;
                }
            }

            return translation;
        }

        private void NotifyLanguageChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguageCode)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguageDisplay)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SwitchLanguageTooltip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnglish)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSinhala)));

            LanguageChanged?.Invoke(_currentLanguage);
        }

        private void LoadLanguagePreference()
        {
            try
            {
                if (File.Exists(_settingsFilePath))
                {
                    var text = File.ReadAllText(_settingsFilePath).Trim().ToLowerInvariant();
                    if (text == "si" || text == "sinhala")
                    {
                        _currentLanguage = AppLanguage.Sinhala;
                    }
                    else
                    {
                        _currentLanguage = AppLanguage.English;
                    }
                }
            }
            catch
            {
                _currentLanguage = AppLanguage.English;
            }
        }

        private void SaveLanguagePreference()
        {
            try
            {
                var dir = Path.GetDirectoryName(_settingsFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(_settingsFilePath, _currentLanguage == AppLanguage.Sinhala ? "si" : "en");
            }
            catch
            {
                // Non-critical persistence failure ignored
            }
        }

        #region Translation Dictionaries

        private static readonly Dictionary<string, string> EnglishTranslations = new(StringComparer.OrdinalIgnoreCase)
        {
            // Navigation & Brand
            ["Nav_Applications"] = "Applications",
            ["Nav_Websites"] = "Websites",
            ["Nav_Schedules"] = "Schedules & Focus",
            ["Nav_Logs"] = "Analytics & Logs",
            ["Nav_Settings"] = "Settings & Defense",
            ["Nav_LockDashboard"] = "Lock Dashboard",
            ["Brand_Title"] = "CRACKERBLOCK",
            ["Brand_Subtitle"] = "Desktop & Web Control v2.0",
            ["Status_ServiceActive"] = "System Guardian Active",
            ["Status_ServiceOffline"] = "Daemon Disconnected",
            ["Btn_StartService"] = "Start Protection",
            ["Tip_StartEngine"] = "Click to install and start background protection engine (UAC)",
            ["Tip_ToggleSidebar"] = "Toggle Sidebar (Expand / Collapse)",
            ["Trial_EvaluationBadge"] = "3-Day Evaluation",
            ["Trial_ExpiredTitle"] = "Evaluation Period Expired",
            ["Trial_ExpiredDesc"] = "Your 3-day evaluation testing period for CrackerBlock has concluded. Thank you for participating in user testing. To continue using all features without interruption, please enter a license activation key.",
            ["Trial_DeviceId"] = "Device ID:",
            ["Trial_KeyPrompt"] = "Enter License Activation Key (e.g. CB-TEST-2026-UNLK):",
            ["Trial_ActivateBtn"] = "Activate License",
            ["Trial_BuyBtn"] = "Buy / Upgrade License",
            ["Trial_ExitBtn"] = "Exit CrackerBlock",
            ["Settings_LicenseTitle"] = "🔑 License Activation & Device Transfer",
            ["Settings_DeactivatePcBtn"] = "🔄 Transfer / Deactivate PC",
            ["Trial_ActiveStatus"] = "3-Day Testing Trial Active",
            ["Lang_English"] = "English",
            ["Lang_Sinhala"] = "සිංහල",
            ["Lang_Selector"] = "Language / භාෂාව",

            // Lock Screen
            ["Lock_WelcomeBack"] = "Welcome Back",
            ["Lock_EnterMasterPin"] = "Enter Master PIN to Unlock Dashboard",
            ["Lock_EnterPinTitle"] = "Enter Master PIN",
            ["Lock_PinLabel"] = "Master PIN",
            ["Lock_SetupTitle"] = "INITIAL SETUP: Create Master PIN (4-8 digits)",
            ["Lock_MasterPin"] = "Master PIN",
            ["Lock_ConfirmPin"] = "Confirm Master PIN",
            ["Lock_UnlockBtn"] = "Unlock Dashboard",
            ["Lock_SetupBtn"] = "Save & Activate Guardian",
            ["Lock_SecurityNotice"] = "Protected by OS-Level Tamper Defense and Anti-Cheat Watchdog",
            ["Lock_ShowPin"] = "Show PIN",
            ["Lock_HidePin"] = "Hide PIN",
            ["Lock_PinRequirements"] = "Master PIN must be 4 to 8 digits.",
            ["Lock_RecoveryGeneratedBanner"] = "🔑 Emergency Recovery Key Generated",
            ["Lock_RecoveryModeBanner"] = "⚠️ Emergency PIN Recovery Mode",
            ["Lock_RecoveryTitle"] = "🔑 Emergency Recovery Key",
            ["Lock_RecoverySaveWarning"] = "Please save this recovery key in a safe place. If you ever forget your Master PIN, this key is required to reset your PIN and access CrackerBlock.",
            ["Lock_RecoveryProceedBtn"] = "Proceed to Dashboard ➔",
            ["Lock_RecoveryKeyPrompt"] = "Emergency Recovery Key (CB-XXXX-XXXX-XXXX)",
            ["Lock_RecoveryNewPin"] = "New Master PIN (at least 4 digits)",
            ["Lock_RecoveryConfirmPin"] = "Confirm New Master PIN",
            ["Lock_RecoverySubmitBtn"] = "Reset Master PIN & Unlock",
            ["Lock_RecoveryBackBtn"] = "← Back to PIN Login",
            ["Lock_ForgotPinBtn"] = "🔑 Forgot Master PIN? Reset with Recovery Key",
            ["Settings_RecoveryTitle"] = "🔑 Emergency Recovery Key",
            ["Settings_RecoveryGenerateBtn"] = "Generate / Regenerate Key",

            // Apps View
            ["Apps_Title"] = "Restricted Applications",
            ["Apps_Subtitle"] = "Block distracting executables, games, and background processes.",
            ["Apps_AddNew"] = "Add New Application Rule",
            ["Apps_ProcessName"] = "Process Name (.exe):",
            ["Apps_ProcessHint"] = "e.g. discord.exe, steam.exe, chrome.exe",
            ["Apps_PickRunning"] = "⚡ Pick Running App",
            ["Apps_BrowseExe"] = "📁 Browse .exe",
            ["Apps_PopularShortcuts"] = "Popular Apps:",
            ["Apps_Schedule"] = "Schedule:",
            ["Apps_BtnAdd"] = "+ Add Application Rule",
            ["Apps_ManagedRules"] = "Managed Restricted Applications",
            ["Apps_ActiveCount"] = "Active Executable Rules",
            ["Apps_NoRules"] = "No application rules configured yet. Add an executable above to start locking.",
            ["Apps_ColProcess"] = "Process Name",
            ["Apps_ColSchedule"] = "Schedule",
            ["Apps_ColStatus"] = "Status",
            ["Apps_ColActions"] = "Actions",
            ["Apps_Unlock15m"] = "🔓 Unlock 15m",
            ["Apps_Relock"] = "🔒 Relock Now",
            ["Apps_Unlock30m"] = "30m",
            ["Apps_Unlock60m"] = "1h",
            ["Apps_Delete"] = "Delete",
            ["Apps_RunningTitle"] = "Select Running Application",
            ["Apps_SearchPlaceholder"] = "Filter processes by name...",
            ["Apps_Cancel"] = "Cancel",
            ["Apps_ActiveState"] = "Active",
            ["Apps_DisabledState"] = "Disabled",

            // Websites View
            ["Web_Title"] = "Web Filtering & Redirects",
            ["Web_Subtitle"] = "Intercept un-productive domains and optionally redirect to focus sites.",
            ["Web_AddNew"] = "Add Domain Restriction",
            ["Web_DomainName"] = "Domain to Block:",
            ["Web_DomainHint"] = "e.g. facebook.com, youtube.com, reddit.com",
            ["Web_RedirectUrl"] = "Redirect Target URL (Optional):",
            ["Web_RedirectHint"] = "e.g. wikipedia.org, google.com",
            ["Web_Schedule"] = "Schedule:",
            ["Web_BtnAdd"] = "+ Add Website Rule",
            ["Web_ActiveRules"] = "Active Blocked Domains & Redirects",
            ["Web_NoRules"] = "No website rules configured yet. Add a domain above to start filtering.",
            ["Web_ColDomain"] = "Blocked Domain",
            ["Web_ColRedirect"] = "Redirect Destination",
            ["Web_ColSchedule"] = "Schedule",
            ["Web_ColStatus"] = "Status",
            ["Web_ColActions"] = "Actions",
            ["Web_DirectBlock"] = "Direct Access Denied (HTTP 403)",
            ["Web_Chain"] = "🔗 Chain",
            ["Web_ActiveState"] = "Active",
            ["Web_DisabledState"] = "Disabled",

            // Schedules View
            ["Sched_Title"] = "Schedules & Deep Focus Sessions",
            ["Sched_Subtitle"] = "Harness structured high-intensity focus sprints with Strict Nuclear Lock, or automate recurring time windows.",
            ["Sched_HeroCardTitle"] = "🍅 Interactive Focus Timer & Nuclear Mode",
            ["Sched_FocusTitle"] = "⚡ Deep Work Focus Sprint",
            ["Sched_FocusDesc"] = "Initiate a timed lockdown sprint. Restrict access to distracting apps and websites.",
            ["Sched_Nuclear"] = "Strict Nuclear Mode (Disable PIN override during session, no cheating)",
            ["Sched_StrictNuclear"] = "⚡ Strict Nuclear Mode",
            ["Sched_StrictNuclearDesc"] = "Completely disables Master PIN pause and bypasses until the countdown finishes. No cheating.",
            ["Sched_SelectPreset"] = "Select Sprint Preset:",
            ["Sched_CustomMinsLabel"] = "Custom (min):",
            ["Sched_WhatGetsBlockedTitle"] = "🛡️ What Gets Blocked During This Sprint:",
            ["Sched_BlockedAppsLabel"] = "Apps:",
            ["Sched_BlockedWebsLabel"] = "Websites:",
            ["Sched_NoRulesWarning"] = "⚠️ You haven't added any App or Website rules yet! Go to Applications or Websites first to add targets, otherwise this sprint won't have anything to block.",
            ["Sched_FillQuickTestBtn"] = "🧪 Fill 2m Test",
            ["Sched_StartSprint"] = "Start Focus Sprint",
            ["Sched_StartSprintBtn"] = "▶️ Start Focus Sprint",
            ["Sched_EndSprint"] = "End Focus Session",
            ["Sched_NuclearActive"] = "🔒 Nuclear Mode Active (No Cheating)",
            ["Sched_CustomWindows"] = "Custom Time Windows",
            ["Sched_CustomSubtitle"] = "Create specialized blocking windows tailored to your work, study blocks, and evening routines.",
            ["Sched_HowItWorks"] = "💡 How Schedules Work",
            ["Sched_Explanation"] = "Custom schedules defined here become selectable in the 'Active Schedule' dropdowns when adding App or Web rules.",
            ["Sched_AddWindow"] = "+ Add Time Window",
            ["Sched_AddWindowBtn"] = "➕ Add Time Window",
            ["Sched_Name"] = "Schedule Name:",
            ["Sched_Days"] = "Days Active:",
            ["Sched_Hours"] = "Time Range:",
            ["Sched_StartPrompt"] = "Start (HH:mm)",
            ["Sched_EndPrompt"] = "End (HH:mm)",
            ["Sched_StandardPresets"] = "Standard Preset Schedules",
            ["Sched_StandardPresetsDesc"] = "Built-in business and focus presets evaluated by the guardian engine.",

            // Settings View
            ["Settings_Title"] = "Settings & Tamper Defense",
            ["Settings_Subtitle"] = "Manage background service daemon, anti-tamper policies, and Master PIN credentials.",
            ["Diag_Title"] = "System Diagnostics & Self-Healing Wizard",
            ["Diag_RunBtn"] = "🔍 Run Health Check",
            ["Diag_AutoRepairBtn"] = "🔧 Auto-Repair All Issues",
            ["SafeChild_Title"] = "Safe Child Shield (Parental Protection)",
            ["SafeChild_Desc"] = "One-click protection shielding children from adult content, gambling, and addictive gaming.",
            ["SafeChild_Enable"] = "👶 Enable Child Shield",
            ["SafeChild_Active"] = "🛡️ SHIELD ACTIVE (Click to Unlock)",
            ["SafeChild_Adult"] = "🔞 Block Adult Websites & Online Gambling",
            ["SafeChild_AdultDesc"] = "Restricts adult entertainment sites, NSFW forums, sexually explicit content, and gambling/betting platforms.",
            ["SafeChild_Social"] = "📱 Restrict Social Media Browsing",
            ["SafeChild_SocialDesc"] = "Blocks distracting social feeds including TikTok, Instagram, Facebook, Snapchat, Reddit, and Twitter/X.",
            ["SafeChild_Gaming"] = "🎮 Block Addictive Games & Launchers",
            ["SafeChild_GamingDesc"] = "Automatically terminates Roblox, Steam, Epic Games, Valorant, Riot Client, Minecraft, and blocks web games.",
            ["SafeChild_SafeSearch"] = "🔍 Enforce Strict Search Engine SafeSearch",
            ["SafeChild_SafeSearchDesc"] = "Forces family-safe strict filtering on Google, Bing, YouTube, and DuckDuckGo search queries.",
            ["SafeChild_Vpn"] = "🛡️ Block VPNs, Tor & Web Unblockers",
            ["SafeChild_VpnDesc"] = "Terminates VPN clients (ProtonVPN, NordVPN, Windscribe, WireGuard, Tor) and blocks proxy unblocker websites.",
            ["Settings_DaemonTitle"] = "Background Worker Service Daemon",
            ["Settings_PinTitle"] = "Master PIN Authentication",
            ["Settings_PinCurrent"] = "Current PIN",
            ["Settings_PinNew"] = "New PIN",
            ["Settings_PinConfirm"] = "Confirm New PIN",
            ["Settings_PinUpdateBtn"] = "Update PIN",
            ["Settings_LanguageTitle"] = "Interface Language / අතුරුමුහුණත් භාෂාව",
            ["Settings_LanguageDesc"] = "Select your preferred language. All views update instantly without restarting.",
            ["Settings_LockTitle"] = "Lock Session",
            ["Settings_LockDesc"] = "Return to the authentication gate to prevent unauthorized configuration changes.",
            ["Settings_LockBtn"] = "🔒 Lock Dashboard",
            ["Settings_FeedbackTitle"] = "💬 Send Feedback & Bug Reports",
            ["Settings_FeedbackDesc"] = "Found a bug, want a new feature, or have a Sinhala translation suggestion? Send it directly to the CrackerBlock team.",
            ["Settings_FeedbackCategory"] = "Category:",
            ["Settings_FeedbackEmail"] = "Your Email (Optional, for reply):",
            ["Settings_FeedbackMessage"] = "Message:",
            ["Settings_FeedbackSendBtn"] = "📨 Send Feedback",
            ["Settings_AboutTitle"] = "ℹ️ About CrackerBlock Guardian",
            ["Settings_AboutDesc"] = "Windows App & Web Guardian with Anti-Tamper Service Lock, Safe Child Shield, and Ed25519 Signed Licensing.",
            ["Settings_AboutVersion"] = "Installed Version",
            ["Settings_AboutPlatform"] = "Platform & Runtime",
            ["Settings_CheckUpdatesBtn"] = "🔄 Check for Updates",
            ["Settings_DownloadUpdateBtn"] = "⬇️ Download Latest Update",

            // Logs View
            ["Logs_Title"] = "Productivity & Distraction Analytics",
            ["Logs_Subtitle"] = "Live distraction telemetry, time saved, top intercepted apps/domains, and forensic audit trail.",
            ["Logs_RangeToday"] = "Today",
            ["Logs_RangeWeek"] = "Past 7 Days",
            ["Logs_RangeAllTime"] = "All Time",
            ["Logs_TotalBlocks"] = "TOTAL BLOCKS",
            ["Logs_TimePreserved"] = "TIME PRESERVED",
            ["Logs_TimePreservedDesc"] = "Est. 5 mins / distraction saved",
            ["Logs_FocusScore"] = "FOCUS SCORE",
            ["Logs_FocusScoreDesc"] = "Based on sprints & policy adherence",
            ["Logs_TamperIntercepts"] = "TAMPER INTERCEPTS",
            ["Logs_SearchHint"] = "Filter logs by event or process...",
            ["Logs_Export"] = "📥 Export CSV",
            ["Logs_Refresh"] = "🔄 Refresh",
            ["Logs_Clear"] = "🗑️ Clear Logs",
            ["Logs_ColTime"] = "Timestamp (UTC)",
            ["Logs_ColEvent"] = "Event Category",
            ["Logs_ColDesc"] = "Details & Parameters"
        };

        private static readonly Dictionary<string, string> SinhalaTranslations = new(StringComparer.OrdinalIgnoreCase)
        {
            // Navigation & Brand
            ["Nav_Applications"] = "ඇප්ස් (Apps)",
            ["Nav_Websites"] = "වෙබ් අඩවි",
            ["Nav_Schedules"] = "කාලසටහන් සහ Focus",
            ["Nav_Logs"] = "වාර්තා සහ සටහන්",
            ["Nav_Settings"] = "සැකසුම් සහ ආරක්ෂාව",
            ["Nav_LockDashboard"] = "පුවරුව ලොක් කරන්න",
            ["Brand_Title"] = "CRACKERBLOCK",
            ["Brand_Subtitle"] = "ඇප් සහ වෙබ් පාලනය v2.0",
            ["Status_ServiceActive"] = "ආරක්ෂාව සක්‍රීයයි",
            ["Status_ServiceOffline"] = "සේවාව නැවතී ඇත",
            ["Btn_StartService"] = "ආරක්ෂාව අරඹන්න",
            ["Tip_StartEngine"] = "පසුබිම් ආරක්ෂණ සේවාව සක්‍රීය කිරීමට ක්ලික් කරන්න (Admin අවසරය අවශ්‍යයි)",
            ["Tip_ToggleSidebar"] = "පැති මෙනුව කුඩා / විශාල කරන්න",
            ["Trial_EvaluationBadge"] = "දින 3 අත්හදා බැලීම",
            ["Trial_ExpiredTitle"] = "අත්හදා බැලීමේ කාලය අවසන්",
            ["Trial_ExpiredDesc"] = "CrackerBlock දින 3 අත්හදා බැලීමේ කාලය අවසන් වී ඇත. දිගටම සියලු පහසුකම් භාවිතා කිරීමට කරුණාකර ඔබේ License Key එක ඇතුළත් කරන්න.",
            ["Trial_DeviceId"] = "Device ID:",
            ["Trial_KeyPrompt"] = "License Key එක ඇතුළත් කරන්න (උදා: CB-XXXX-XXXX-XXXX):",
            ["Trial_ActivateBtn"] = "සක්‍රිය කරන්න",
            ["Trial_BuyBtn"] = "License මිලදී ගන්න",
            ["Trial_ExitBtn"] = "ඉවත් වන්න",
            ["Settings_LicenseTitle"] = "🔑 License සක්‍රිය කිරීම සහ PC මාරු කිරීම",
            ["Settings_DeactivatePcBtn"] = "🔄 මෙම PC එකෙන් ඉවත් කරන්න",
            ["Trial_ActiveStatus"] = "දින 3 අත්හදා බැලීම සක්‍රීයයි",
            ["Lang_English"] = "English",
            ["Lang_Sinhala"] = "සිංහල",
            ["Lang_Selector"] = "භාෂාව / Language",

            // Lock Screen
            ["Lock_WelcomeBack"] = "ආයුබෝවන්",
            ["Lock_EnterMasterPin"] = "පිවිසීමට ඔබේ PIN අංකය ඇතුළත් කරන්න",
            ["Lock_EnterPinTitle"] = "PIN අංකය ඇතුළත් කරන්න",
            ["Lock_EnterPinDesc"] = "CrackerBlock පාලන පුවරුව විවෘත කිරීමට ඔබේ ඉලක්කම් 4-8 PIN අංකය ඇතුළත් කරන්න.",
            ["Lock_SetupTitle"] = "මුල් සැකසුම: නව PIN අංකයක් සාදන්න (ඉලක්කම් 4-8)",
            ["Lock_SetupDesc"] = "ඇප්ස් සහ වෙබ් අඩවි අවහිර කිරීම් ආරක්ෂා කිරීමට ඉලක්කම් 4-8 ක PIN අංකයක් සාදන්න.",
            ["Lock_PinLabel"] = "PIN අංකය",
            ["Lock_MasterPin"] = "PIN අංකය",
            ["Lock_ConfirmPin"] = "PIN අංකය නැවත ඇතුළත් කරන්න",
            ["Lock_ConfirmPinLabel"] = "PIN අංකය නැවත ඇතුළත් කරන්න",
            ["Lock_ShowPin"] = "PIN පෙන්වන්න",
            ["Lock_HidePin"] = "PIN සඟවන්න",
            ["Lock_UnlockBtn"] = "විවෘත කරන්න",
            ["Lock_UnlockButton"] = "විවෘත කරන්න",
            ["Lock_SetupBtn"] = "සුරකින්න සහ ආරක්ෂාව අරඹන්න",
            ["Lock_SetPinButton"] = "PIN සුරකින්න",
            ["Lock_SecurityNotice"] = "අනවසර වෙනස්කම් වලින් ආරක්ෂා කර ඇත",
            ["Lock_SecurityNote"] = "🔒 ආරක්ෂිතයි: වැරදි PIN උත්සාහයන් ස්වයංක්‍රීයව සටහන් වේ.",
            ["Lock_PinRequirements"] = "PIN අංකය ඉලක්කම් 4 සිට 8 දක්වා විය යුතුය.",
            ["Lock_RecoveryGeneratedBanner"] = "🔑 හදිසි Recovery Key එක සාදා ඇත",
            ["Lock_RecoveryModeBanner"] = "⚠️ අමතක වූ PIN අංකය වෙනස් කිරීම",
            ["Lock_RecoveryTitle"] = "🔑 හදිසි Recovery Key",
            ["Lock_RecoverySaveWarning"] = "කරුණාකර මෙම Recovery Key එක ආරක්ෂිතව ලියා තබාගන්න. ඔබට කවදා හෝ PIN අංකය අමතක වුවහොත්, නව PIN අංකයක් දැමීමට මෙය අවශ්‍ය වේ.",
            ["Lock_RecoveryProceedBtn"] = "පාලන පුවරුවට යන්න ➔",
            ["Lock_RecoveryKeyPrompt"] = "Recovery Key එක (CB-XXXX-XXXX-XXXX)",
            ["Lock_RecoveryNewPin"] = "නව PIN අංකය (අවම ඉලක්කම් 4)",
            ["Lock_RecoveryConfirmPin"] = "නව PIN අංකය නැවත ඇතුළත් කරන්න",
            ["Lock_RecoverySubmitBtn"] = "PIN වෙනස් කර විවෘත කරන්න",
            ["Lock_RecoveryBackBtn"] = "← ආපසු PIN තිරයට",
            ["Lock_ForgotPinBtn"] = "🔑 PIN අංකය අමතකද? Recovery Key එකෙන් වෙනස් කරන්න",
            ["Settings_RecoveryTitle"] = "🔑 හදිසි Recovery Key",
            ["Settings_RecoveryGenerateBtn"] = "නව Recovery Key එකක් සාදන්න",

            // Applications View
            ["Apps_Title"] = "ඇප්ස් අවහිර කිරීම (App Blocker)",
            ["Apps_Subtitle"] = "අවධානය බිඳෙන ඇප්ස්, ගේම්ස් සහ අනවශ්‍ය මෘදුකාංග අවහිර කරන්න.",
            ["Apps_AddNew"] = "අලුත් ඇප් එකක් අවහිර කරන්න",
            ["Apps_ProcessName"] = "ඇප් එකේ නම (.exe):",
            ["Apps_ProcessHint"] = "උදා: discord.exe, steam.exe, chrome.exe",
            ["Apps_BrowseExe"] = "📁 .exe තෝරන්න",
            ["Apps_PickRunning"] = "⚡ දැනට විවෘත ඇප් එකක් තෝරන්න",
            ["Apps_PopularShortcuts"] = "ජනප්‍රිය ඇප්ස්:",
            ["Apps_Schedule"] = "වේලාව / කාලසටහන:",
            ["Apps_Always"] = "සැමවිටම",
            ["Apps_BtnAdd"] = "+ ඇප් එක එකතු කරන්න",
            ["Apps_ManagedRules"] = "අවහිර කර ඇති ඇප්ස් ලැයිස්තුව",
            ["Apps_ActiveCount"] = "සක්‍රීය ඇප් නීති",
            ["Apps_NoRules"] = "තවම කිසිම ඇප් එකක් අවහිර කර නැත. ඉහතින් ඇප් එකක් තෝරා එකතු කරන්න.",
            ["Apps_ColProcess"] = "ඇප් එකේ නම",
            ["Apps_ColSchedule"] = "කාලසටහන",
            ["Apps_ColStatus"] = "තත්ත්වය",
            ["Apps_ColActions"] = "ක්‍රියාමාර්ග",
            ["Apps_Unlock15m"] = "🔓 විනාඩි 15ක් ඉඩ දෙන්න",
            ["Apps_Relock"] = "🔒 දැන්ම අවහිර කරන්න",
            ["Apps_Unlock30m"] = "විනාඩි 30",
            ["Apps_Unlock60m"] = "පැය 1",
            ["Apps_Delete"] = "මකන්න",
            ["Apps_RunningTitle"] = "දැනට ක්‍රියාත්මක ඇප් එකක් තෝරන්න",
            ["Apps_SearchPlaceholder"] = "ඇප් එකේ නම සොයන්න...",
            ["Apps_Cancel"] = "අවලංගු කරන්න",
            ["Apps_ActiveState"] = "සක්‍රීයයි",
            ["Apps_DisabledState"] = "අක්‍රීයයි",

            // Websites View
            ["Web_Title"] = "වෙබ් අඩවි අවහිර කිරීම",
            ["Web_Subtitle"] = "අනවශ්‍ය වෙබ් අඩවි අවහිර කරන්න හෝ වෙනත් ප්‍රයෝජනවත් වෙබ් අඩවියකට යොමු කරන්න.",
            ["Web_AddNew"] = "අලුත් වෙබ් අඩවියක් අවහිර කරන්න",
            ["Web_DomainName"] = "අවහිර කළ යුතු වෙබ් අඩවිය:",
            ["Web_DomainHint"] = "උදා: facebook.com, youtube.com, reddit.com",
            ["Web_RedirectUrl"] = "වෙනත් අඩවියකට යොමු කරන්න (අවශ්‍ය නම්):",
            ["Web_RedirectHint"] = "උදා: wikipedia.org, google.com",
            ["Web_Schedule"] = "වේලාව / කාලසටහන:",
            ["Web_BtnAdd"] = "+ වෙබ් අඩවිය එකතු කරන්න",
            ["Web_ActiveRules"] = "අවහිර කර ඇති වෙබ් අඩවි",
            ["Web_NoRules"] = "තවම කිසිම වෙබ් අඩවියක් අවහිර කර නැත. ඉහතින් වෙබ් අඩවියක් එකතු කරන්න.",
            ["Web_ColDomain"] = "වෙබ් අඩවිය",
            ["Web_ColRedirect"] = "යොමු කරන අඩවිය",
            ["Web_ColSchedule"] = "කාලසටහන",
            ["Web_ColStatus"] = "තත්ත්වය",
            ["Web_ColActions"] = "ක්‍රියාමාර්ග",
            ["Web_DirectBlock"] = "සම්පූර්ණයෙන් අවහිරයි (Blocked)",
            ["Web_Chain"] = "🔗 යොමු කරන්න",
            ["Web_ActiveState"] = "සක්‍රීයයි",
            ["Web_DisabledState"] = "අක්‍රීයයි",

            // Schedules View
            ["Sched_Title"] = "කාලසටහන් සහ Focus Timer",
            ["Sched_Subtitle"] = "පාඩම් හෝ වැඩ කරන වේලාවට Focus Timer එක දමන්න, නැත්නම් ස්වයංක්‍රීය කාලසටහන් සකසන්න.",
            ["Sched_HeroCardTitle"] = "🍅 Focus Timer සහ දැඩි අගුළු මාදිලිය",
            ["Sched_FocusTitle"] = "⚡ Focus Timer සැසිය",
            ["Sched_FocusDesc"] = "තෝරාගත් වේලාව අවසන් වන තුරු බාධා වන ඇප්ස් සහ වෙබ් අඩවි අවහිර කර තබයි.",
            ["Sched_Nuclear"] = "දැඩි අගුළු මාදිලිය (වේලාව ඉවර වෙනකම් PIN එකෙන්වත් නවත්වන්න බෑ)",
            ["Sched_StrictNuclear"] = "⚡ දැඩි අගුළු මාදිලිය (Strict Lock)",
            ["Sched_StrictNuclearDesc"] = "ටයිමරය අවසන් වන තුරු PIN අංකයෙන් හෝ වෙනත් ක්‍රමයකින් නවත්වන්න බැරි වෙයි.",
            ["Sched_SelectPreset"] = "වේලාව තෝරන්න:",
            ["Sched_CustomMinsLabel"] = "වෙනත් (විනාඩි):",
            ["Sched_WhatGetsBlockedTitle"] = "🛡️ මෙම Focus සැසියේදී අවහිර වන දේවල්:",
            ["Sched_BlockedAppsLabel"] = "ඇප්ස්:",
            ["Sched_BlockedWebsLabel"] = "වෙබ් අඩවි:",
            ["Sched_NoRulesWarning"] = "⚠️ ඔබ තවම අවහිර කරන්න ඇප්ස් හෝ වෙබ් අඩවි එකතු කර නැහැ! මුලින්ම ඇප්ස් හෝ වෙබ් අඩවි පිටුවෙන් අවහිර කළ යුතු දේවල් එකතු කරන්න.",
            ["Sched_FillQuickTestBtn"] = "🧪 මිනිත්තු 2 පරීක්ෂාව",
            ["Sched_StartSprint"] = "Focus Timer පටන් ගන්න",
            ["Sched_StartSprintBtn"] = "▶️ Focus Timer පටන් ගන්න",
            ["Sched_EndSprint"] = "Focus Timer නවත්වන්න",
            ["Sched_NuclearActive"] = "🔒 දැඩි අගුළු මාදිලිය සක්‍රීයයි (නැවැත්විය නොහැක)",
            ["Sched_CustomWindows"] = "ඔබේ කාලසටහන් (Custom Schedules)",
            ["Sched_CustomSubtitle"] = "ඔබේ පාඩම්, වැඩ හෝ රාත්‍රී වේලාවන්ට ගැලපෙන කාලසටහන් මෙතැනින් සාදාගන්න.",
            ["Sched_HowItWorks"] = "💡 කාලසටහන් භාවිතා කරන හැටි",
            ["Sched_Explanation"] = "මෙහි සාදන කාලසටහන්, ඇප්ස් හෝ වෙබ් අඩවි එකතු කරන විට 'කාලසටහන' යටතේ තෝරාගත හැක.",
            ["Sched_AddWindow"] = "+ කාලසටහනක් එකතු කරන්න",
            ["Sched_AddWindowBtn"] = "➕ කාලසටහනක් එකතු කරන්න",
            ["Sched_Name"] = "කාලසටහනේ නම:",
            ["Sched_Days"] = "ක්‍රියාත්මක දින:",
            ["Sched_Hours"] = "වේලාව:",
            ["Sched_StartPrompt"] = "ආරම්භය (HH:mm)",
            ["Sched_EndPrompt"] = "අවසානය (HH:mm)",
            ["Sched_StandardPresets"] = "සාමාන්‍ය කාලසටහන්",
            ["Sched_StandardPresetsDesc"] = "පෙර සකසා ඇති වැඩ සහ පාඩම් කාලසටහන්.",

            // Settings View
            ["Settings_Title"] = "සැකසුම් සහ ආරක්ෂාව",
            ["Settings_Subtitle"] = "පසුබිම් සේවාව, ළමා ආරක්ෂාව, License සහ PIN අංකය මෙතැනින් පාලනය කරන්න.",
            ["Diag_Title"] = "පද්ධති පරීක්ෂාව සහ ස්වයංක්‍රීය පිළිසකර කිරීම",
            ["Diag_RunBtn"] = "🔍 පද්ධතිය පරීක්ෂා කරන්න",
            ["Diag_AutoRepairBtn"] = "🔧 සියලු ගැටලු හදන්න",
            ["SafeChild_Title"] = "ළමා ආරක්ෂණ මාදිලිය (Safe Child Shield)",
            ["SafeChild_Desc"] = "වැඩිහිටි අඩවි, සූදු සහ ඇබ්බැහි වන ගේම්ස් වලින් දරුවන් ආරක්ෂා කරන්න එක ක්ලික් එකකින් සක්‍රීය කරන්න.",
            ["SafeChild_Enable"] = "👶 ළමා ආරක්ෂාව සක්‍රීය කරන්න",
            ["SafeChild_Active"] = "🛡️ ළමා ආරක්ෂාව සක්‍රීයයි (අක්‍රීය කිරීමට ක්ලික් කරන්න)",
            ["SafeChild_Adult"] = "🔞 වැඩිහිටි සහ සූදු වෙබ් අඩවි අවහිර කරන්න",
            ["SafeChild_AdultDesc"] = "අසභ්‍ය වෙබ් අඩවි, වැඩිහිටි අන්තර්ගතයන් සහ ඔට්ටු/සූදු වෙබ් අඩවි සම්පූර්ණයෙන්ම අවහිර කරයි.",
            ["SafeChild_Social"] = "📱 සමාජ මාධ්‍ය (Social Media) අවහිර කරන්න",
            ["SafeChild_SocialDesc"] = "TikTok, Instagram, Facebook, Snapchat, Reddit සහ X (Twitter) අවහිර කරයි.",
            ["SafeChild_Gaming"] = "🎮 පරිගණක ගේම්ස් අවහිර කරන්න",
            ["SafeChild_GamingDesc"] = "Roblox, Steam, Epic Games, Valorant, Minecraft සහ ඔන්ලයින් ගේම්ස් අඩවි අවහිර කරයි.",
            ["SafeChild_SafeSearch"] = "🔍 SafeSearch සැමවිටම සක්‍රීයව තබන්න",
            ["SafeChild_SafeSearchDesc"] = "Google, Bing, YouTube සහ DuckDuckGo සෙවුම් වල දරුවන්ට සුදුසු ප්‍රතිඵල පමණක් පෙන්වයි.",
            ["SafeChild_Vpn"] = "🛡️ VPN, Tor සහ අනවසර Proxy අවහිර කරන්න",
            ["SafeChild_VpnDesc"] = "ProtonVPN, NordVPN, WireGuard, Tor වැනි VPN ඇප්ස් සහ අවහිර මගහරින වෙබ් අඩවි නවත්වයි.",
            ["Settings_DaemonTitle"] = "පසුබිම් ආරක්ෂණ සේවාව",
            ["Settings_PinTitle"] = "PIN අංකය වෙනස් කිරීම",
            ["Settings_PinCurrent"] = "දැනට තියෙන PIN අංකය",
            ["Settings_PinNew"] = "නව PIN අංකය",
            ["Settings_PinConfirm"] = "නව PIN අංකය නැවත ඇතුළත් කරන්න",
            ["Settings_PinUpdateBtn"] = "PIN වෙනස් කරන්න",
            ["Settings_LanguageTitle"] = "භාෂාව / Interface Language",
            ["Settings_LanguageDesc"] = "ඔබට පහසු භාෂාව තෝරන්න. ඇප් එක වසා දැමීමකින් තොරව ක්ෂණිකව මාරු වේ.",
            ["Settings_LockTitle"] = "පුවරුව ලොක් කරන්න",
            ["Settings_LockDesc"] = "වෙනත් අය වෙනස්කම් කිරීම වැළැක්වීමට නැවත PIN තිරයට යන්න.",
            ["Settings_LockBtn"] = "🔒 පුවරුව ලොක් කරන්න",
            ["Settings_FeedbackTitle"] = "💬 ඔබේ අදහස් සහ ගැටලු දන්වන්න (Feedback)",
            ["Settings_FeedbackDesc"] = "කිසියම් දෝෂයක්, අලුත් අදහසක් හෝ සිංහල පරිවර්තන යෝජනාවක් ඇත්නම් කෙලින්ම අප වෙත එවන්න.",
            ["Settings_FeedbackCategory"] = "වර්ගය:",
            ["Settings_FeedbackEmail"] = "ඔබේ Email ලිපිනය (අවශ්‍ය නම්):",
            ["Settings_FeedbackMessage"] = "පණිවිඩය:",
            ["Settings_FeedbackSendBtn"] = "📨 අදහස යවන්න",
            ["Settings_AboutTitle"] = "ℹ️ CrackerBlock පිළිබඳව සහ යාවත්කාලීන (About & Updates)",
            ["Settings_AboutDesc"] = "Windows ඇප්ස් සහ වෙබ් පාලනය, ළමා ආරක්ෂාව සහ ආරක්ෂිත පසුබිම් එන්ජිම.",
            ["Settings_AboutVersion"] = "දැනට ඇති අනුවාදය (Version)",
            ["Settings_AboutPlatform"] = "පද්ධතිය (Platform)",
            ["Settings_CheckUpdatesBtn"] = "🔄 Updates පරීක්ෂා කරන්න",
            ["Settings_DownloadUpdateBtn"] = "⬇️ නව Update එක බාගත කරන්න",

            // Logs View
            ["Logs_Title"] = "වාර්තා සහ සටහන්",
            ["Logs_Subtitle"] = "අවහිර කළ ඇප්ස්, වෙබ් අඩවි, ඉතිරි වූ කාලය සහ සිදුවීම් විස්තර මෙතැනින් බලන්න.",
            ["Logs_RangeToday"] = "අද",
            ["Logs_RangeWeek"] = "පසුගිය දින 7",
            ["Logs_RangeAllTime"] = "සියල්ලම",
            ["Logs_TotalBlocks"] = "මුළු අවහිර කිරීම්",
            ["Logs_TimePreserved"] = "ඉතිරි වූ කාලය",
            ["Logs_TimePreservedDesc"] = "එක් අවහිර කිරීමකට ~විනාඩි 5ක් ඉතිරි වේ",
            ["Logs_FocusScore"] = "අවධාන ලකුණු",
            ["Logs_FocusScoreDesc"] = "Focus සැසි සහ නීති පිළිපැදීම අනුව",
            ["Logs_TamperIntercepts"] = "අනවසර උත්සාහයන්",
            ["Logs_SearchHint"] = "ඇප් එකේ නම හෝ සිදුවීම සොයන්න...",
            ["Logs_Export"] = "📥 CSV බාගත කරන්න",
            ["Logs_Refresh"] = "🔄 යාවත්කාලීන කරන්න",
            ["Logs_Clear"] = "🗑️ සටහන් මකන්න",
            ["Logs_ColTime"] = "වේලාව (UTC)",
            ["Logs_ColEvent"] = "වර්ගය",
            ["Logs_ColDesc"] = "විස්තරය"
        };

        #endregion
    }

    /// <summary>
    /// Markup extension for XAML to enable clean dynamic localized strings: {loc:Loc KeyName}
    /// </summary>
    [MarkupExtensionReturnType(typeof(object))]
    public class LocExtension : MarkupExtension
    {
        public string Key { get; set; } = string.Empty;

        public LocExtension() { }

        public LocExtension(string key)
        {
            Key = key;
        }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            if (string.IsNullOrEmpty(Key)) return string.Empty;

            var binding = new Binding($"[{Key}]")
            {
                Source = LocalizationManager.Instance,
                Mode = BindingMode.OneWay
            };

            return binding.ProvideValue(serviceProvider);
        }
    }
}
