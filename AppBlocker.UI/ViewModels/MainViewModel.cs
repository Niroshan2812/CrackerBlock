using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using AppBlocker.Core.Security;
using AppBlocker.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppBlocker.UI.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private readonly IpcClientService _ipcClient;
        private readonly IPinSecurityService _pinService;
        private readonly DispatcherTimer _heartbeatTimer;

        [ObservableProperty]
        private bool _isAuthenticated;

        [ObservableProperty]
        private int _selectedTabIndex;

        [ObservableProperty]
        private bool _isServiceConnected;

        [ObservableProperty]
        private bool _isBlockingPaused;

        [ObservableProperty]
        private string _serviceStatusBadge = "Connecting to Service...";

        [ObservableProperty]
        private bool _isSidebarCollapsed;

        [ObservableProperty]
        private double _sidebarWidth = 260;

        [ObservableProperty]
        private bool _isTrialExpired;

        [ObservableProperty]
        private string _trialRemainingText = "";

        [ObservableProperty]
        private string _machineId = "";

        [ObservableProperty]
        private string _activationKeyInput = "";

        [ObservableProperty]
        private string _activationMessage = "";

        [ObservableProperty]
        private bool _isActivationSuccess;

        [RelayCommand]
        public void ToggleSidebar()
        {
            IsSidebarCollapsed = !IsSidebarCollapsed;
            SidebarWidth = IsSidebarCollapsed ? 68 : 260;
        }

        public LocalizationManager Loc => LocalizationManager.Instance;

        [RelayCommand]
        public void ToggleLanguage()
        {
            LocalizationManager.Instance.ToggleLanguage();
        }

        [RelayCommand]
        public void SetLanguageEnglish()
        {
            LocalizationManager.Instance.SetLanguage(AppLanguage.English);
        }

        [RelayCommand]
        public void SetLanguageSinhala()
        {
            LocalizationManager.Instance.SetLanguage(AppLanguage.Sinhala);
        }

        public IPinSecurityService PinService => _pinService;
        public IpcClientService IpcClient => _ipcClient;

        public LockScreenViewModel LockScreenVM { get; }
        public AppsViewModel AppsVM { get; }
        public WebsitesViewModel WebsitesVM { get; }
        public SchedulesViewModel SchedulesVM { get; }
        public LogsViewModel LogsVM { get; }
        public SettingsViewModel SettingsVM { get; }

        public MainViewModel()
        {
            _ipcClient = new IpcClientService();
            _pinService = new PinSecurityService();

            LockScreenVM = new LockScreenViewModel(_pinService, OnAuthenticated, OnAuthenticatedWithPin);
            AppsVM = new AppsViewModel(_ipcClient);
            WebsitesVM = new WebsitesViewModel(_ipcClient);
            SchedulesVM = new SchedulesViewModel(_ipcClient);
            LogsVM = new LogsViewModel();
            SettingsVM = new SettingsViewModel(_ipcClient, _pinService, Lock);

            MachineId = TrialLicenseService.Instance.MachineId;
            UpdateTrialState();

            // Listen to language changes to update localized dynamic status badges
            LocalizationManager.Instance.LanguageChanged += _ =>
            {
                UpdateServiceStatusBadge();
                UpdateTrialState();
            };

            // Heartbeat to check if AppBlocker.Service daemon is online and track trial status
            _heartbeatTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _heartbeatTimer.Tick += async (s, e) =>
            {
                UpdateTrialState();
                await CheckServiceStatusAsync();
            };
            _heartbeatTimer.Start();
        }

        public async Task InitializeAsync(bool allowAutoElevate = true)
        {
            await CheckServiceStatusAsync();

            // Seamless 1-Click Auto-Start:
            // Only prompt to auto-install/start when opened interactively (never during silent --tray Windows startup)
            if (allowAutoElevate && !IsServiceConnected && !ServiceInstallerHelper.IsServiceRunning())
            {
                ServiceInstallerHelper.EnsureServiceStartedElevated();
                await Task.Delay(1200);
                await CheckServiceStatusAsync();
            }

            // Fail-Safe Internet & Proxy Recovery:
            // Even if the service is starting up, directly probe TCP port 127.0.0.1:18888.
            // If Windows proxy still points to 18888 while NOTHING is listening on 18888, immediately
            // disable the dangling proxy so the user never loses internet after a reboot or crash.
            if (!IsServiceConnected || !await IsLocalProxyListeningAsync(18888))
            {
                EnsureFailSafeProxyDisabled();
            }

            await LockScreenVM.InitializeAsync();
        }

        private static async Task<bool> IsLocalProxyListeningAsync(int port)
        {
            try
            {
                using var tcp = new System.Net.Sockets.TcpClient();
                var connectTask = tcp.ConnectAsync("127.0.0.1", port);
                var completed = await Task.WhenAny(connectTask, Task.Delay(350));
                return completed == connectTask && tcp.Connected;
            }
            catch
            {
                return false;
            }
        }

        public static void EnsureFailSafeProxyDisabled()
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", writable: true);
                var enabled = key?.GetValue("ProxyEnable") as int? ?? 0;
                var server = key?.GetValue("ProxyServer") as string ?? string.Empty;
                if (server.Contains("18888", StringComparison.OrdinalIgnoreCase))
                {
                    if (enabled == 1)
                    {
                        key?.SetValue("ProxyEnable", 0, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                    try { key?.DeleteValue("ProxyServer", throwOnMissingValue: false); } catch { }
                    Core.Enforcement.HttpsProxyFilteringEngine.NotifyWinINet();
                }
            }
            catch { }
        }

        [RelayCommand]
        public async Task StartServiceAsync()
        {
            ServiceInstallerHelper.EnsureServiceStartedElevated();
            await Task.Delay(1200);
            await CheckServiceStatusAsync();
        }

        private async void OnAuthenticatedWithPin(string verifiedPin)
        {
            if (!string.IsNullOrWhiteSpace(verifiedPin))
            {
                try
                {
                    await _ipcClient.AuthenticateSessionAsync(verifiedPin);
                }
                catch { }
            }
        }

        private async void OnAuthenticated()
        {
            try
            {
                IsAuthenticated = true;
                SelectedTabIndex = 0;
                await AppsVM.LoadRulesAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Auth transition error: {ex.Message}");
            }
        }

        partial void OnSelectedTabIndexChanged(int value)
        {
            _ = LoadTabDataAsync(value);
        }

        public async Task OnTabChangedAsync(int newIndex)
        {
            if (SelectedTabIndex != newIndex)
            {
                SelectedTabIndex = newIndex;
            }
            else
            {
                await LoadTabDataAsync(newIndex);
            }
        }

        public async Task LoadTabDataAsync(int newIndex)
        {
            switch (newIndex)
            {
                case 0:
                    await AppsVM.LoadRulesAsync();
                    break;
                case 1:
                    await WebsitesVM.LoadRulesAsync();
                    break;
                case 2:
                    // Schedules is timer-driven
                    break;
                case 3:
                    await LogsVM.LoadLogsAsync();
                    break;
                case 4:
                    await SettingsVM.RefreshStateAsync();
                    break;
            }
        }

        [RelayCommand]
        public void Lock()
        {
            IsAuthenticated = false;
            _ = _ipcClient.RevokeSessionAsync();
            _ = LockScreenVM.InitializeAsync();
        }

        public async Task<bool> PauseBlockingAsync(int minutes)
        {
            try
            {
                var resp = await _ipcClient.PauseBlockingAsync(minutes);
                if (resp.Success)
                {
                    IsBlockingPaused = true;
                    await CheckServiceStatusAsync();
                    return true;
                }
            }
            catch { }
            return false;
        }

        public async Task<bool> ResumeBlockingAsync()
        {
            try
            {
                var resp = await _ipcClient.ResumeBlockingAsync();
                if (resp.Success)
                {
                    IsBlockingPaused = false;
                    await CheckServiceStatusAsync();
                    return true;
                }
            }
            catch { }
            return false;
        }

        private async Task CheckServiceStatusAsync()
        {
            try
            {
                var status = await _ipcClient.GetStatusAsync();
                if (status != null)
                {
                    IsServiceConnected = true;
                    IsBlockingPaused = status.IsBlockingPaused;
                }
                else
                {
                    IsServiceConnected = false;
                }
            }
            catch
            {
                IsServiceConnected = false;
            }
            UpdateServiceStatusBadge();
        }

        private void UpdateServiceStatusBadge()
        {
            if (IsServiceConnected)
            {
                ServiceStatusBadge = IsBlockingPaused 
                    ? (LocalizationManager.Instance.IsSinhala ? "ආරක්ෂණය තාවකාලිකව නවතා ඇත" : "Protection Paused (Daemon Active)")
                    : LocalizationManager.Instance.Get("Status_ServiceActive");
            }
            else
            {
                ServiceStatusBadge = LocalizationManager.Instance.Get("Status_ServiceOffline");
            }
        }

        public void UpdateTrialState()
        {
            IsTrialExpired = TrialLicenseService.Instance.IsTrialExpired;
            TrialRemainingText = TrialLicenseService.Instance.GetFormattedRemainingTime(LocalizationManager.Instance.IsSinhala);
        }

        [RelayCommand]
        public async Task ActivateLicenseAsync()
        {
            if (string.IsNullOrWhiteSpace(ActivationKeyInput))
            {
                ActivationMessage = LocalizationManager.Instance.IsSinhala
                    ? "කරුණාකර License Key එක ඇතුළත් කරන්න."
                    : "Please enter a valid activation key.";
                IsActivationSuccess = false;
                return;
            }

            var (ok, msg) = await TrialLicenseService.Instance.ActivateOnlineAsync(ActivationKeyInput);
            if (ok)
            {
                IsActivationSuccess = true;
                ActivationMessage = LocalizationManager.Instance.IsSinhala
                    ? "License එක සාර්ථකව සක්‍රිය කළා!"
                    : msg;
                UpdateTrialState();
            }
            else
            {
                IsActivationSuccess = false;
                ActivationMessage = LocalizationManager.Instance.IsSinhala
                    ? $"සක්‍රිය කිරීම අසාර්ථකයි: {msg}"
                    : msg;
            }
        }

        [RelayCommand]
        public void OpenBuyWebsite()
        {
            try
            {
                using var client = new LicenseServerClient();
                var url = client.BuildCheckoutUrl(MachineId);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch { }
        }

        [RelayCommand]
        public void ExitApplication()
        {
            System.Windows.Application.Current.Shutdown();
        }
    }
}
