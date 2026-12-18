using System.Diagnostics;
using System.ServiceProcess;
using System.Text;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class MaintenanceService : IMaintenanceService
{
    private readonly IElevationService _elevation;
    private readonly IOperationHistoryService _history;

    public MaintenanceService(IElevationService elevation, IOperationHistoryService history)
    {
        _elevation = elevation;
        _history = history;
    }

    public Task<IReadOnlyList<MaintenanceTaskInfo>> GetTasksAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<MaintenanceTaskInfo>>(() =>
        {
            var wuDownload = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
            long wuBytes = 0;
            if (Directory.Exists(wuDownload))
            {
                try
                {
                    wuBytes = Directory.EnumerateFiles(wuDownload, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true })
                        .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
                }
                catch { }
            }

            return
            [
                new MaintenanceTaskInfo
                {
                    Id = "dism_analyze",
                    TitleKey = "Maint.Task.DismAnalyze",
                    DescriptionKey = "Maint.Task.DismAnalyzeDesc",
                    RequiresElevation = true,
                    StatusText = _elevation.IsElevated ? "Ready" : "Requires Administrator"
                },
                new MaintenanceTaskInfo
                {
                    Id = "dism_clean",
                    TitleKey = "Maint.Task.DismClean",
                    DescriptionKey = "Maint.Task.DismCleanDesc",
                    RequiresElevation = true,
                    StatusText = _elevation.IsElevated ? "Ready" : "Requires Administrator"
                },
                new MaintenanceTaskInfo
                {
                    Id = "wu_cache",
                    TitleKey = "Maint.Task.WuCache",
                    DescriptionKey = "Maint.Task.WuCacheDesc",
                    RequiresElevation = true,
                    EstimatedReclaimableBytes = wuBytes,
                    StatusText = _elevation.IsElevated ? "Ready" : "Requires Administrator"
                },
                new MaintenanceTaskInfo
                {
                    Id = "dns_flush",
                    TitleKey = "Maint.Task.DnsFlush",
                    DescriptionKey = "Maint.Task.DnsFlushDesc",
                    RequiresElevation = false,
                    StatusText = "Ready"
                }
            ];
        }, ct);
    }

    public async Task<MaintenanceTaskResult> RunTaskAsync(
        string taskId,
        IProgress<string>? outputLine = null,
        CancellationToken ct = default)
    {
        MaintenanceTaskResult result = taskId switch
        {
            "dns_flush" => await RunProcessTaskAsync(
                Path.Combine(Environment.SystemDirectory, "ipconfig.exe"),
                "/flushdns",
                outputLine,
                ct),

            "dism_analyze" => _elevation.IsElevated
                ? await RunProcessTaskAsync(
                    Path.Combine(Environment.SystemDirectory, "Dism.exe"),
                    "/Online /Cleanup-Image /AnalyzeComponentStore",
                    outputLine,
                    ct)
                : new MaintenanceTaskResult(false, "Administrator privileges required for DISM.", "Elevation required."),

            "dism_clean" => _elevation.IsElevated
                ? await RunProcessTaskAsync(
                    Path.Combine(Environment.SystemDirectory, "Dism.exe"),
                    "/Online /Cleanup-Image /StartComponentCleanup",
                    outputLine,
                    ct)
                : new MaintenanceTaskResult(false, "Administrator privileges required for DISM.", "Elevation required."),

            "wu_cache" => await CleanWindowsUpdateCacheAsync(outputLine, ct),

            _ => new MaintenanceTaskResult(false, "Unknown maintenance task.", string.Empty)
        };

        await _history.RecordAsync(new OperationLogEntry(
            Guid.NewGuid().ToString("N")[..10],
            DateTime.UtcNow,
            "Maintenance",
            taskId,
            result.Summary,
            result.FreedBytes,
            result.Success), CancellationToken.None);

        return result;
    }

    public Task<bool> IsStorageSenseEnabledAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", false);
                var val = key?.GetValue("01");
                return val is int i && i == 1;
            }
            catch
            {
                return false;
            }
        }, ct);
    }

    private async Task<MaintenanceTaskResult> CleanWindowsUpdateCacheAsync(IProgress<string>? outputLine, CancellationToken ct)
    {
        if (!_elevation.IsElevated)
            return new MaintenanceTaskResult(false, "Administrator privileges required to manage Windows Update cache.", "Elevation required.");

        var log = new StringBuilder();
        void Emit(string line)
        {
            log.AppendLine(line);
            outputLine?.Report(line);
        }

        long freed = 0;
        var downloadDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
        var wasRunning = false;

        try
        {
            using var sc = new ServiceController("wuauserv");
            wasRunning = sc.Status == ServiceControllerStatus.Running;
            if (wasRunning)
            {
                Emit("Stopping Windows Update service (wuauserv)...");
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(25));
            }

            if (Directory.Exists(downloadDir))
            {
                foreach (var file in Directory.EnumerateFiles(downloadDir, "*", new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true }))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var len = new FileInfo(file).Length;
                        File.Delete(file);
                        freed += len;
                    }
                    catch { }
                }

                foreach (var dir in Directory.EnumerateDirectories(downloadDir))
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }

            Emit($"Cleared Windows Update download cache ({freed:N0} bytes).");
            return new MaintenanceTaskResult(true, "Windows Update download cache cleared.", log.ToString(), freed);
        }
        catch (OperationCanceledException)
        {
            Emit("Operation cancelled; restoring Windows Update service state...");
            return new MaintenanceTaskResult(false, "Cancelled.", log.ToString(), freed);
        }
        catch (Exception ex)
        {
            Emit($"Error: {ex.Message}");
            return new MaintenanceTaskResult(false, ex.Message, log.ToString(), freed);
        }
        finally
        {
            if (wasRunning)
            {
                try
                {
                    using var scRecover = new ServiceController("wuauserv");
                    if (scRecover.Status != ServiceControllerStatus.Running)
                    {
                        Emit("Restarting Windows Update service (wuauserv)...");
                        scRecover.Start();
                        scRecover.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(25));
                    }
                }
                catch (Exception exRecover)
                {
                    Emit($"Warning: failed to restart wuauserv automatically: {exRecover.Message}");
                }
            }
        }
    }

    private static async Task<MaintenanceTaskResult> RunProcessTaskAsync(
        string fileName,
        string args,
        IProgress<string>? outputLine,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
            return new MaintenanceTaskResult(false, "Failed to start process.", string.Empty);

        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { } });

        // Drain both pipes concurrently so a full stderr buffer cannot stall the command.
        var readErrors = proc.StandardError.ReadToEndAsync(ct);
        while (await proc.StandardOutput.ReadLineAsync(ct) is { } line)
        {
            sb.AppendLine(line);
            outputLine?.Report(line);
        }

        var err = await readErrors;
        if (!string.IsNullOrWhiteSpace(err))
        {
            sb.AppendLine(err);
            outputLine?.Report(err);
        }

        await proc.WaitForExitAsync(ct);
        return new MaintenanceTaskResult(
            proc.ExitCode == 0,
            proc.ExitCode == 0 ? "Completed successfully." : $"Exited with code {proc.ExitCode}.",
            sb.ToString());
    }
}
