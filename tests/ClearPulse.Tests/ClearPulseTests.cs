using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Win32;

namespace ClearPulse.Tests;

public sealed class ClearPulseTests
{
    [Fact]
    public void ProtectedPathGuard_BlocksSystemPersonalAndExcludedPaths()
    {
        var guard = new ProtectedPathGuard();
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var sys32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers");

        Assert.True(guard.IsPathProtectedForCleanup(sys32));
        Assert.True(guard.IsPathProtectedForCleanup(Path.Combine(docs, "report.docx")));
        Assert.True(guard.IsPathProtectedForCleanup(@"D:\Custom\keep\file.tmp", [@"D:\Custom\keep"]));
        Assert.True(guard.IsPathProtectedForCleanup(@"C:\"));
        Assert.False(guard.IsPathProtectedForCleanup(Path.Combine(Path.GetTempPath(), "safe_temp.tmp")));
    }

    [Fact]
    public void ProtectedPathGuard_BlocksExtendedLengthTraversalAndSlashWildcards()
    {
        var guard = new ProtectedPathGuard();
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        // Extended-length \\?\ bypass attempt
        Assert.True(guard.IsPathProtectedForCleanup(@"\\?\" + Path.Combine(winDir, "System32", "cmd.exe")));
        Assert.True(guard.IsPathProtectedForDirectDelete(@"\\?\" + Path.Combine(winDir, "System32", "kernel32.dll")));

        // Relative .. traversal into personal folder
        var traversal = Path.Combine(Path.GetTempPath(), "..", Path.GetFileName(docs), "secret.docx");
        if (Path.GetFullPath(traversal).StartsWith(docs, StringComparison.OrdinalIgnoreCase))
            Assert.True(guard.IsPathProtectedForCleanup(traversal));

        // Forward-slash wildcard exclusion
        Assert.True(guard.IsPathProtectedForCleanup(@"D:\Temp\keep\file.log", ["D:/Temp/keep/*"]));
    }

    [Fact]
    public void ProtectedPathGuard_BlocksCriticalRegistryAndProcesses()
    {
        var guard = new ProtectedPathGuard();

        Assert.True(guard.IsRegistryPathProtected(@"HKLM\SYSTEM\CurrentControlSet\Services"));
        Assert.True(guard.IsRegistryPathProtected(@"HKLM\SAM\Domains"));
        Assert.True(guard.IsRegistryPathProtected(@"HKLM\SOFTWARE\Microsoft\Windows Defender\Features"));
        Assert.False(guard.IsRegistryPathProtected(@"HKCU\SOFTWARE\VendorApp\Obsolete"));

        Assert.True(guard.IsCriticalProcess("csrss.exe"));
        Assert.True(guard.IsCriticalProcess("svchost"));
        Assert.False(guard.IsCriticalProcess("notepad"));
    }

    [Fact]
    public void LocalizationService_HasCompleteEnAndRuParity()
    {
        var loc = new LocalizationService();
        var en = loc.GetAllStrings("en-US");
        var ru = loc.GetAllStrings("ru-RU");

        Assert.NotEmpty(en);
        Assert.Equal(en.Count, ru.Count);
        foreach (var key in en.Keys)
            Assert.True(ru.ContainsKey(key), $"Missing Russian translation for key: {key}");

        loc.SetLanguage("ru-RU");
        Assert.Equal("ru-RU", loc.CurrentLanguageCode);
        Assert.Equal("Главная панель", loc["Nav.Dashboard"]);
    }

    [Fact]
    public void ByteSizeFormatter_FormatsLocalizedUnits()
    {
        Assert.Equal("1 KB", ByteSizeFormatter.Format(1024, "en-US"));
        Assert.Equal("1 КБ", ByteSizeFormatter.Format(1024, "ru-RU"));
    }

    [Fact]
    public async Task DuplicateFinder_FindsExactSha256MatchesWithoutAutoSelecting()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ClearPulseTests_Dup_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var payload = new byte[4096];
            Random.Shared.NextBytes(payload);
            var f1 = Path.Combine(tempDir, "a.bin");
            var f2 = Path.Combine(tempDir, "b.bin");
            var f3 = Path.Combine(tempDir, "unique.bin");
            await File.WriteAllBytesAsync(f1, payload);
            await File.WriteAllBytesAsync(f2, payload);
            await File.WriteAllBytesAsync(f3, new byte[4096]);

            var svc = new DuplicateFinderService();
            var res = await svc.ScanAsync([tempDir], minSizeBytes: 1024, ignoreEmptyFiles: true);

            Assert.Single(res.Groups);
            Assert.Equal(2, res.Groups[0].Files.Count);
            Assert.All(res.Groups[0].Files, f => Assert.False(f.IsSelected));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DuplicateFinder_DoesNotClassifySameNameAndSizeDifferentContentAsDuplicates()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ClearPulseTests_DupDiff_" + Guid.NewGuid().ToString("N"));
        var subA = Path.Combine(tempDir, "A");
        var subB = Path.Combine(tempDir, "B");
        Directory.CreateDirectory(subA);
        Directory.CreateDirectory(subB);
        try
        {
            var dataA = new byte[4096];
            var dataB = new byte[4096];
            Array.Fill<byte>(dataA, 0x11);
            Array.Fill<byte>(dataB, 0x22);
            await File.WriteAllBytesAsync(Path.Combine(subA, "same_name.dat"), dataA);
            await File.WriteAllBytesAsync(Path.Combine(subB, "same_name.dat"), dataB);

            var svc = new DuplicateFinderService();
            var res = await svc.ScanAsync([tempDir], minSizeBytes: 1024, ignoreEmptyFiles: true);

            Assert.Empty(res.Groups);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DiskAnalyzer_ComputesFolderAndLargestFilesAccurately()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ClearPulseTests_Disk_" + Guid.NewGuid().ToString("N"));
        var subDir = Path.Combine(tempDir, "Sub");
        Directory.CreateDirectory(subDir);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "small.txt"), new byte[512]);
            await File.WriteAllBytesAsync(Path.Combine(subDir, "big.bin"), new byte[10_240]);

            var svc = new DiskAnalyzerService();
            var res = await svc.AnalyzeAsync(tempDir);

            Assert.Equal(10_752, res.RootNode.SizeBytes);
            Assert.Equal(2, res.TotalFiles);
            Assert.Equal("big.bin", res.LargestFiles[0].Name);
            var subNode = Assert.Single(res.RootNode.Children, c => c.Name == "Sub");
            Assert.Single(subNode.Children, c => c.Name == "big.bin");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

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
    public async Task SettingsService_PersistsAcrossReloadAndSanitizesCorruptedInput()
    {
        var isolatedLocal = Path.Combine(Path.GetTempPath(), "ClearPulseSettingsTest_" + Guid.NewGuid().ToString("N"));
        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", isolatedLocal);

        try
        {
            var svc1 = new SettingsService();
            svc1.Current.LanguageCode = "ru-RU";
            svc1.Current.ThemeMode = AppThemeMode.Dark;
            svc1.Current.TempFileMinAgeHours = 72;
            svc1.Current.CompactTableRows = true;
            svc1.Current.ExcludedPaths.Add(@"D:\SafeKeep");
            await svc1.SaveAsync();

            var svc2 = new SettingsService();
            await svc2.LoadAsync();
            Assert.Equal("ru-RU", svc2.Current.LanguageCode);
            Assert.Equal(AppThemeMode.Dark, svc2.Current.ThemeMode);
            Assert.Equal(72, svc2.Current.TempFileMinAgeHours);
            Assert.True(svc2.Current.CompactTableRows);
            Assert.Contains(@"D:\SafeKeep", svc2.Current.ExcludedPaths);

            // Corrupt settings.json -> safe fallback
            var settingsFile = Path.Combine(isolatedLocal, "ClearPulse", "settings.json");
            await File.WriteAllTextAsync(settingsFile, "{ invalid json !!!");
            await svc2.LoadAsync();
            Assert.Equal("en-US", svc2.Current.LanguageCode);

            // Out-of-range settings -> sanitized safely
            await File.WriteAllTextAsync(settingsFile, "{\"LanguageCode\":\"zz-ZZ\",\"TempFileMinAgeHours\":-99}");
            await svc2.LoadAsync();
            Assert.Equal("en-US", svc2.Current.LanguageCode);
            Assert.Equal(0, svc2.Current.TempFileMinAgeHours);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            if (Directory.Exists(isolatedLocal))
                Directory.Delete(isolatedLocal, recursive: true);
        }
    }

    [Fact]
    public async Task UninstallerService_HandlesMissingCommandAndProtectsUnsafeLeftoverRoots()
    {
        var guard = new ProtectedPathGuard();
        var history = new OperationHistoryService();
        var svc = new UninstallerService(history, guard);

        var missingCmdApp = new InstalledApplication { DisplayName = "NoCmdApp", UninstallString = "" };
        var resMissing = await svc.LaunchUninstallerAsync(missingCmdApp);
        Assert.False(resMissing.Launched);
        Assert.Null(resMissing.ExitCode);

        var badCmdApp = new InstalledApplication
        {
            DisplayName = "BadCmdApp",
            UninstallString = @"C:\ClearPulseNonExistent_999\nope.exe /S"
        };
        var resBad = await svc.LaunchUninstallerAsync(badCmdApp);
        Assert.False(resBad.Launched);

        // Sloppy installer pointing InstallLocation to ProgramFiles or UserProfile must NEVER be listed as leftover
        var dangerousApp = new InstalledApplication
        {
            DisplayName = "ClearPulseUnsafeLocationTest",
            Publisher = "Test",
            InstallLocation = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        var dangerousLeftovers = await svc.ScanLeftoversAsync(dangerousApp);
        Assert.DoesNotContain(dangerousLeftovers, l =>
            l.Path.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CleanupService_SkipsLockedFilesAndRespectsExclusions()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ClearPulseCleanupTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var lockedPath = Path.Combine(tempRoot, "locked.tmp");
        var cleanablePath = Path.Combine(tempRoot, "cleanable.tmp");
        var excludedPath = Path.Combine(tempRoot, "keep_me.tmp");

        try
        {
            await File.WriteAllBytesAsync(lockedPath, new byte[1024]);
            await File.WriteAllBytesAsync(cleanablePath, new byte[2048]);
            await File.WriteAllBytesAsync(excludedPath, new byte[4096]);

            var guard = new ProtectedPathGuard();
            var settings = new SettingsService();
            settings.Current.SkipLockedFilesSilently = true;
            settings.Current.ExcludedPaths.Add(excludedPath);

            var fileOps = new FileOperationService(guard);
            var history = new OperationHistoryService();
            var cleanup = new CleanupService(guard, settings, fileOps, history);

            await using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var items = new List<CleanupFileEntry>
            {
                new() { FullPath = lockedPath, SizeBytes = 1024, IsSelected = true },
                new() { FullPath = cleanablePath, SizeBytes = 2048, IsSelected = true },
                new() { FullPath = excludedPath, SizeBytes = 4096, IsSelected = true }
            };

            var result = await cleanup.ExecuteCleanupAsync(items, CleanupDeletionMode.Permanent);

            Assert.Equal(1, result.DeletedCount);
            Assert.Equal(2, result.SkippedCount);
            Assert.Equal(0, result.FailedCount);
            Assert.Equal(2048, result.FreedBytes);
            Assert.False(File.Exists(cleanablePath));
            Assert.True(File.Exists(lockedPath));
            Assert.True(File.Exists(excludedPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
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
    public async Task FileOperationService_MoveToRecycleBin_And_DeletePermanent_HandleFilesReadOnlyAndDirectories()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ClearPulseFileOps_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var guard = new ProtectedPathGuard();
            var ops = new FileOperationService(guard);

            var regularFile = Path.Combine(tempRoot, "regular.tmp");
            await File.WriteAllBytesAsync(regularFile, new byte[512]);
            var okRegular = await Task.Run(() => ops.MoveToRecycleBin(regularFile, out var err) ? (true, (string?)null) : (false, err));
            Assert.True(okRegular.Item1, okRegular.Item2);
            Assert.False(File.Exists(regularFile));

            var roFile = Path.Combine(tempRoot, "readonly.tmp");
            await File.WriteAllBytesAsync(roFile, new byte[256]);
            File.SetAttributes(roFile, FileAttributes.ReadOnly);
            var okRo = await Task.Run(() => ops.MoveToRecycleBin(roFile, out var err) ? (true, (string?)null) : (false, err));
            Assert.True(okRo.Item1, okRo.Item2);
            Assert.False(File.Exists(roFile));

            var rbDir = Path.Combine(tempRoot, "rb_dir");
            Directory.CreateDirectory(rbDir);
            await File.WriteAllBytesAsync(Path.Combine(rbDir, "inner.tmp"), new byte[128]);
            var okRbDir = await Task.Run(() => ops.MoveToRecycleBin(rbDir, out var err) ? (true, (string?)null) : (false, err));
            Assert.True(okRbDir.Item1, okRbDir.Item2);
            Assert.False(Directory.Exists(rbDir));

            var permDir = Path.Combine(tempRoot, "perm_dir");
            Directory.CreateDirectory(permDir);
            var permNested = Path.Combine(permDir, "ro_nested.tmp");
            await File.WriteAllBytesAsync(permNested, new byte[128]);
            File.SetAttributes(permNested, FileAttributes.ReadOnly);
            Assert.True(ops.DeletePermanent(permDir, out var permErr), permErr);
            Assert.False(Directory.Exists(permDir));

            var sys32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "kernel32.dll");
            Assert.False(ops.MoveToRecycleBin(sys32, out _));
            Assert.False(ops.DeletePermanent(sys32, out _));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task CleanupAndHealthCheck_ExecuteCleanupInRecycleBinModeEndToEnd()
    {
        var sandbox = Path.Combine(Path.GetTempPath(), "ClearPulseCleanupE2E_" + Guid.NewGuid().ToString("N"));
        var sandboxTemp = Path.Combine(sandbox, "Temp");
        var sandboxLocal = Path.Combine(sandbox, "LocalAppData");
        var edgeCache = Path.Combine(sandboxLocal, "Microsoft", "Edge", "User Data", "Default", "Cache");
        Directory.CreateDirectory(sandboxTemp);
        Directory.CreateDirectory(edgeCache);

        var prevTemp = Environment.GetEnvironmentVariable("TEMP");
        var prevTmp = Environment.GetEnvironmentVariable("TMP");
        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        Environment.SetEnvironmentVariable("TEMP", sandboxTemp);
        Environment.SetEnvironmentVariable("TMP", sandboxTemp);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", sandboxLocal);

        try
        {
            var oldTempFile = Path.Combine(sandboxTemp, "old_junk.tmp");
            var oldEdgeFile = Path.Combine(edgeCache, "cached_asset.bin");
            await File.WriteAllBytesAsync(oldTempFile, new byte[1024]);
            await File.WriteAllBytesAsync(oldEdgeFile, new byte[2048]);
            var oldTime = DateTime.UtcNow.AddHours(-48);
            File.SetLastWriteTimeUtc(oldTempFile, oldTime);
            File.SetLastWriteTimeUtc(oldEdgeFile, oldTime);

            var guard = new ProtectedPathGuard();
            var settings = new SettingsService();
            var fileOps = new FileOperationService(guard);
            var history = new OperationHistoryService();
            var cleanup = new CleanupService(guard, settings, fileOps, history);
            var startup = new StartupService(new StubElevation(false), history);
            var health = new HealthCheckService(cleanup, startup, settings);

            // 1. Health Check scan + RecycleBin cleanup
            var report = await health.RunScanAsync();
            var healthFiles = report.Pillars
                .Where(p => p.IsSelected && p.CleanableFiles.Count > 0)
                .SelectMany(p => p.CleanableFiles)
                .ToList();
            Assert.Contains(healthFiles, f => f.FullPath.Equals(oldTempFile, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(healthFiles, f => f.FullPath.Equals(oldEdgeFile, StringComparison.OrdinalIgnoreCase));

            var hcResult = await cleanup.ExecuteCleanupAsync(healthFiles, CleanupDeletionMode.RecycleBin);
            Assert.Equal(0, hcResult.FailedCount);
            Assert.True(hcResult.DeletedCount >= 2, $"Expected >=2 deleted, got {hcResult.DeletedCount}");
            Assert.False(File.Exists(oldTempFile));
            Assert.False(File.Exists(oldEdgeFile));

            // 2. Quick Clean / Custom Cleanup analyze + RecycleBin cleanup
            var secondTemp = Path.Combine(sandboxTemp, "second_junk.tmp");
            await File.WriteAllBytesAsync(secondTemp, new byte[1536]);
            File.SetLastWriteTimeUtc(secondTemp, oldTime);

            var analysis = await cleanup.AnalyzeAsync(["win_temp", "edge_cache"]);
            var analyzeFiles = analysis.Categories.SelectMany(c => c.Files).Where(f => f.IsSelected).ToList();
            Assert.Contains(analyzeFiles, f => f.FullPath.Equals(secondTemp, StringComparison.OrdinalIgnoreCase));

            var qcResult = await cleanup.ExecuteCleanupAsync(analyzeFiles, CleanupDeletionMode.RecycleBin);
            Assert.Equal(0, qcResult.FailedCount);
            Assert.True(qcResult.DeletedCount >= 1);
            Assert.False(File.Exists(secondTemp));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TEMP", prevTemp);
            Environment.SetEnvironmentVariable("TMP", prevTmp);
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            if (Directory.Exists(sandbox))
                Directory.Delete(sandbox, recursive: true);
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

    private sealed class StubElevation(bool isElevated) : IElevationService
    {
        public bool IsElevated => isElevated;
        public bool RestartElevated() => false;
    }
}
