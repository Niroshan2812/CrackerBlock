using System.Runtime.Versioning;
using AppBlocker.Core.Security;
using Microsoft.Win32;
using Xunit;

namespace AppBlocker.Tests
{
    [SupportedOSPlatform("windows")]
    public class AntiTamperTests : IDisposable
    {
        private const string TestPolicySubKey = @"Software\AppBlocker_Test_Sandbox\Policies\System";

        public AntiTamperTests()
        {
            CleanTestRegistry();
        }

        public void Dispose()
        {
            CleanTestRegistry();
        }

        private static void CleanTestRegistry()
        {
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\AppBlocker_Test_Sandbox", throwOnMissingSubKey: false);
            }
            catch { }
        }

        [Fact]
        public void TaskManagerLockdown_TogglesDisableTaskMgr_InIsolatedTestKey()
        {
            var lockdown = new TaskManagerLockdownService(TestPolicySubKey);

            // 1. Initially false
            Assert.False(lockdown.IsTaskMgrDisabled());

            // 2. Enable lockdown (DisableTaskMgr = 1)
            var setResult = lockdown.SetTaskMgrDisabled(true);
            Assert.True(setResult);
            Assert.True(lockdown.IsTaskMgrDisabled());

            // Verify registry value directly
            using (var key = Registry.CurrentUser.OpenSubKey(TestPolicySubKey))
            {
                Assert.NotNull(key);
                var val = key.GetValue(TaskManagerLockdownService.ValueName);
                Assert.Equal(1, val);
            }

            // 3. Restore defaults (DisableTaskMgr = 0 / deleted)
            var restoreResult = lockdown.RestoreDefaults();
            Assert.True(restoreResult);
            Assert.False(lockdown.IsTaskMgrDisabled());
        }

        [Fact]
        public void ServiceRecoveryManager_GeneratesWatchdogAndRecoveryScripts()
        {
            var installScript = ServiceRecoveryManager.GenerateInstallScript(@"C:\Program Files\AppBlocker\AppBlocker.Service.exe", "AppBlockerService");
            Assert.Contains("sc.exe failure \"AppBlockerService\" reset= 86400 actions= restart/5000/restart/5000/restart/5000", installScript);
            Assert.Contains("sc.exe failureflag \"AppBlockerService\" 1", installScript);
            Assert.Contains("sc.exe create \"AppBlockerService\"", installScript);
            Assert.Contains("start= delayed-auto", installScript);
            Assert.Contains("SafeBoot\\Minimal\\AppBlockerService", installScript);
            Assert.Contains("SafeBoot\\Network\\AppBlockerService", installScript);
            Assert.Contains("binPath= \"C:\\Program Files\\AppBlocker\\AppBlocker.Service.exe\"", installScript);

            var uninstallScript = ServiceRecoveryManager.GenerateUninstallScript("AppBlockerService");
            Assert.Contains("sc.exe stop \"AppBlockerService\"", uninstallScript);
            Assert.Contains("sc.exe delete \"AppBlockerService\"", uninstallScript);
            Assert.Contains("SafeBoot\\Minimal\\AppBlockerService", uninstallScript);
            Assert.Contains("SafeBoot\\Network\\AppBlockerService", uninstallScript);
        }

        [Fact]
        public void ServiceDaclHardeningService_HardenedSddl_DeniesAdminStopDisableDelete_WhileDefaultRestoresIt()
        {
            var hardened = ServiceDaclHardeningService.HardenedServiceSddl;
            // LocalSystem (SY) retains full control (including WP=Stop, DC=ChangeConfig, SD=Delete, WD=WriteDAC)
            Assert.Contains("(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)", hardened);

            // Builtin Administrators (BA) can query/start (RP) ONLY — NO WP (Stop), NO DC (Disable), NO SD (Delete), NO WD (WriteDAC)
            var baSegmentStart = hardened.IndexOf("(A;;", hardened.IndexOf(";;;SY)", StringComparison.Ordinal), StringComparison.Ordinal);
            var baSegmentEnd = hardened.IndexOf(";;;BA)", baSegmentStart, StringComparison.Ordinal);
            Assert.True(baSegmentStart >= 0 && baSegmentEnd > baSegmentStart);
            var baRights = hardened.Substring(baSegmentStart, baSegmentEnd - baSegmentStart);
            Assert.DoesNotContain("WP", baRights);
            Assert.DoesNotContain("DC", baRights);
            Assert.DoesNotContain("SD", baRights);
            Assert.DoesNotContain("WD", baRights);
            Assert.Contains("RP", baRights);

            // Default SDDL restores full control to Builtin Administrators (BA) for PIN-authorized uninstall
            Assert.Contains("(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)", ServiceDaclHardeningService.DefaultServiceSddl);
        }

        [Fact]
        public void SafeChildMode_RestrictsMmcServicesSnapIn_OnlyWhenActiveWithBypassBlock()
        {
            var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"safechild_mmc_{Guid.NewGuid():N}.json");
            try
            {
                var svc = new AppBlocker.Core.Enforcement.SafeChildModeService(tempFile);
                svc.IsEnabled = false;
                Assert.False(svc.IsProcessRestricted("mmc", out _));

                svc.IsEnabled = true;
                svc.BlockVpnAndBypass = true;
                Assert.True(svc.IsProcessRestricted("mmc", out _));

                svc.BlockVpnAndBypass = false;
                Assert.False(svc.IsProcessRestricted("mmc", out _));
            }
            finally
            {
                try { if (System.IO.File.Exists(tempFile)) System.IO.File.Delete(tempFile); } catch { }
            }
        }
    }
}
