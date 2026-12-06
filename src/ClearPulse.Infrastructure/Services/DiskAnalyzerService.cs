using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;

namespace ClearPulse.Infrastructure.Services;

public sealed class DiskAnalyzerService : IDiskAnalyzerService
{
    private static readonly HashSet<string> MediaExts = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".mp3", ".flac", ".wav", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".heic", ".raw" };

    private static readonly HashSet<string> ArchiveExts = new(StringComparer.OrdinalIgnoreCase)
        { ".zip", ".7z", ".rar", ".tar", ".gz", ".iso", ".cab", ".xz" };

    private static readonly HashSet<string> DocExts = new(StringComparer.OrdinalIgnoreCase)
        { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".csv", ".json", ".xml" };

    private static readonly HashSet<string> AppExts = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".msi", ".msix", ".sys", ".pdb", ".lib" };

    public Task<DiskAnalysisResult> AnalyzeAsync(
        string rootPath,
        IProgress<(int FilesScanned, string CurrentFolder)>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var filesScanned = 0;
            var skippedFolders = 0;
            var largestHeap = new PriorityQueue<DiskNode, long>();
            var categorySizes = new ConcurrentDictionary<string, (long Bytes, int Count)>();

            var rootInfo = new DirectoryInfo(rootPath);
            var rootNode = Traverse(rootInfo, ref filesScanned, ref skippedFolders, largestHeap, categorySizes, progress, ct);
            ComputePercentagesRecursive(rootNode);

            var largestFiles = new List<DiskNode>(largestHeap.Count);
            while (largestHeap.TryDequeue(out var item, out _))
                largestFiles.Add(item);
            largestFiles.Reverse();

            var totalBytes = Math.Max(1, rootNode.SizeBytes);
            var colorMap = new Dictionary<string, string>
            {
                ["Media"] = "#107C41",
                ["Apps"] = "#0969DA",
                ["Archives"] = "#B25E09",
                ["Documents"] = "#6E40C9",
                ["Other"] = "#6B7280"
            };

            var dist = categorySizes
                .Select(kvp => new FileTypeDistributionItem(
                    kvp.Key,
                    kvp.Value.Bytes,
                    kvp.Value.Count,
                    (double)kvp.Value.Bytes / totalBytes * 100.0,
                    colorMap.GetValueOrDefault(kvp.Key, "#6B7280")))
                .OrderByDescending(d => d.SizeBytes)
                .ToList();

            sw.Stop();
            return new DiskAnalysisResult(
                rootPath,
                rootNode,
                largestFiles,
                dist,
                filesScanned,
                skippedFolders,
                sw.Elapsed);
        }, ct);
    }

    private static DiskNode Traverse(
        DirectoryInfo dir,
        ref int filesScanned,
        ref int skippedFolders,
        PriorityQueue<DiskNode, long> largestHeap,
        ConcurrentDictionary<string, (long Bytes, int Count)> categorySizes,
        IProgress<(int FilesScanned, string CurrentFolder)>? progress,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var node = new DiskNode
        {
            Name = string.IsNullOrEmpty(dir.Name) ? dir.FullName : dir.Name,
            FullPath = dir.FullName,
            IsDirectory = true,
            LastModifiedUtc = dir.LastWriteTimeUtc
        };

        try
        {
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                skippedFolders++;
                return node;
            }

            foreach (var fi in dir.EnumerateFiles())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;

                    var len = fi.Length;
                    var cat = ClassifyExtension(fi.Extension);
                    node.SizeBytes += len;
                    node.FileCount++;
                    filesScanned++;

                    categorySizes.AddOrUpdate(cat, (len, 1), (_, prev) => (prev.Bytes + len, prev.Count + 1));

                    var fileNode = new DiskNode
                    {
                        Name = fi.Name,
                        FullPath = fi.FullName,
                        IsDirectory = false,
                        SizeBytes = len,
                        FileCount = 1,
                        LastModifiedUtc = fi.LastWriteTimeUtc,
                        Category = cat
                    };

                    if (len > 0)
                    {
                        if (largestHeap.Count < 100)
                        {
                            largestHeap.Enqueue(fileNode, len);
                        }
                        else if (largestHeap.TryPeek(out _, out var minLen) && len > minLen)
                        {
                            largestHeap.Dequeue();
                            largestHeap.Enqueue(fileNode, len);
                        }
                    }

                    // Keep direct files for normal-sized folders, and large files (>= 1 MB) for massive folders to bound memory
                    if (len >= 1 * 1024 * 1024 || dir.Parent is null || node.FileCount <= 250)
                        node.Children.Add(fileNode);
                }
                catch { }
            }

            if (filesScanned % 400 == 0)
                progress?.Report((filesScanned, dir.FullName));

            foreach (var sub in dir.EnumerateDirectories())
            {
                ct.ThrowIfCancellationRequested();
                var childNode = Traverse(sub, ref filesScanned, ref skippedFolders, largestHeap, categorySizes, progress, ct);
                node.SizeBytes += childNode.SizeBytes;
                node.FileCount += childNode.FileCount;
                node.FolderCount += 1 + childNode.FolderCount;
                node.Children.Add(childNode);
            }

            node.Children.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        }
        catch (UnauthorizedAccessException)
        {
            skippedFolders++;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            skippedFolders++;
        }

        return node;
    }

    private static void ComputePercentagesRecursive(DiskNode node)
    {
        if (node.SizeBytes <= 0) return;
        foreach (var child in node.Children)
        {
            child.PercentageOfParent = (double)child.SizeBytes / node.SizeBytes * 100.0;
            if (child.IsDirectory)
                ComputePercentagesRecursive(child);
        }
    }

    private static string ClassifyExtension(string ext)
    {
        if (MediaExts.Contains(ext)) return "Media";
        if (AppExts.Contains(ext)) return "Apps";
        if (ArchiveExts.Contains(ext)) return "Archives";
        if (DocExts.Contains(ext)) return "Documents";
        return "Other";
    }
}
