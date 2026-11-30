using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AppBlocker.Core.Data;
using AppBlocker.Core.Models;
using AppBlocker.Core.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AppBlocker.Tests
{
    public class DatabaseAndSecurityTests : IDisposable
    {
        private readonly string _testDbPath;
        private readonly PinSecurityService _pinService;

        public DatabaseAndSecurityTests()
        {
            _testDbPath = Path.Combine(Path.GetTempPath(), $"appblocker_test_{Guid.NewGuid():N}.db");
            // Set up test database
            using var db = new AppBlockerDbContext(_testDbPath);
            db.Database.EnsureCreated();
            _pinService = new PinSecurityService(_testDbPath);
        }

        public void Dispose()
        {
            try
            {
                if (File.Exists(_testDbPath))
                {
                    File.Delete(_testDbPath);
                }
            }
            catch { }
        }

        [Fact]
        public void Database_Tables_ExistAndAreConfigured()
        {
            using var db = new AppBlockerDbContext(_testDbPath);

            // Verify User table
            db.Users.Add(new User { PinHash = "dummyHash", CreatedAt = DateTime.UtcNow });
            db.SaveChanges();
            Assert.Equal(1, db.Users.Count());

            // Verify AppRules table
            db.AppRules.Add(new AppRule
            {
                ProcessName = "calc",
                ExePath = @"C:\Windows\System32\calc.exe",
                IsActive = true,
                ScheduleType = ScheduleTypes.Always
            });
            db.SaveChanges();
            Assert.Equal(1, db.AppRules.Count());

            // Verify WebRules table
            db.WebRules.Add(new WebRule
            {
                UrlOrKeyword = "youtube.com",
                IsActive = true,
                ScheduleType = ScheduleTypes.Always
            });
            db.SaveChanges();
            Assert.Equal(1, db.WebRules.Count());

            // Verify Logs table
            db.Logs.Add(new SystemLog
            {
                Timestamp = DateTime.UtcNow,
                EventType = "Blocked App",
                Description = "Terminated calc.exe"
            });
            db.SaveChanges();
            Assert.Equal(1, db.Logs.Count());
        }

        [Fact]
        public void BCrypt_HashAndVerify_WorksCorrectly()
        {
            var pin = "1234";
            var hash = _pinService.HashPin(pin);

            Assert.False(string.IsNullOrEmpty(hash));
            Assert.StartsWith("$2", hash); // BCrypt signature

            Assert.True(_pinService.VerifyPin("1234", hash));
            Assert.False(_pinService.VerifyPin("9999", hash));
            Assert.False(_pinService.VerifyPin("", hash));
        }

        [Fact]
        public async Task PinSecurityService_SetAndValidateMasterPin()
        {
            // Clean test database context
            using var db = new AppBlockerDbContext(_testDbPath);
            var initialUser = await db.Users.FirstOrDefaultAsync();
            if (initialUser != null)
            {
                db.Users.Remove(initialUser);
                await db.SaveChangesAsync();
            }

            var pin = "9876";
            var hash = _pinService.HashPin(pin);
            db.Users.Add(new User { PinHash = hash });
            await db.SaveChangesAsync();

            var isValid = _pinService.VerifyPin("9876", hash);
            Assert.True(isValid);

            var isInvalid = _pinService.VerifyPin("0000", hash);
            Assert.False(isInvalid);
        }

        [Fact]
        public void ScheduleTypes_EvaluatesProperly()
        {
            var now = DateTime.Now;
            Assert.True(ScheduleTypes.IsRuleCurrentlyActive(ScheduleTypes.Always, now));
        }

        [Fact]
        public async Task PinSecurityService_EnforcesBruteForceLockoutAfterMaxFailedAttempts()
        {
            await _pinService.SetMasterPinAsync("4321");
            Assert.False(_pinService.IsLockedOut(out _));

            // Fail 5 times (MaxFailedAttempts = 5)
            for (int i = 0; i < PinSecurityService.MaxFailedAttempts; i++)
            {
                bool valid = await _pinService.ValidateMasterPinAsync("0000");
                Assert.False(valid);
            }

            // Lockout should now be active
            Assert.True(_pinService.IsLockedOut(out var remaining));
            Assert.True(remaining.TotalSeconds > 0);

            // Even the correct PIN must be rejected while locked out
            Assert.False(await _pinService.ValidateMasterPinAsync("4321"));

            // Reset lockout and verify valid PIN succeeds again
            _pinService.ResetLockout();
            Assert.False(_pinService.IsLockedOut(out _));
            Assert.True(await _pinService.ValidateMasterPinAsync("4321"));
        }

        [Fact]
        public async Task PinSecurityService_GeneratesAndValidatesEmergencyRecoveryKey()
        {
            var key = PinSecurityService.GenerateRecoveryKey();
            Assert.StartsWith("CB-", key);
            Assert.Equal(17, key.Length);
            Assert.Equal('-', key[2]);
            Assert.Equal('-', key[7]);
            Assert.Equal('-', key[12]);

            // Case and hyphen insensitivity test for hashing
            var hashUpper = PinSecurityService.HashRecoveryKey(key);
            var hashLower = PinSecurityService.HashRecoveryKey(key.ToLowerInvariant());
            var hashNoHyphens = PinSecurityService.HashRecoveryKey(key.Replace("-", "").ToLowerInvariant());
            Assert.Equal(hashUpper, hashLower);
            Assert.Equal(hashUpper, hashNoHyphens);

            // Set PIN with recovery key
            var (success, generatedKey) = await _pinService.SetMasterPinWithRecoveryKeyAsync("1122");
            Assert.True(success);
            Assert.False(string.IsNullOrWhiteSpace(generatedKey));

            // Validate recovery key
            var isValid = await _pinService.ValidateRecoveryKeyAsync(generatedKey);
            Assert.True(isValid);

            var isInvalid = await _pinService.ValidateRecoveryKeyAsync("CB-0000-0000-0000");
            Assert.False(isInvalid);

            var isBlank = await _pinService.ValidateRecoveryKeyAsync("");
            Assert.False(isBlank);
        }

        [Fact]
        public async Task PinSecurityService_ResetsMasterPinUsingRecoveryKey_AndIssuesNewKey()
        {
            // Initial setup
            var (setSuccess, initialKey) = await _pinService.SetMasterPinWithRecoveryKeyAsync("1234");
            Assert.True(setSuccess);

            // Attempt reset with invalid key
            var (failedReset, emptyKey) = await _pinService.ResetPinWithRecoveryKeyAsync("CB-WRONG-KEY0-TEST", "5678");
            Assert.False(failedReset);
            Assert.Empty(emptyKey);

            // Reset with valid key and short/invalid PIN (< 4 digits)
            var (shortPinReset, _) = await _pinService.ResetPinWithRecoveryKeyAsync(initialKey, "12");
            Assert.False(shortPinReset);

            // Reset with valid key and valid new PIN
            var (resetSuccess, newKey) = await _pinService.ResetPinWithRecoveryKeyAsync(initialKey, "5678");
            Assert.True(resetSuccess);
            Assert.False(string.IsNullOrWhiteSpace(newKey));
            Assert.NotEqual(initialKey, newKey);

            // Old PIN must fail
            Assert.False(await _pinService.ValidateMasterPinAsync("1234"));

            // New PIN must succeed
            Assert.True(await _pinService.ValidateMasterPinAsync("5678"));

            // Old recovery key must no longer be valid
            Assert.False(await _pinService.ValidateRecoveryKeyAsync(initialKey));

            // New recovery key must be valid
            Assert.True(await _pinService.ValidateRecoveryKeyAsync(newKey));
        }

        [Fact]
        public async Task PinSecurityService_RegenerateRecoveryKey_And_HasRecoveryKey_Works()
        {
            Assert.False(await _pinService.HasRecoveryKeyAsync());

            var (created, firstKey) = await _pinService.SetMasterPinWithRecoveryKeyAsync("2468");
            Assert.True(created);
            Assert.True(await _pinService.HasRecoveryKeyAsync());

            // Wrong PIN must fail regeneration
            var (wrongPinOk, emptyKey) = await _pinService.RegenerateRecoveryKeyAsync("0000");
            Assert.False(wrongPinOk);
            Assert.Empty(emptyKey);

            // Correct PIN issues fresh key and invalidates previous key
            var (regenOk, secondKey) = await _pinService.RegenerateRecoveryKeyAsync("2468");
            Assert.True(regenOk);
            Assert.StartsWith("CB-", secondKey);
            Assert.NotEqual(firstKey, secondKey);
            Assert.False(await _pinService.ValidateRecoveryKeyAsync(firstKey));
            Assert.True(await _pinService.ValidateRecoveryKeyAsync(secondKey));
        }

        [Fact]
        public async Task PinSecurityService_ResetPinWithRecoveryKey_EnforcesBruteForceLockout()
        {
            var (_, validKey) = await _pinService.SetMasterPinWithRecoveryKeyAsync("1357");

            // Trigger brute-force lockout with invalid recovery key guesses
            for (int i = 0; i < PinSecurityService.MaxFailedAttempts; i++)
            {
                var (ok, _) = await _pinService.ResetPinWithRecoveryKeyAsync("CB-FAKE-FAKE-FAKE", "9999");
                Assert.False(ok);
            }

            Assert.True(_pinService.IsLockedOut(out _));

            // Even the valid recovery key must be rejected while locked out
            var (blockedOk, _) = await _pinService.ResetPinWithRecoveryKeyAsync(validKey, "9999");
            Assert.False(blockedOk);

            // After lockout clears, valid recovery key succeeds
            _pinService.ResetLockout();
            var (unblockedOk, freshKey) = await _pinService.ResetPinWithRecoveryKeyAsync(validKey, "9999");
            Assert.True(unblockedOk);
            Assert.StartsWith("CB-", freshKey);
        }
    }
}
