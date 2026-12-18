using System.Diagnostics;
using System.Runtime.InteropServices;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;

namespace ClearPulse.Infrastructure.Services;

public sealed class CleanupService : ICleanupService
{
    private readonly IProtectedPathGuard _guard;
    private readonly ISettingsService _settings;
    private readonly IFileOperationService _fileOps;
    private readonly IOperationHistoryService _history;

    public CleanupService(
        IProtectedPathGuard guard,
        ISettingsService settings,
        IFileOperationService fileOps,
        IOperationHistoryService history)
    {
        _guard = guard;
        _settings = settings;
        _fileOps = fileOps;
        _history = history;
    }

    public IReadOnlyList<CleanupCategoryItem> GetDefaultCategories() =>
    [
        new CleanupCategoryItem
        {
            Id = "win_temp",
            GroupKey = "Windows",
            TitleKey = "Cleanup.Cat.WinTemp",
            DescriptionKey = "Cleanup.Cat.WinTempDesc",
            Risk = RiskLevel.Safe,
            DefaultSelected = true
        },
        new CleanupCategoryItem
        {
            Id = "explorer_cache",
            GroupKey = "Windows",
            TitleKey = "Cleanup.Cat.ExplorerCache",
            DescriptionKey = "Cleanup.Cat.ExplorerCacheDesc",
            Risk = RiskLevel.Safe,
            DefaultSelected = true
        },
        new CleanupCategoryItem
        {
            Id = "crash_dumps",
            GroupKey = "Windows",
            TitleKey = "Cleanup.Cat.CrashDumps",
            DescriptionKey = "Cleanup.Cat.CrashDumpsDesc",
            Risk = RiskLevel.Safe,
            DefaultSelected = true
        },
        new CleanupCategoryItem
        {
            Id = "user_logs",
            GroupKey = "Windows",
            TitleKey = "Cleanup.Cat.Logs",
            DescriptionKey = "Cleanup.Cat.LogsDesc",
            Risk = RiskLevel.Review,
            DefaultSelected = false
        },
        new CleanupCategoryItem
        {
            Id = "recycle_bin",
            GroupKey = "Windows",
            TitleKey = "Cleanup.Cat.RecycleBin",
            DescriptionKey = "Cleanup.Cat.RecycleBinDesc",
            Risk = RiskLevel.Review,
            DefaultSelected = false
        },
        new CleanupCategoryItem
        {
            Id = "edge_cache",
            GroupKey = "Applications",
            TitleKey = "Cleanup.Cat.EdgeCache",
            DescriptionKey = "Cleanup.Cat.EdgeCacheDesc",
            Risk = RiskLevel.Safe,
            DefaultSelected = true
        },
        new CleanupCategoryItem
        {
            Id = "chrome_cache",
            GroupKey = "Applications",
            TitleKey = "Cleanup.Cat.ChromeCache",
            DescriptionKey = "Cleanup.Cat.ChromeCacheDesc",
            Risk = RiskLevel.Safe,
            DefaultSelected = true
        },
        new CleanupCategoryItem
        {
            Id = "firefox_cache",
            GroupKey = "Applications",
            TitleKey = "Cleanup.Cat.FirefoxCache",
            DescriptionKey = "Cleanup.Cat.FirefoxCacheDesc",
            Risk = RiskLevel.Safe,
            DefaultSelected = true
        }
    ];

    public Task<CleanupAnalysisResult> AnalyzeAsync(
        IReadOnlyCollection<string> selectedCategoryIds,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var categories = GetDefaultCategories()
                .Where(c => selectedCategoryIds.Contains(c.Id))
                .ToList();

            var minAgeCutoff = DateTime.UtcNow.AddHours(-Math.Max(0, _settings.Current.TempFileMinAgeHours));
            var exclusions = _settings.Current.ExcludedPaths.ToArray();
            var skipped = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var cat in categories)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(cat.Id);

                if (cat.Id == "recycle_bin")
                {
                    var (count, bytes) = QueryRecycleBin();
                    cat.FileCount = (int)Math.Min(int.MaxValue, count);
                    cat.TotalBytes = bytes;
                    if (count > 0 || bytes > 0)
                    {
                        cat.Files.Add(new CleanupFileEntry
                        {
                            FullPath = "RecycleBin://AllDrives",
                            SizeBytes = bytes,
                            LastWriteTimeUtc = DateTime.UtcNow,
                            CategoryId = cat.Id,
                            IsSelected = true
                        });
                    }
                    continue;
                }

