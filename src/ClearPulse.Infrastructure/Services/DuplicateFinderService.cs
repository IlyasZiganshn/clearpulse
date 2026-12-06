using System.Diagnostics;
using System.Security.Cryptography;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;

namespace ClearPulse.Infrastructure.Services;

public sealed class DuplicateFinderService : IDuplicateFinderService
{
    public Task<DuplicateScanResult> ScanAsync(
        IReadOnlyList<string> folders,
        long minSizeBytes,
        bool ignoreEmptyFiles,
        IReadOnlyCollection<string>? extensionsFilter = null,
        IProgress<(int FilesHashed, int TotalCandidates, string CurrentFile)>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            var bySize = new Dictionary<long, List<FileInfo>>();
            var scannedCount = 0;

            var enumOpts = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
            };

            foreach (var folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                foreach (var path in Directory.EnumerateFiles(folder, "*", enumOpts))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var fi = new FileInfo(path);
                        if (!fi.Exists) continue;
                        if (ignoreEmptyFiles && fi.Length == 0) continue;
                        if (fi.Length < minSizeBytes) continue;
                        if (extensionsFilter is { Count: > 0 } && !extensionsFilter.Contains(fi.Extension, StringComparer.OrdinalIgnoreCase))
                            continue;

                        scannedCount++;
                        if (!bySize.TryGetValue(fi.Length, out var list))
                        {
                            list = [];
                            bySize[fi.Length] = list;
                        }
                        list.Add(fi);
                    }
                    catch { }
                }
            }

            var sizeCandidates = bySize.Values.Where(l => l.Count > 1).SelectMany(l => l).ToList();
            var byFullHash = new Dictionary<string, DuplicateGroup>(StringComparer.Ordinal);
            var hashedCount = 0;

            // Quick head+tail pre-filter before full SHA-256
            var byQuickSig = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
            foreach (var fi in sizeCandidates)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var quick = await ComputeQuickSignatureAsync(fi.FullName, fi.Length, ct);
                    if (!byQuickSig.TryGetValue(quick, out var list))
                    {
                        list = [];
                        byQuickSig[quick] = list;
                    }
                    list.Add(fi);
                }
                catch { }
            }

            var fullCandidates = byQuickSig.Values.Where(l => l.Count > 1).SelectMany(l => l).ToList();
            foreach (var fi in fullCandidates)
            {
                ct.ThrowIfCancellationRequested();
                hashedCount++;
                progress?.Report((hashedCount, fullCandidates.Count, fi.Name));
                try
                {
                    var sha = await ComputeFullSha256Async(fi.FullName, ct);
                    var groupKey = $"{fi.Length}:{sha}";
                    if (!byFullHash.TryGetValue(groupKey, out var group))
                    {
                        group = new DuplicateGroup
                        {
                            Sha256 = sha,
                            FileSizeBytes = fi.Length
                        };
                        byFullHash[groupKey] = group;
                    }

                    group.Files.Add(new DuplicateFileItem
                    {
                        FullPath = fi.FullName,
                        FileName = fi.Name,
                        DirectoryPath = fi.DirectoryName ?? string.Empty,
                        SizeBytes = fi.Length,
                        LastModifiedUtc = fi.LastWriteTimeUtc,
                        IsReadOnly = fi.IsReadOnly,
                        IsSelected = false // Mandatory: never auto-select duplicates
                    });
                }
                catch { }
            }

            var groups = byFullHash.Values
                .Where(g => g.Files.Count > 1)
                .OrderByDescending(g => g.WastedBytes)
                .ToList();

            sw.Stop();
            return new DuplicateScanResult(
                groups,
                groups.Sum(g => g.Files.Count),
                groups.Sum(g => g.WastedBytes),
                scannedCount,
                sw.Elapsed);
        }, ct);
    }

    private static async Task<string> ComputeQuickSignatureAsync(string path, long length, CancellationToken ct)
    {
        const int chunk = 4096;
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, chunk, useAsync: true);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buffer = new byte[chunk];
        var readHead = await fs.ReadAsync(buffer, ct);
        sha.AppendData(buffer, 0, readHead);

        if (length > chunk * 2)
        {
            fs.Seek(-chunk, SeekOrigin.End);
            var readTail = await fs.ReadAsync(buffer, ct);
            sha.AppendData(buffer, 0, readTail);
        }

        return $"{length}:{Convert.ToHexString(sha.GetHashAndReset())}";
    }

    private static async Task<string> ComputeFullSha256Async(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(fs, ct);
        return Convert.ToHexString(hash);
    }
}
