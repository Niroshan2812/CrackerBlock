using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AppBlocker.Core.Data;
using AppBlocker.Core.Models;
using AppBlocker.Core.Security;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AppBlocker.Tests
{
    public class AntiResetPersistenceTests : IDisposable
    {
        private readonly string _tempDir;

        public AntiResetPersistenceTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"cb_antireset_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            try { SqliteConnection.ClearAllPools(); } catch { }
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
        }

        [Fact]
        public async Task ShadowBackup_RestoresDeletedDatabaseWithPinAndRulesIntact()
        {
            var dbPath = Path.Combine(_tempDir, "appblocker.db");
            var shadowPath = Path.Combine(_tempDir, "backup", "appblocker.shadow.db");

            var pinService = new PinSecurityService(dbPath);
            var (ok, recoveryKey) = await pinService.SetMasterPinWithRecoveryKeyAsync("8426");
            Assert.True(ok);
            Assert.False(string.IsNullOrWhiteSpace(recoveryKey));

            await using (var db = new AppBlockerDbContext(dbPath))
            {
                db.WebRules.Add(new WebRule
                {
                    UrlOrKeyword = "example-blocked.com",
                    IsActive = true
                });
                await db.SaveChangesAsync();
            }

            // Create consistent SQLite shadow backup
            bool backedUp = AntiResetPersistenceGuard.CreateShadowBackup(dbPath, shadowPath);
            Assert.True(backedUp);
            Assert.True(File.Exists(shadowPath));

            // Simulate tamper: delete primary database
            SqliteConnection.ClearAllPools();
            File.Delete(dbPath);
            Assert.False(File.Exists(dbPath));

            // Restore from shadow backup
            bool restored = AntiResetPersistenceGuard.TryRestoreFromShadowBackup(dbPath, shadowPath);
            Assert.True(restored);
            Assert.True(File.Exists(dbPath));

            // Verify Master PIN, Recovery Key, and WebRule survived 100% intact
            var restoredPinService = new PinSecurityService(dbPath);
            Assert.True(await restoredPinService.HasMasterPinAsync());
            Assert.True(await restoredPinService.ValidateMasterPinAsync("8426"));
            Assert.True(await restoredPinService.ValidateRecoveryKeyAsync(recoveryKey));

            await using (var db = new AppBlockerDbContext(dbPath))
            {
                Assert.Contains(db.WebRules, r => r.UrlOrKeyword == "example-blocked.com");
            }
        }

        [Fact]
        public async Task ShadowBackup_DoesNotOverwriteExistingHealthyPrimaryDatabase()
        {
            var dbPath = Path.Combine(_tempDir, "appblocker.db");
            var shadowPath = Path.Combine(_tempDir, "backup", "appblocker.shadow.db");

            var pinService = new PinSecurityService(dbPath);
            await pinService.SetMasterPinAsync("1111");
            Assert.True(AntiResetPersistenceGuard.CreateShadowBackup(dbPath, shadowPath));

            // Update primary DB with new PIN after shadow backup was taken
            Assert.True(await pinService.ChangeMasterPinAsync("1111", "2222"));

            // Calling TryRestoreFromShadowBackup while primary DB exists must return false and preserve 2222
            Assert.False(AntiResetPersistenceGuard.TryRestoreFromShadowBackup(dbPath, shadowPath));
            Assert.True(await pinService.ValidateMasterPinAsync("2222"));
        }

        [Fact]
        public async Task ReconcileDeletedDatabaseFromMarkers_RestoresPinAndWritesTamperAuditLog()
        {
            var dbPath = Path.Combine(_tempDir, "wiped.db");
            var pinService = new PinSecurityService(dbPath);

            var expectedPinHash = pinService.HashPin("9517");
            var recoveryKey = PinSecurityService.GenerateRecoveryKey();
            var expectedRecoveryHash = PinSecurityService.HashRecoveryKey(recoveryKey);

            // Create brand-new empty DB (simulating both primary DB and shadow backup deleted)
            await using (var db = new AppBlockerDbContext(dbPath))
            {
                db.Database.EnsureCreated();
                Assert.False(db.Users.Any());

                bool reconciled = AntiResetPersistenceGuard.ReconcileDeletedDatabaseFromMarkers(
                    db,
                    expectedPinHash,
                    expectedRecoveryHash);
                Assert.True(reconciled);

                // Calling again when User already exists must be a no-op
                Assert.False(AntiResetPersistenceGuard.ReconcileDeletedDatabaseFromMarkers(
                    db,
                    expectedPinHash,
                    expectedRecoveryHash));

                Assert.Equal(1, db.Users.Count());
                Assert.Contains(db.Logs, l => l.EventType == "Tamper Detected");
            }

            // Master PIN and Recovery Key must both validate against the restored User row
            Assert.True(await pinService.HasMasterPinAsync());
            Assert.True(await pinService.ValidateMasterPinAsync("9517"));
            Assert.True(await pinService.ValidateRecoveryKeyAsync(recoveryKey));
        }
    }
}
