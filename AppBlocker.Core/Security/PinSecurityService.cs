using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using AppBlocker.Core.Data;
using AppBlocker.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AppBlocker.Core.Security
{
    public class PinSecurityService : IPinSecurityService
    {
        private const int WorkFactor = 11;
        public const int MaxFailedAttempts = 5;
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromSeconds(30);

        private readonly string? _customDbPath;
        private readonly object _lockoutSync = new();
        private int _failedAttempts = 0;
        private DateTime? _lockedOutUntilUtc = null;

        public PinSecurityService(string? customDbPath = null)
        {
            _customDbPath = customDbPath;
        }

        private AppBlockerDbContext OpenDbContext()
        {
            if (!string.IsNullOrWhiteSpace(_customDbPath))
            {
                var ctx = new AppBlockerDbContext(_customDbPath);
                ctx.Database.EnsureCreated();
                return ctx;
            }

            AppBlockerDbContext.InitializeDatabase();
            return AppBlockerDbContext.CreateContext();
        }

        public bool IsLockedOut(out TimeSpan remainingLockout)
        {
            lock (_lockoutSync)
            {
                if (_lockedOutUntilUtc.HasValue)
                {
                    var rem = _lockedOutUntilUtc.Value - DateTime.UtcNow;
                    if (rem > TimeSpan.Zero)
                    {
                        remainingLockout = rem;
                        return true;
                    }

                    // Lockout expired
                    _lockedOutUntilUtc = null;
                    _failedAttempts = 0;
                }

                remainingLockout = TimeSpan.Zero;
                return false;
            }
        }

        public void ResetLockout()
        {
            lock (_lockoutSync)
            {
                _failedAttempts = 0;
                _lockedOutUntilUtc = null;
            }
        }

        private void RecordFailedAttempt()
        {
            lock (_lockoutSync)
            {
                _failedAttempts++;
                if (_failedAttempts >= MaxFailedAttempts)
                {
                    _lockedOutUntilUtc = DateTime.UtcNow.Add(LockoutDuration);
                }
            }
        }

        public string HashPin(string pin)
        {
            if (string.IsNullOrEmpty(pin))
            {
                throw new ArgumentException("PIN cannot be null or empty.", nameof(pin));
            }
            return BCrypt.Net.BCrypt.HashPassword(pin, WorkFactor);
        }

        public bool VerifyPin(string pin, string hash)
        {
            if (string.IsNullOrEmpty(pin) || string.IsNullOrEmpty(hash))
            {
                return false;
            }
            try
            {
                return BCrypt.Net.BCrypt.Verify(pin, hash);
            }
            catch
            {
                return false;
            }
        }

        public async Task<bool> HasMasterPinAsync()
        {
            await using var db = OpenDbContext();
            return await db.Users.AnyAsync();
        }

        public static string GenerateRecoveryKey()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // Base32 without easily confused chars (no O, 0, I, 1)
            Span<byte> randomBytes = stackalloc byte[12];
            RandomNumberGenerator.Fill(randomBytes);
            var sb = new StringBuilder("CB-", 15);
            for (int i = 0; i < 12; i++)
            {
                if (i > 0 && i % 4 == 0) sb.Append('-');
                sb.Append(alphabet[randomBytes[i] % alphabet.Length]);
            }
            return sb.ToString();
        }

        public static string HashRecoveryKey(string recoveryKey)
        {
            var clean = recoveryKey.Trim().ToUpperInvariant().Replace("-", "");
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(clean)));
        }

        public static bool VerifyRecoveryKey(string enteredKey, string storedHash)
        {
            if (string.IsNullOrWhiteSpace(enteredKey) || string.IsNullOrWhiteSpace(storedHash))
            {
                return false;
            }
            var hash = HashRecoveryKey(enteredKey);
            return string.Equals(hash, storedHash, StringComparison.OrdinalIgnoreCase);
        }

        public async Task<bool> SetMasterPinAsync(string newPin)
        {
            var (success, _) = await SetMasterPinWithRecoveryKeyAsync(newPin);
            return success;
        }

        public async Task<(bool Success, string RecoveryKey)> SetMasterPinWithRecoveryKeyAsync(string newPin)
        {
            if (string.IsNullOrWhiteSpace(newPin))
            {
                return (false, string.Empty);
            }

            var recoveryKey = GenerateRecoveryKey();
            var recoveryKeyHash = HashRecoveryKey(recoveryKey);

            await using var db = OpenDbContext();
            var existingUser = await db.Users.FirstOrDefaultAsync();

            var hashed = HashPin(newPin);

            if (existingUser == null)
            {
                db.Users.Add(new User
                {
                    PinHash = hashed,
                    RecoveryKeyHash = recoveryKeyHash,
                    CreatedAt = DateTime.UtcNow
                });

                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Master PIN Created",
                    Description = "Initial Master PIN has been established with emergency recovery key."
                });
            }
            else
            {
                existingUser.PinHash = hashed;
                existingUser.RecoveryKeyHash = recoveryKeyHash;
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Master PIN Overwrite",
                    Description = "Master PIN and emergency recovery key have been regenerated."
                });
            }

            ResetLockout();
            await db.SaveChangesAsync();
            PersistAntiResetStateIfProduction(hashed, recoveryKeyHash);
            return (true, recoveryKey);
        }

        public async Task<bool> ValidateMasterPinAsync(string enteredPin)
        {
            if (IsLockedOut(out var rem))
            {
                try
                {
                    await using var lockDb = OpenDbContext();
                    lockDb.Logs.Add(new SystemLog
                    {
                        Timestamp = DateTime.UtcNow,
                        EventType = "PIN Lockout Active",
                        Description = $"PIN validation rejected due to brute-force cooldown ({Math.Ceiling(rem.TotalSeconds)}s remaining)."
                    });
                    await lockDb.SaveChangesAsync();
                }
                catch { }
                return false;
            }

            await using var db = OpenDbContext();
            var user = await db.Users.FirstOrDefaultAsync();

            if (user == null)
            {
                // No PIN set yet
                return false;
            }

            var isValid = VerifyPin(enteredPin, user.PinHash);

            if (isValid)
            {
                ResetLockout();
                user.LastLoginAt = DateTime.UtcNow;
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Successful PIN Login",
                    Description = "Master PIN successfully validated."
                });
            }
            else
            {
                RecordFailedAttempt();
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Failed PIN",
                    Description = "An invalid Master PIN was entered."
                });
            }

            try
            {
                await db.SaveChangesAsync();
            }
            catch
            {
                // Best-effort audit logging; database write issues must never crash or block authentication
            }

            return isValid;
        }

        public async Task<bool> ChangeMasterPinAsync(string currentPin, string newPin)
        {
            if (string.IsNullOrWhiteSpace(newPin) || IsLockedOut(out _))
            {
                return false;
            }

            await using var db = OpenDbContext();
            var user = await db.Users.FirstOrDefaultAsync();

            if (user == null)
            {
                return await SetMasterPinAsync(newPin);
            }

            if (!VerifyPin(currentPin, user.PinHash))
            {
                RecordFailedAttempt();
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Failed PIN",
                    Description = "Attempt to change Master PIN failed due to incorrect current PIN."
                });
                await db.SaveChangesAsync();
                return false;
            }

            ResetLockout();
            user.PinHash = HashPin(newPin);
            db.Logs.Add(new SystemLog
            {
                Timestamp = DateTime.UtcNow,
                EventType = "Master PIN Changed",
                Description = "Master PIN was successfully updated."
            });

            await db.SaveChangesAsync();
            PersistAntiResetStateIfProduction(user.PinHash, user.RecoveryKeyHash);
            return true;
        }

        public async Task<bool> ValidateRecoveryKeyAsync(string recoveryKey)
        {
            if (string.IsNullOrWhiteSpace(recoveryKey))
            {
                return false;
            }

            await using var db = OpenDbContext();
            var user = await db.Users.FirstOrDefaultAsync();
            if (user == null || string.IsNullOrWhiteSpace(user.RecoveryKeyHash))
            {
                return false;
            }

            return VerifyRecoveryKey(recoveryKey, user.RecoveryKeyHash);
        }

        public async Task<(bool Success, string NewRecoveryKey)> ResetPinWithRecoveryKeyAsync(string recoveryKey, string newPin)
        {
            if (IsLockedOut(out _))
            {
                return (false, string.Empty);
            }

            if (string.IsNullOrWhiteSpace(recoveryKey) || string.IsNullOrWhiteSpace(newPin) || newPin.Length < 4)
            {
                return (false, string.Empty);
            }

            await using var db = OpenDbContext();
            var user = await db.Users.FirstOrDefaultAsync();
            if (user == null || string.IsNullOrWhiteSpace(user.RecoveryKeyHash))
            {
                return (false, string.Empty);
            }

            if (!VerifyRecoveryKey(recoveryKey, user.RecoveryKeyHash))
            {
                RecordFailedAttempt();
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Failed Recovery Key",
                    Description = "An invalid Emergency Recovery Key was entered during PIN reset attempt."
                });
                await db.SaveChangesAsync();
                return (false, string.Empty);
            }

            // Valid recovery key: generate fresh recovery key and apply new PIN
            var freshRecoveryKey = GenerateRecoveryKey();
            user.PinHash = HashPin(newPin);
            user.RecoveryKeyHash = HashRecoveryKey(freshRecoveryKey);
            user.LastLoginAt = DateTime.UtcNow;

            ResetLockout();

            db.Logs.Add(new SystemLog
            {
                Timestamp = DateTime.UtcNow,
                EventType = "Master PIN Reset via Recovery Key",
                Description = "Master PIN was successfully reset using the Emergency Recovery Key."
            });

            await db.SaveChangesAsync();
            PersistAntiResetStateIfProduction(user.PinHash, user.RecoveryKeyHash);
            return (true, freshRecoveryKey);
        }

        public async Task<bool> HasRecoveryKeyAsync()
        {
            await using var db = OpenDbContext();
            var user = await db.Users.FirstOrDefaultAsync();
            return user != null && !string.IsNullOrWhiteSpace(user.RecoveryKeyHash);
        }

        public async Task<(bool Success, string NewRecoveryKey)> RegenerateRecoveryKeyAsync(string currentPin)
        {
            if (string.IsNullOrWhiteSpace(currentPin) || IsLockedOut(out _))
            {
                return (false, string.Empty);
            }

            await using var db = OpenDbContext();
            var user = await db.Users.FirstOrDefaultAsync();
            if (user == null)
            {
                return (false, string.Empty);
            }

            if (!VerifyPin(currentPin, user.PinHash))
            {
                RecordFailedAttempt();
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Failed PIN",
                    Description = "Attempt to regenerate Emergency Recovery Key failed due to incorrect Master PIN."
                });
                await db.SaveChangesAsync();
                return (false, string.Empty);
            }

            ResetLockout();
            var freshKey = GenerateRecoveryKey();
            user.RecoveryKeyHash = HashRecoveryKey(freshKey);

            db.Logs.Add(new SystemLog
            {
                Timestamp = DateTime.UtcNow,
                EventType = "Recovery Key Generated",
                Description = "A new Emergency Recovery Key was generated from Settings."
            });

            await db.SaveChangesAsync();
            PersistAntiResetStateIfProduction(user.PinHash, user.RecoveryKeyHash);
            return (true, freshKey);
        }

        private void PersistAntiResetStateIfProduction(string pinHash, string? recoveryKeyHash)
        {
            if (!string.IsNullOrWhiteSpace(_customDbPath))
            {
                return;
            }

            AntiResetPersistenceGuard.SyncPinMarkersToRegistry(pinHash, recoveryKeyHash);
            AntiResetPersistenceGuard.CreateShadowBackup();
        }
    }
}