                var targets = ResolveTargetsForCategory(cat.Id);
                foreach (var target in targets)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Directory.Exists(target.Directory) || IsLinkedDirectory(target.Directory))
                        continue;

                    var cutoff = target.ApplyAgeFilter ? minAgeCutoff : DateTime.UtcNow.AddMinutes(-5);
                    ScanDirectory(target.Directory, target.SearchPattern, target.Recursive, cutoff, cat, exclusions, ref skipped, ct);
                }

                cat.Files.RemoveAll(file => !seen.Add(file.FullPath));
                cat.FileCount = cat.Files.Count;
                cat.TotalBytes = cat.Files.Sum(f => f.SizeBytes);
            }

            sw.Stop();
            return new CleanupAnalysisResult(
                categories,
                categories.Sum(c => c.TotalBytes),
                categories.Sum(c => c.FileCount),
                skipped,
                sw.Elapsed);
        }, ct);
    }

    public async Task<CleanupExecutionResult> ExecuteCleanupAsync(
        IReadOnlyList<CleanupFileEntry> files,
        CleanupDeletionMode mode,
        IProgress<(int Done, int Total, string CurrentPath)>? progress = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));

        var selected = files.Where(f => f.IsSelected).ToList();
        if (selected.Any(f => f.FullPath == "RecycleBin://AllDrives") &&
            (selected.Count != 1 || mode != CleanupDeletionMode.Permanent))
            throw new InvalidOperationException("Empty the Recycle Bin separately with permanent deletion confirmed.");

        var deleted = 0;
        var failed = 0;
        var skipped = 0;
        long freed = 0;
        var errors = new List<string>();
        var exclusions = _settings.Current.ExcludedPaths.ToArray();

        void Record(CleanupFileEntry item, string? error)
        {
            if (error is null)
            {
                deleted++;
                freed += item.SizeBytes;
            }
            else if (_settings.Current.SkipLockedFilesSilently && IsLikelyLocked(error))
            {
                skipped++;
            }
            else
            {
                failed++;
                if (errors.Count < 30)
                    errors.Add($"{Path.GetFileName(item.FullPath)}: {error}");
            }
        }

        async Task ProcessSelectionAsync()
        {
            if (selected.Count == 0) return;
            progress?.Report((0, selected.Count, selected[0].FullPath));
            if (selected.Count == 1 && selected[0].FullPath == "RecycleBin://AllDrives")
            {
                var (beforeCount, _) = QueryRecycleBin();
                if (beforeCount == 0)
                {
                    skipped++;
                    progress?.Report((1, 1, selected[0].FullPath));
                    return;
                }

                var emptied = await EmptyRecycleBinAsync(ct);
                var (afterCount, _) = QueryRecycleBin();
                if (afterCount == 0)
                {
                    freed += emptied;
                    deleted++;
                }
                else
                {
                    failed++;
                    if (errors.Count < 30)
                        errors.Add("Recycle Bin: some items could not be removed.");
                }
                progress?.Report((1, 1, selected[0].FullPath));
                return;
            }

            // Bound time between cancellation checks and revalidate just before each batch.
            const int batchSize = 64;
            var batch = new List<CleanupFileEntry>(batchSize);
            for (var start = 0; start < selected.Count; start += batchSize)
            {
                batch.Clear();
                var end = Math.Min(start + batchSize, selected.Count);
                for (var i = start; i < end; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = selected[i];
                    if (_guard.IsPathProtectedForCleanup(item.FullPath, exclusions) || !MatchesScan(item))
                    {
                        skipped++;
                        continue;
                    }

                    if (mode == CleanupDeletionMode.RecycleBin)
                        batch.Add(item);
                    else
                        Record(item, _fileOps.DeletePermanent(item.FullPath, out var error) ? null : error ?? "Deletion failed.");
                }

                if (batch.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var results = _fileOps.MoveFilesToRecycleBin(batch.Select(f => f.FullPath).ToArray());
                    for (var i = 0; i < batch.Count; i++)
                        Record(batch[i], results[i]);
                }
                progress?.Report((end, selected.Count, selected[end - 1].FullPath));
            }
        }

        var cancelled = false;
        try
        {
            await Task.Run(ProcessSelectionAsync, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && deleted > 0)
        {
            // Already completed batches cannot be undone by cancelling the remaining work.
            cancelled = true;
        }

        sw.Stop();
        _settings.Current.LastCleanupUtc = DateTime.UtcNow;
        await _settings.SaveAsync(CancellationToken.None);

        await _history.RecordAsync(new OperationLogEntry(
            Guid.NewGuid().ToString("N")[..10],
            DateTime.UtcNow,
            "Cleanup",
            mode == CleanupDeletionMode.RecycleBin ? "Move to Recycle Bin" : "Permanent Delete",
            (cancelled ? "Cancelled. " : "") + $"Cleaned {deleted} items ({skipped} skipped, {failed} failed)",
            freed,
            !cancelled && failed == 0), CancellationToken.None);

        if (cancelled) throw new OperationCanceledException(ct);

        return new CleanupExecutionResult(
            deleted,
            failed,
            skipped,
            freed,
            mode == CleanupDeletionMode.RecycleBin,
            errors,
            sw.Elapsed);
    }

    private static bool MatchesScan(CleanupFileEntry item)
    {
        try
        {
            var current = new FileInfo(item.FullPath);
            return current.Exists && !current.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                   !IsLinkedDirectory(current.DirectoryName) &&
                   (item.LastWriteTimeUtc == default ||
                    (current.LastWriteTimeUtc == item.LastWriteTimeUtc && current.Length == item.SizeBytes));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Task<long> EmptyRecycleBinAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var (_, beforeBytes) = QueryRecycleBin();
            const uint SHERB_NOCONFIRMATION = 0x00000001;
            const uint SHERB_NOPROGRESSUI = 0x00000002;
            const uint SHERB_NOSOUND = 0x00000004;
            var hr = SHEmptyRecycleBinW(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
            return hr == 0 ? beforeBytes : 0;
        }, ct);
    }

    private void ScanDirectory(
        string directory,
        string searchPattern,
        bool recursive,
        DateTime cutoffUtc,
        CleanupCategoryItem category,
        IReadOnlyCollection<string> exclusions,
        ref int skipped,
        CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = recursive,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
        };

        try
        {
            foreach (var filePath in Directory.EnumerateFiles(directory, searchPattern, options))
            {
                ct.ThrowIfCancellationRequested();
                if (_guard.IsPathProtectedForCleanup(filePath, exclusions))
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var fi = new FileInfo(filePath);
                    if (!fi.Exists || fi.LastWriteTimeUtc > cutoffUtc)
                        continue;

                    category.Files.Add(new CleanupFileEntry
                    {
                        FullPath = fi.FullName,
                        SizeBytes = fi.Length,
                        LastWriteTimeUtc = fi.LastWriteTimeUtc,
                        CategoryId = category.Id,
                        IsSelected = true
                    });
                }
                catch
                {
                    skipped++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            skipped++;
        }
    }

    private static bool IsLinkedDirectory(string? path)
    {
        try
        {
            for (var dir = path is null ? null : new DirectoryInfo(path); dir is not null; dir = dir.Parent)
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    return true;
            return path is null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static List<(string Directory, string SearchPattern, bool Recursive, bool ApplyAgeFilter)> ResolveTargetsForCategory(string categoryId)
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var userTemp = Path.GetTempPath();
        var targets = new List<(string, string, bool, bool)>();

        switch (categoryId)
        {
            case "win_temp":
                targets.Add((userTemp, "*", true, true));
                var localTemp = Path.Combine(localAppData, "Temp");
                if (!localTemp.Equals(userTemp.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    targets.Add((localTemp, "*", true, true));
                targets.Add((Path.Combine(winDir, "Temp"), "*", true, true));
                break;

            case "explorer_cache":
                targets.Add((Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "thumbcache_*.db", false, false));
                targets.Add((Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "iconcache_*.db", false, false));
                break;

            case "crash_dumps":
                targets.Add((Path.Combine(localAppData, "CrashDumps"), "*", true, true));
                targets.Add((Path.Combine(localAppData, "Microsoft", "Windows", "WER"), "*", true, true));
                targets.Add((Path.Combine(programData, "Microsoft", "Windows", "WER"), "*", true, true));
                targets.Add((Path.Combine(winDir, "Minidump"), "*.dmp", false, true));
                break;

            case "user_logs":
                targets.Add((Path.Combine(localAppData, "D3DSCache"), "*", true, true));
                targets.Add((Path.Combine(winDir, "Logs", "CBS"), "*.log", false, true));
                targets.Add((Path.Combine(winDir, "Logs", "DISM"), "*.log", false, true));
                break;

            case "edge_cache":
                AddChromiumCacheTargets(targets, Path.Combine(localAppData, "Microsoft", "Edge", "User Data"));
                break;

            case "chrome_cache":
                AddChromiumCacheTargets(targets, Path.Combine(localAppData, "Google", "Chrome", "User Data"));
                break;

            case "firefox_cache":
                var ffProfiles = Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles");
                if (Directory.Exists(ffProfiles))
                {
                    foreach (var profile in Directory.EnumerateDirectories(ffProfiles))
                        targets.Add((Path.Combine(profile, "cache2"), "*", true, false));
                }
                break;
        }

        return targets;
    }

    private static void AddChromiumCacheTargets(List<(string, string, bool, bool)> targets, string userDataDir)
    {
        if (!Directory.Exists(userDataDir))
            return;

        // Strictly target cache subdirectories ONLY — never Cookies, Login Data, History, or Bookmarks.
        string[] cacheSubfolders =
        [
            "Cache",
            "Code Cache",
            "GPUCache",
            Path.Combine("Service Worker", "CacheStorage")
        ];

        try
        {
            foreach (var profileDir in Directory.EnumerateDirectories(userDataDir))
            {
                var name = Path.GetFileName(profileDir);
                if (!name.Equals("Default", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var sub in cacheSubfolders)
                    targets.Add((Path.Combine(profileDir, sub), "*", true, false));
            }
        }
        catch { }
    }

    private static bool IsLikelyLocked(string? error) =>
        !string.IsNullOrEmpty(error) &&
        (error.Contains("used by another process", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("sharing", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("Access", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("aborted", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("0x80070020", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("0x80070021", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("0x80070005", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("0x80270000", StringComparison.OrdinalIgnoreCase));

    private static (long Count, long Bytes) QueryRecycleBin()
    {
        var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        var hr = SHQueryRecycleBinW(null, ref info);
        return hr == 0 ? (info.i64NumItems, info.i64Size) : (0, 0);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
