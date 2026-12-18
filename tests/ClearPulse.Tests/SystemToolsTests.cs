using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Win32;

namespace ClearPulse.Tests;

[Collection("Windows profile")]
public sealed class SystemToolsTests : IsolatedProfile
{
    [Fact]
    public async Task StartupService_DisposableRunKeyEnableDisableRestoreAndSecurityBlock()
    {
        var testValueName = "ClearPulseTestStartup_" + Guid.NewGuid().ToString("N")[..8];
        const string runSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string approvedSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        using (var k = Registry.CurrentUser.CreateSubKey(runSubKey, writable: true))
            k.SetValue(testValueName, @"C:\Windows\notepad.exe");

        try
        {
            var svc = new StartupService(new StubElevation(false), new OperationHistoryService());
            var all = await svc.GetStartupEntriesAsync();
            var entry = Assert.Single(all, e => e.Name == testValueName && e.SourceType == StartupSourceType.RegistryCurrentUser);
            Assert.True(entry.IsEnabled);
            Assert.True(entry.OriginalEnabled);

            // Disable -> byte[0] == 0x03
            var disRes = await svc.SetEnabledAsync(entry, false);
            Assert.True(disRes.Success);
            Assert.False(entry.IsEnabled);
            using (var ak = Registry.CurrentUser.OpenSubKey(approvedSubKey, false))
            {
                var bytes = ak?.GetValue(testValueName) as byte[];
                Assert.NotNull(bytes);
                Assert.Equal(0x03, bytes![0]);
            }

            // Re-read from Windows to confirm persistence
            var allAfterDisable = await svc.GetStartupEntriesAsync();
            var disabledEntry = Assert.Single(allAfterDisable, e => e.Name == testValueName);
            Assert.False(disabledEntry.IsEnabled);

            // Restore Original -> byte[0] == 0x02
            var restoreRes = await svc.RestoreOriginalAsync(entry);
            Assert.True(restoreRes.Success);
            Assert.True(entry.IsEnabled);

            // SecurityHealth / protected startup entries cannot be toggled
            var protectedEntry = new StartupEntry
            {
                Id = "sec",
                Name = "SecurityHealth",
                CanToggle = false
            };
            var secRes = await svc.SetEnabledAsync(protectedEntry, false);
            Assert.False(secRes.Success);

            // Non-elevated HKLM toggle must fail cleanly with permission message
            var hklmEntry = new StartupEntry
            {
                Id = "hklm",
                Name = "TestHklm",
                SourceType = StartupSourceType.RegistryLocalMachine,
                RequiresElevation = true,
                CanToggle = true
            };
            var permRes = await svc.SetEnabledAsync(hklmEntry, false);
            Assert.False(permRes.Success);
            Assert.Contains("Administrator", permRes.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            using var rk = Registry.CurrentUser.OpenSubKey(runSubKey, writable: true);
            rk?.DeleteValue(testValueName, throwOnMissingValue: false);
            using var ak = Registry.CurrentUser.OpenSubKey(approvedSubKey, writable: true);
            ak?.DeleteValue(testValueName, throwOnMissingValue: false);
        }
    }

    [Fact]
    public async Task PrivacyService_ReadsRealSettingsAndWritesRestoresDisposableKey()
    {
        var history = new OperationHistoryService();
        var svc = new PrivacyService(history);

        var realSettings = await svc.GetWindowsPrivacySettingsAsync();
        Assert.Equal(3, realSettings.Count);
        var browsers = await svc.GetBrowserPrivacySummariesAsync();
        Assert.NotNull(browsers);

        var testSubKey = @"Software\ClearPulse_PrivacyTest_" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var testItem = new PrivacySettingItem
            {
                Id = "test_privacy",
                RegistryPath = testSubKey,
                ValueName = "Enabled",
                ProtectedValue = 0,
                DefaultValue = 1
            };

            var protectRes = await svc.SetPrivacySettingAsync(testItem, protect: true);
            Assert.True(protectRes.Success);
            Assert.True(testItem.IsPrivacyProtected);
            using (var k = Registry.CurrentUser.OpenSubKey(testSubKey, false))
                Assert.Equal(0, k?.GetValue("Enabled"));

            var defaultRes = await svc.SetPrivacySettingAsync(testItem, protect: false);
            Assert.True(defaultRes.Success);
            Assert.False(testItem.IsPrivacyProtected);
            using (var k = Registry.CurrentUser.OpenSubKey(testSubKey, false))
                Assert.Equal(1, k?.GetValue("Enabled"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testSubKey, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public async Task PerformanceService_RefusesToTerminateCriticalSystemProcess()
    {
        var guard = new ProtectedPathGuard();
        var settings = new SettingsService();
        var history = new OperationHistoryService();
        var perf = new PerformanceService(guard, settings, history);

        var res = await perf.TryEndProcessAsync(new ProcessResourceInfo
        {
            ProcessId = 4,
            Name = "svchost",
            IsProtectedSystemProcess = true
        });

        Assert.False(res.Success);
        Assert.Contains("protected", res.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MaintenanceService_DnsFlushAndRealAdminChecks()
    {
        var history = new OperationHistoryService();

        // Non-elevated check
        var nonAdminMaint = new MaintenanceService(new StubElevation(false), history);
        var dnsRes = await nonAdminMaint.RunTaskAsync("dns_flush");
        Assert.True(dnsRes.Success);
        Assert.False(string.IsNullOrWhiteSpace(dnsRes.ConsoleOutput));

        var blockedDism = await nonAdminMaint.RunTaskAsync("dism_analyze");
        Assert.False(blockedDism.Success);
        Assert.Contains("Administrator", blockedDism.Summary, StringComparison.OrdinalIgnoreCase);

        // Read-only real DISM AnalyzeComponentStore + Restore Point enumeration if running elevated
        var realElevation = new ElevationService();
        if (realElevation.IsElevated)
        {
            var adminMaint = new MaintenanceService(realElevation, history);
            var dismRes = await adminMaint.RunTaskAsync("dism_analyze");
            Assert.True(dismRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(dismRes.ConsoleOutput));

            var backup = new BackupService();
            var restorePoints = await backup.GetRestorePointsAsync();
            Assert.NotNull(restorePoints);
        }
    }
}
