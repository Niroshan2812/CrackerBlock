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

        public async Task<bool> SetMasterPinAsync(string newPin)
        {
            if (string.IsNullOrWhiteSpace(newPin))
            {
                return false;
            }

            await using var db = OpenDbContext();
            var existingUser = await db.Users.FirstOrDefaultAsync();

            var hashed = HashPin(newPin);

            if (existingUser == null)
            {
                db.Users.Add(new User
                {
                    PinHash = hashed,
                    CreatedAt = DateTime.UtcNow
                });

                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Master PIN Created",
                    Description = "Initial Master PIN has been established."
                });
            }
            else
            {
                existingUser.PinHash = hashed;
                db.Logs.Add(new SystemLog
                {
                    Timestamp = DateTime.UtcNow,
                    EventType = "Master PIN Overwrite",
                    Description = "Master PIN has been reset."
                });
            }

            ResetLockout();
            await db.SaveChangesAsync();
            return true;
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
            return true;
        }
    }
}
