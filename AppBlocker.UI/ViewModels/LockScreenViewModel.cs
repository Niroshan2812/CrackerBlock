using System;
using System.Threading.Tasks;
using AppBlocker.Core.Security;
using AppBlocker.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppBlocker.UI.ViewModels
{
    public partial class LockScreenViewModel : ObservableObject
    {
        private readonly IPinSecurityService _pinService;
        private readonly Action _onAuthenticated;
        private readonly Action<string>? _onAuthenticatedWithPin;
        private string _lastVerifiedPin = string.Empty;

        public LocalizationManager Loc => LocalizationManager.Instance;

        [RelayCommand]
        public void ToggleLanguage()
        {
            LocalizationManager.Instance.ToggleLanguage();
        }

        [ObservableProperty]
        private bool _isSetupMode;

        [ObservableProperty]
        private string _pinInput = string.Empty;

        [ObservableProperty]
        private string _confirmPinInput = string.Empty;

        [ObservableProperty]
        private bool _isPinVisible;

        [ObservableProperty]
        private bool _isConfirmPinVisible;

        [RelayCommand]
        private void TogglePinVisibility()
        {
            IsPinVisible = !IsPinVisible;
        }

        [RelayCommand]
        private void ToggleConfirmPinVisibility()
        {
            IsConfirmPinVisible = !IsConfirmPinVisible;
        }

        [ObservableProperty]
        private string _statusMessage = string.Empty;

        [ObservableProperty]
        private bool _isError;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isRecoveryMode;

        [ObservableProperty]
        private bool _isRecoveryKeyDisplayMode;

        [ObservableProperty]
        private string _generatedRecoveryKey = string.Empty;

        [ObservableProperty]
        private string _recoveryKeyInput = string.Empty;

        [ObservableProperty]
        private string _newPinAfterRecovery = string.Empty;

        [ObservableProperty]
        private string _confirmNewPinAfterRecovery = string.Empty;

        [ObservableProperty]
        private string _copyButtonText = "📋 Copy Key";

        public LockScreenViewModel(IPinSecurityService pinService, Action onAuthenticated, Action<string>? onAuthenticatedWithPin = null)
        {
            _pinService = pinService;
            _onAuthenticated = onAuthenticated;
            _onAuthenticatedWithPin = onAuthenticatedWithPin;
        }

        [RelayCommand]
        public void SwitchToRecoveryMode()
        {
            IsRecoveryMode = true;
            IsRecoveryKeyDisplayMode = false;
            StatusMessage = string.Empty;
            IsError = false;
            RecoveryKeyInput = string.Empty;
            NewPinAfterRecovery = string.Empty;
            ConfirmNewPinAfterRecovery = string.Empty;
        }

        [RelayCommand]
        public void CancelRecoveryMode()
        {
            IsRecoveryMode = false;
            StatusMessage = string.Empty;
            IsError = false;
        }

        [RelayCommand]
        public void CopyRecoveryKey()
        {
            if (!string.IsNullOrWhiteSpace(GeneratedRecoveryKey))
            {
                try
                {
                    System.Windows.Clipboard.SetText(GeneratedRecoveryKey);
                    CopyButtonText = "✅ Copied to Clipboard!";
                }
                catch { }
            }
        }

        [RelayCommand]
        public void DismissRecoveryKeyDisplay()
        {
            IsRecoveryKeyDisplayMode = false;
            var verifiedPin = _lastVerifiedPin;
            _lastVerifiedPin = string.Empty;
            _onAuthenticatedWithPin?.Invoke(verifiedPin);
            _onAuthenticated();
        }

        [RelayCommand]
        public async Task SubmitRecoveryAsync()
        {
            if (string.IsNullOrWhiteSpace(RecoveryKeyInput))
            {
                SetStatus("Please enter your Emergency Recovery Key.", true);
                return;
            }

            if (string.IsNullOrWhiteSpace(NewPinAfterRecovery) || NewPinAfterRecovery.Length < 4)
            {
                SetStatus("New PIN must be at least 4 digits.", true);
                return;
            }

            if (NewPinAfterRecovery != ConfirmNewPinAfterRecovery)
            {
                SetStatus("New PINs do not match. Please re-enter.", true);
                return;
            }

            IsBusy = true;
            try
            {
                var (success, freshKey) = await _pinService.ResetPinWithRecoveryKeyAsync(RecoveryKeyInput, NewPinAfterRecovery);
                if (success)
                {
                    _lastVerifiedPin = NewPinAfterRecovery;
                    IsRecoveryMode = false;
                    GeneratedRecoveryKey = freshKey;
                    CopyButtonText = "📋 Copy Key";
                    IsRecoveryKeyDisplayMode = true;
                    SetStatus("Master PIN successfully reset! Please save your new Recovery Key.", false);
                }
                else
                {
                    SetStatus("Invalid Emergency Recovery Key. Please check the key.", true);
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Recovery error: {ex.Message}", true);
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task InitializeAsync()
        {
            IsBusy = true;
            try
            {
                var hasPin = await _pinService.HasMasterPinAsync();
                IsSetupMode = !hasPin;
                PinInput = string.Empty;
                ConfirmPinInput = string.Empty;
                StatusMessage = IsSetupMode 
                    ? "Welcome! Please set your Master PIN to protect this locker." 
                    : "Enter your Master PIN to unlock the control dashboard.";
                IsError = false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        private void AppendDigit(string digit)
        {
            if (PinInput.Length < 12)
            {
                PinInput += digit;
            }
        }

        [RelayCommand]
        private void Backspace()
        {
            if (PinInput.Length > 0)
            {
                PinInput = PinInput.Substring(0, PinInput.Length - 1);
            }
        }

        [RelayCommand]
        private void Clear()
        {
            PinInput = string.Empty;
            ConfirmPinInput = string.Empty;
            StatusMessage = string.Empty;
            IsError = false;
        }

        [RelayCommand]
        private async Task SubmitAsync()
        {
            if (string.IsNullOrWhiteSpace(PinInput))
            {
                SetStatus("Please enter a PIN.", true);
                return;
            }

            if (PinInput.Length < 4)
            {
                SetStatus("PIN must be at least 4 digits.", true);
                return;
            }

            IsBusy = true;
            try
            {
                if (IsSetupMode)
                {
                    if (string.IsNullOrWhiteSpace(ConfirmPinInput))
                    {
                        SetStatus("Please confirm your PIN below.", true);
                        return;
                    }

                    if (PinInput != ConfirmPinInput)
                    {
                        SetStatus("PINs do not match. Please re-enter.", true);
                        return;
                    }

                    var (created, recoveryKey) = await _pinService.SetMasterPinWithRecoveryKeyAsync(PinInput);
                    if (created)
                    {
                        _lastVerifiedPin = PinInput;
                        GeneratedRecoveryKey = recoveryKey;
                        CopyButtonText = "📋 Copy Key";
                        IsRecoveryKeyDisplayMode = true;
                        SetStatus("Master PIN established! Please save your Emergency Recovery Key.", false);
                    }
                    else
                    {
                        SetStatus("Failed to save Master PIN.", true);
                    }
                }
                else
                {
                    if (_pinService.IsLockedOut(out var lockoutRem))
                    {
                        SetStatus($"Too many failed attempts. Try again in {Math.Ceiling(lockoutRem.TotalSeconds)}s.", true);
                        PinInput = string.Empty;
                        return;
                    }

                    var isValid = await _pinService.ValidateMasterPinAsync(PinInput);
                    if (isValid)
                    {
                        var verifiedPin = PinInput;
                        SetStatus("PIN verified! Access granted.", false);
                        await Task.Delay(300);
                        PinInput = string.Empty;
                        _onAuthenticatedWithPin?.Invoke(verifiedPin);
                        _onAuthenticated();
                    }
                    else
                    {
                        if (_pinService.IsLockedOut(out var triggeredRem))
                        {
                            SetStatus($"Maximum failed attempts reached! Locked for {Math.Ceiling(triggeredRem.TotalSeconds)}s.", true);
                        }
                        else
                        {
                            SetStatus("Invalid Master PIN. Attempt logged in audit trail.", true);
                        }
                        PinInput = string.Empty;
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Authentication error: {ex.Message}", true);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void SetStatus(string message, bool isError)
        {
            StatusMessage = message;
            IsError = isError;
        }
    }
}
