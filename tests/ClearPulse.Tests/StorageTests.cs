using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Win32;

namespace ClearPulse.Tests;

[Collection("Windows profile")]
public sealed class StorageTests : IsolatedProfile
{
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
}
