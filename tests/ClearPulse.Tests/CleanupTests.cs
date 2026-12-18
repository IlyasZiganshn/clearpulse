using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Win32;

namespace ClearPulse.Tests;

[Collection("Windows profile")]
public sealed class CleanupTests : IsolatedProfile
{
    [Fact]
    public async Task CleanupService_PreservesChangedFilesAndRejectsInvalidModes()
    {
        var dir = Directory.CreateTempSubdirectory("ClearPulse-");
        var file = Path.Combine(dir.FullName, "updated.tmp");
        try
        {
            await File.WriteAllTextAsync(file, "before");
            var entry = new CleanupFileEntry
            {
                FullPath = file, LastWriteTimeUtc = File.GetLastWriteTimeUtc(file), SizeBytes = 6
            };
            var guard = new ProtectedPathGuard();
            var service = new CleanupService(guard, new SettingsService(), new FileOperationService(guard), new OperationHistoryService());
            await File.WriteAllTextAsync(file, "after review");
            var result = await service.ExecuteCleanupAsync([entry], CleanupDeletionMode.Permanent);
            Assert.Equal(1, result.SkippedCount);
            Assert.Equal("after review", await File.ReadAllTextAsync(file));
            var recycle = new CleanupFileEntry { FullPath = "RecycleBin://AllDrives" };
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteCleanupAsync([entry, recycle], CleanupDeletionMode.Permanent));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteCleanupAsync([recycle], CleanupDeletionMode.RecycleBin));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.ExecuteCleanupAsync([entry], (CleanupDeletionMode)77));
        }
        finally
        {
            dir.Delete(true);
        }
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
        var sandbox = Path.Combine(AppContext.BaseDirectory, "ClearPulseCleanupE2E_" + Guid.NewGuid().ToString("N"));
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
            var oldEdgeFile = Path.Combine(Directory.CreateDirectory(Path.Combine(edgeCache, "Cache_Data")).FullName, "cached_asset.bin");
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
            settings.Current.ExcludedPaths.Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            settings.Current.ExcludedPaths.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            var health = new HealthCheckService(cleanup, startup, settings, new LocalizationService());

            // 1. Health Check scan + RecycleBin cleanup
            var report = await health.RunScanAsync();
            var healthFiles = report.Pillars
                .Where(p => p.IsSelected && p.CleanableFiles.Count > 0)
                .SelectMany(p => p.CleanableFiles)
                .ToList();
            Assert.Contains(healthFiles, f => f.FullPath.Equals(oldTempFile, StringComparison.OrdinalIgnoreCase));
            Assert.Single(healthFiles, f => f.FullPath.Equals(oldEdgeFile, StringComparison.OrdinalIgnoreCase));

            var hcResult = await cleanup.ExecuteCleanupAsync(healthFiles.Where(f => f.FullPath.StartsWith(sandbox + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList(), CleanupDeletionMode.RecycleBin);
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

            var qcResult = await cleanup.ExecuteCleanupAsync(analyzeFiles.Where(f => f.FullPath.StartsWith(sandbox + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList(), CleanupDeletionMode.RecycleBin);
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
}
