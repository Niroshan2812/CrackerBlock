using System.Text;
using CrackerBlock.LicenseServer.Data;
using CrackerBlock.LicenseServer.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CrackerBlock.LicenseServer.Tests;

public class EncryptedRepositoryTests : IDisposable
{
    private readonly string _dbPath;

    public EncryptedRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cb_sqlcipher_test_{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                if (File.Exists(_dbPath + suffix)) File.Delete(_dbPath + suffix);
            }
            catch { }
        }
    }

    [Fact]
    public void SqlCipher_EncryptsDatabaseBytesOnDisk_AndRejectsWrongPassword()
    {
        const string correctKey = "UltraStrong_SQLCipher_Key_2026_AES256_Test!";
        var repo = new EncryptedLicenseRepository(_dbPath, correctKey);

        // Verify seeded Sri Lanka LKR plans are readable with correct key
        var lifetime = repo.GetPlan("lifetime_1pc");
        Assert.NotNull(lifetime);
        Assert.Equal(4490.00m, lifetime!.PriceLkr);
        Assert.Equal(1, lifetime.MaxDevices);
        Assert.Null(lifetime.DurationDays);

        var family = repo.GetPlan("family_3pc");
        Assert.NotNull(family);
        Assert.Equal(7990.00m, family!.PriceLkr);
        Assert.Equal(3, family.MaxDevices);

        // 1. Inspect raw bytes on disk: plaintext SQLite ALWAYS starts with "SQLite format 3\0"
        // SQLCipher encrypted files start with random salt bytes and MUST NOT expose that header!
        var headerBytes = new byte[16];
        using (var fs = new FileStream(_dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var read = fs.Read(headerBytes, 0, headerBytes.Length);
            Assert.Equal(16, read);
        }
        var headerAscii = Encoding.ASCII.GetString(headerBytes);
        Assert.DoesNotContain("SQLite format 3", headerAscii);

        // 2. Attempting to open the encrypted file with the WRONG password must fail
        var wrongConnStr = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Password = "WRONG_PASSWORD_SHOULD_FAIL",
            Pooling = false
        }.ToString();

        Assert.Throws<SqliteException>(() =>
        {
            using var conn = new SqliteConnection(wrongConnStr);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM plans;";
            cmd.ExecuteScalar();
        });
    }

    [Fact]
    public void RecordPaymentIdempotent_PreventsDuplicatePayments()
    {
        var repo = new EncryptedLicenseRepository(_dbPath, "Test_SqlCipher_Password_1234567890!");
        var p1 = new PaymentRecord(
            Guid.NewGuid().ToString("N"),
            "PH-99887766",
            "CB-lifetime_1pc-001",
            "lifetime_1pc",
            4490.00m,
            "LKR",
            2,
            "buyer@example.com",
            null,
            DateTime.UtcNow);

        Assert.True(repo.RecordPaymentIdempotent(p1));
        Assert.False(repo.RecordPaymentIdempotent(p1 with { Id = Guid.NewGuid().ToString("N") }));
    }
}
