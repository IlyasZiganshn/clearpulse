using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Win32;

namespace ClearPulse.Tests;

[Collection("Windows profile")]
public sealed class RegistryAndBackupTests : IsolatedProfile
{
    [Fact]
    public async Task BackupService_HandlesHighBitDwordQwordAndRejectsInvalidOrMissingBackup()
    {
        var testSubKey = @"Software\ClearPulse_Test_" + Guid.NewGuid().ToString("N")[..8];
        using (var k = Registry.CurrentUser.CreateSubKey(testSubKey, writable: true))
        {
            k.SetValue("HighBitDword", unchecked((int)0xFFFFFFFF), RegistryValueKind.DWord);
            k.SetValue("HighBitQword", unchecked((long)0xFFFFFFFFFFFFFF01), RegistryValueKind.QWord);
            k.SetValue("TextVal", @"C:\Path\With\Slash", RegistryValueKind.String);
        }

        var svc = new BackupService();
        BackupEntry? entry = null;
        var invalidFile = Path.Combine(Path.GetTempPath(), "invalid_backup_" + Guid.NewGuid().ToString("N") + ".reg");
        try
        {
            entry = await svc.CreateRegistryBackupAsync([
                new RegistryFinding { Hive = "HKCU", SubKeyPath = testSubKey, Reason = "High-bit test" }
            ]);

            Assert.True(entry.IsVerified);
            var content = await File.ReadAllTextAsync(entry.FilePath);
            Assert.Contains("dword:ffffffff", content);
            Assert.Contains("hex(b):", content);

            await File.WriteAllTextAsync(invalidFile, "NOT A REG FILE");
            Assert.False(await svc.RestoreRegistryBackupAsync(invalidFile));

            // Nonexistent key must throw rather than producing empty verified backup
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                svc.CreateRegistryBackupAsync([
                    new RegistryFinding { Hive = "HKCU", SubKeyPath = @"Software\DoesNotExist_" + Guid.NewGuid().ToString("N") }
                ]));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testSubKey, throwOnMissingSubKey: false);
            if (entry is not null) await svc.DeleteBackupAsync(entry.Id);
            if (File.Exists(invalidFile)) File.Delete(invalidFile);
        }
    }

    [Fact]
    public async Task RegistryAuditService_BackupDeleteAndRestoreRoundTripWorks()
    {
        var uniqueName = "ClearPulseAuditTest_" + Guid.NewGuid().ToString("N")[..8];
        var subKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{uniqueName}";
        var missingExe = @"C:\ClearPulseNonExistentFolder_999\uninstall.exe";

        using (var k = Registry.CurrentUser.CreateSubKey(subKey, writable: true))
        {
            k.SetValue("DisplayName", "ClearPulse Audit Test App");
            k.SetValue("UninstallString", $"\"{missingExe}\"");
        }

        var guard = new ProtectedPathGuard();
        var backup = new BackupService();
        var settings = new SettingsService();
        var history = new OperationHistoryService();
        var audit = new RegistryAuditService(guard, backup, settings, history);
        string? backupPath = null;

        try
        {
            var findings = await audit.ScanAsync([RegistryIssueKind.OrphanedUninstaller]);
            var match = Assert.Single(findings, f => f.SubKeyPath.Equals(subKey, StringComparison.OrdinalIgnoreCase));
            Assert.False(match.IsSelected);

            match.IsSelected = true;
            var res = await audit.ApplyFixesWithBackupAsync([match], alsoCreateRestorePoint: false);
            backupPath = res.BackupFilePath;

            Assert.True(res.BackupVerified);
            Assert.Equal(1, res.FixedCount);
            Assert.Null(Registry.CurrentUser.OpenSubKey(subKey, false));

            var restored = await backup.RestoreRegistryBackupAsync(backupPath);
            Assert.True(restored);
            using var reopened = Registry.CurrentUser.OpenSubKey(subKey, false);
            Assert.NotNull(reopened);
            Assert.Equal("ClearPulse Audit Test App", reopened!.GetValue("DisplayName")?.ToString());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            if (!string.IsNullOrEmpty(backupPath) && File.Exists(backupPath))
                File.Delete(backupPath);
        }
    }

    [Fact]
    public async Task BackupService_SystemRestorePointCreationAndHistoryLogging()
    {
        var isolatedLocal = Path.Combine(Path.GetTempPath(), "ClearPulseRPTest_" + Guid.NewGuid().ToString("N"));
        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", isolatedLocal);

        try
        {
            var history = new OperationHistoryService();
            var backup = new BackupService(history);
            var elev = new ElevationService();

            if (elev.IsElevated)
            {
                var res = await backup.CreateSystemRestorePointAsync("ClearPulse Validation Restore Point");
                var logs = await history.GetRecentAsync(10);
                Assert.Contains(logs, l => l.Module == "Backup & Restore" && l.Action == "Create Restore Point");

                // Verify structured outcome: either a new point actually appears or Windows cooldown/disabled/unavailable is reported accurately
                Assert.True(
                    res.Success ||
                    res.Message.Contains("cooldown", StringComparison.OrdinalIgnoreCase) ||
                    res.Message.Contains("1058") ||
                    res.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase) ||
                    res.Message.Contains("not available", StringComparison.OrdinalIgnoreCase) ||
                    res.Message.Contains("NotFound", StringComparison.OrdinalIgnoreCase),
                    $"Unexpected restore point failure: {res.Message}");

                if (res.Success)
                {
                    var points = await backup.GetRestorePointsAsync();
                    Assert.Contains(points, p => p.Description.Contains("ClearPulse Validation Restore Point", StringComparison.OrdinalIgnoreCase));
                }
            }
            else
            {
                var res = await backup.CreateSystemRestorePointAsync("ClearPulse NonAdmin Test");
                Assert.False(res.Success);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            if (Directory.Exists(isolatedLocal))
                Directory.Delete(isolatedLocal, recursive: true);
        }
    }

    [Fact]
    public async Task RegistryAudit_ValueCleanup_And_UninstallerLeftovers_And_DuplicateCleanup_Work()
    {
        var sandbox = Path.Combine(Path.GetTempPath(), "ClearPulseAllClean_" + Guid.NewGuid().ToString("N"));
        var sandboxLocal = Path.Combine(sandbox, "LocalAppData");
        var dupDir = Path.Combine(sandbox, "Dups");
        var leftoverDir = Path.Combine(sandboxLocal, "ClearPulseDummyVendorApp");
        Directory.CreateDirectory(dupDir);
        Directory.CreateDirectory(leftoverDir);

        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", sandboxLocal);

        var muiSubKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";
        var fakeExe = $@"C:\ClearPulseMissingApp_{Guid.NewGuid():N}\missing_app.exe";
        var muiValueName = $"{fakeExe}.FriendlyAppName";
        string? backupPath = null;

        try
        {
            // 1. Registry value cleanup (DeadMuiCache) + backup + restore
            using (var k = Registry.CurrentUser.CreateSubKey(muiSubKey, writable: true))
                k.SetValue(muiValueName, "ClearPulse Missing Test App");

            var guard = new ProtectedPathGuard();
            var backup = new BackupService();
            var settings = new SettingsService();
            var history = new OperationHistoryService();
            var audit = new RegistryAuditService(guard, backup, settings, history);

            var regFindings = await audit.ScanAsync([RegistryIssueKind.DeadMuiCache]);
            var muiFinding = Assert.Single(regFindings, f => string.Equals(f.ValueName, muiValueName, StringComparison.OrdinalIgnoreCase));
            muiFinding.IsSelected = true;

            var regRes = await audit.ApplyFixesWithBackupAsync([muiFinding], alsoCreateRestorePoint: false);
            backupPath = regRes.BackupFilePath;
            Assert.True(regRes.BackupVerified);
            Assert.Equal(1, regRes.FixedCount);
            Assert.Equal(0, regRes.FailedCount);
            using (var check = Registry.CurrentUser.OpenSubKey(muiSubKey, false))
                Assert.Null(check?.GetValue(muiValueName));

            // 2. Duplicate Finder + MoveToRecycleBin
            var payload = new byte[2048];
            Random.Shared.NextBytes(payload);
            var d1 = Path.Combine(dupDir, "copy1.dat");
            var d2 = Path.Combine(dupDir, "copy2.dat");
            await File.WriteAllBytesAsync(d1, payload);
            await File.WriteAllBytesAsync(d2, payload);

            var dupSvc = new DuplicateFinderService();
            var dupRes = await dupSvc.ScanAsync([dupDir], minSizeBytes: 1024, ignoreEmptyFiles: true);
            var group = Assert.Single(dupRes.Groups);
            var fileOps = new FileOperationService(guard);
            Assert.True(fileOps.MoveToRecycleBin(group.Files[0].FullPath, out var dupErr), dupErr);
            Assert.False(File.Exists(group.Files[0].FullPath));
            Assert.True(File.Exists(group.Files[1].FullPath));

            // 3. Uninstaller leftover scan + MoveToRecycleBin
            await File.WriteAllBytesAsync(Path.Combine(leftoverDir, "cache.dat"), new byte[512]);
            var uninstSvc = new UninstallerService(history, guard);
            var leftovers = await uninstSvc.ScanLeftoversAsync(new InstalledApplication
            {
                DisplayName = "ClearPulseDummyVendorApp",
                InstallLocation = leftoverDir
            });
            var leftover = Assert.Single(leftovers, l => l.Path.Equals(leftoverDir, StringComparison.OrdinalIgnoreCase));
            Assert.True(fileOps.MoveToRecycleBin(leftover.Path, out var leftErr), leftErr);
            Assert.False(Directory.Exists(leftoverDir));
        }
        finally
        {
            using var kClean = Registry.CurrentUser.OpenSubKey(muiSubKey, writable: true);
            kClean?.DeleteValue(muiValueName, throwOnMissingValue: false);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            if (!string.IsNullOrEmpty(backupPath) && File.Exists(backupPath))
                File.Delete(backupPath);
            if (Directory.Exists(sandbox))
                Directory.Delete(sandbox, recursive: true);
        }
    }
}
