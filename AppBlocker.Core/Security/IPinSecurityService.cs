using System;
using System.Threading.Tasks;

namespace AppBlocker.Core.Security
{
    public interface IPinSecurityService
    {
        string HashPin(string pin);
        bool VerifyPin(string pin, string hash);
        bool IsLockedOut(out TimeSpan remainingLockout);
        void ResetLockout();
        Task<bool> HasMasterPinAsync();
        Task<bool> SetMasterPinAsync(string newPin);
        Task<(bool Success, string RecoveryKey)> SetMasterPinWithRecoveryKeyAsync(string newPin);
        Task<bool> ValidateMasterPinAsync(string enteredPin);
        Task<bool> ChangeMasterPinAsync(string currentPin, string newPin);
        Task<bool> ValidateRecoveryKeyAsync(string recoveryKey);
        Task<(bool Success, string NewRecoveryKey)> ResetPinWithRecoveryKeyAsync(string recoveryKey, string newPin);
        Task<bool> HasRecoveryKeyAsync();
        Task<(bool Success, string NewRecoveryKey)> RegenerateRecoveryKeyAsync(string currentPin);
    }
}
