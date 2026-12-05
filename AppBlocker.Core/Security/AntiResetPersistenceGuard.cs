using System;
using System.IO;
using System.Linq;
using AppBlocker.Core.Data;
using AppBlocker.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace AppBlocker.Core.Security
{
    /// <summary>
    /// Phase 1.2 Anti-Reset Persistence Guard.
    /// Protects against trial/PIN bypass via manual deletion of C:\ProgramData\AppBlocker\appblocker.db
    /// using:
    ///   1. Consistent SQLite online shadow backups in C:\ProgramData\AppBlocker\backup\appblocker.shadow.db
    ///   2. Machine-wide HKLM\SOFTWARE\AppBlocker anti-reset PIN/Recovery hash markers (written by LocalSystem/Admin)
    /// Only cleared on PIN-verified Factory Wipe during official uninstallation.
    /// </summary>
    public static class AntiResetPersistenceGuard
    {
        public const string RegistrySubKeyPath = @"SOFTWARE\AppBlocker";
        private const string ValuePinConfigured = "PinConfigured";
        private const string ValuePinHashBackup = "PinHashBackup";
        private const string ValueRecoveryKeyHashBackup = "RecoveryKeyHashBackup";
        private const string ValueLastBackupUtc = "LastBackupUtc";

        public static string DefaultShadowBackupDirectory =>
            Path.Combine(AppBlockerDbContext.DefaultDbDirectory, "backup");

        public static string DefaultShadowBackupPath =>
            Path.Combine(DefaultShadowBackupDirectory, "appblocker.shadow.db");

        /// <summary>
        /// Creates a transactionally consistent SQLite shadow backup of the live database
        /// (safe under WAL mode and concurrent UI/Service readers).
        /// </summary>
        public static bool CreateShadowBackup(string? sourceDbPath = null, string? shadowDbPath = null)
        {
            var src = string.IsNullOrWhiteSpace(sourceDbPath) ? AppBlockerDbContext.DefaultDbPath : sourceDbPath;
            var dst = string.IsNullOrWhiteSpace(shadowDbPath) ? DefaultShadowBackupPath : shadowDbPath;

            if (!File.Exists(src))
            {
                return false;
            }

            try
            {
                var dstDir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstDir) && !Directory.Exists(dstDir))
                {
                    Directory.CreateDirectory(dstDir);
                }

                var tempPath = dst + ".tmp";
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }

                using (var sourceConn = new SqliteConnection($"Data Source={src};Mode=ReadOnly;Default Timeout=10;"))
                using (var destConn = new SqliteConnection($"Data Source={tempPath};Mode=ReadWriteCreate;Default Timeout=10;"))
                {
                    sourceConn.Open();
                    destConn.Open();
                    sourceConn.BackupDatabase(destConn);
                }

                // Release SQLite pooled file handles on tempPath before atomic replace
                SqliteConnection.ClearAllPools();

                if (File.Exists(tempPath) && new FileInfo(tempPath).Length > 0)
                {
                    File.Move(tempPath, dst, overwrite: true);
                    return true;
                }
            }
            catch
            {
                // Best-effort backup; never disrupt active enforcement or UI operations
            }

            return false;
        }

        /// <summary>
        /// If the primary database was deleted or truncated to 0 bytes while a valid shadow backup exists,
        /// restores the shadow backup before EF Core initializes an empty database.
        /// </summary>
        public static bool TryRestoreFromShadowBackup(string? targetDbPath = null, string? shadowDbPath = null)
        {
            var target = string.IsNullOrWhiteSpace(targetDbPath) ? AppBlockerDbContext.DefaultDbPath : targetDbPath;
            var shadow = string.IsNullOrWhiteSpace(shadowDbPath) ? DefaultShadowBackupPath : shadowDbPath;

            try
            {
                bool targetMissingOrEmpty = !File.Exists(target) || new FileInfo(target).Length == 0;
                if (!targetMissingOrEmpty)
                {
                    return false;
                }

                if (!File.Exists(shadow) || new FileInfo(shadow).Length == 0)
                {
                    return false;
                }

                var targetDir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                // Remove stale WAL/SHM sidecars if any were left behind from a deleted DB
                try { if (File.Exists(target + "-wal")) File.Delete(target + "-wal"); } catch { }
                try { if (File.Exists(target + "-shm")) File.Delete(target + "-shm"); } catch { }

                File.Copy(shadow, target, overwrite: true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Writes non-reversible Master PIN and Recovery Key hashes to HKLM\SOFTWARE\AppBlocker
        /// so deleting both the primary DB and shadow backup cannot reset parental protection.
        /// Silently no-ops when called from non-elevated processes (LocalSystem Service syncs automatically).
        /// </summary>
        public static bool SyncPinMarkersToRegistry(string pinHash, string? recoveryKeyHash)
        {
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(pinHash))
            {
                return false;
            }

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.CreateSubKey(RegistrySubKeyPath, writable: true);
                if (key == null) return false;

                key.SetValue(ValuePinConfigured, 1, RegistryValueKind.DWord);
                key.SetValue(ValuePinHashBackup, pinHash, RegistryValueKind.String);
                if (!string.IsNullOrWhiteSpace(recoveryKeyHash))
                {
                    key.SetValue(ValueRecoveryKeyHashBackup, recoveryKeyHash, RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(ValueRecoveryKeyHashBackup, throwOnMissingValue: false);
                }
                key.SetValue(ValueLastBackupUtc, DateTime.UtcNow.ToString("O"), RegistryValueKind.String);
                return true;
            }
            catch
            {
                // Standard user UI lacks HKLM write access; LocalSystem service mirrors automatically.
                return false;
            }
        }

        /// <summary>
        /// Reads anti-reset Master PIN markers from HKLM\SOFTWARE\AppBlocker (readable by all users).
        /// </summary>
        public static bool TryReadPinMarkersFromRegistry(out string pinHash, out string? recoveryKeyHash)
        {
            pinHash = string.Empty;
            recoveryKeyHash = null;

            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(RegistrySubKeyPath, writable: false);
                if (key == null) return false;

                var configured = key.GetValue(ValuePinConfigured) as int? ?? 0;
                if (configured != 1) return false;

                var storedPinHash = key.GetValue(ValuePinHashBackup) as string;
                if (string.IsNullOrWhiteSpace(storedPinHash)) return false;

                pinHash = storedPinHash;
                recoveryKeyHash = key.GetValue(ValueRecoveryKeyHashBackup) as string;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Clears HKLM anti-reset markers (used only after Master PIN-verified Factory Wipe).
        /// </summary>
        public static bool ClearRegistryMarkers()
        {
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                baseKey.DeleteSubKeyTree(RegistrySubKeyPath, throwOnMissingSubKey: false);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// If the database has zero Users (meaning both appblocker.db and shadow backup were wiped)
        /// while anti-reset PIN markers exist, restores the User PIN/Recovery hashes and writes a Tamper audit log.
        /// </summary>
        public static bool ReconcileDeletedDatabaseFromMarkers(
            AppBlockerDbContext db,
            string? pinHashBackup,
            string? recoveryKeyHashBackup)
        {
            if (string.IsNullOrWhiteSpace(pinHashBackup))
            {
                return false;
            }

            if (db.Users.Any())
            {
                return false;
            }

            db.Users.Add(new User
            {
                PinHash = pinHashBackup,
                RecoveryKeyHash = recoveryKeyHashBackup,
                CreatedAt = DateTime.UtcNow
            });

            db.Logs.Add(new SystemLog
            {
                Timestamp = DateTime.UtcNow,
                EventType = "Tamper Detected",
                Description = "Primary database was missing while Master PIN protection was active. Master PIN and Recovery Key were automatically restored from anti-reset protection."
            });

            db.SaveChanges();
            return true;
        }

        /// <summary>
        /// Convenience method called by the LocalSystem service to mirror the active DB's PIN/Recovery hashes
        /// to HKLM and refresh the SQLite shadow backup snapshot.
        /// </summary>
        public static void SyncProductionBackupAndMarkers()
        {
            try
            {
                using var db = AppBlockerDbContext.CreateContext();
                var user = db.Users.FirstOrDefault();
                if (user != null && !string.IsNullOrWhiteSpace(user.PinHash))
                {
                    SyncPinMarkersToRegistry(user.PinHash, user.RecoveryKeyHash);
                }
            }
            catch { }

            CreateShadowBackup();
        }
    }
}
