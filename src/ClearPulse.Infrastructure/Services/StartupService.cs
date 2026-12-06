using System.Diagnostics;
using System.Runtime.InteropServices;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class StartupService : IStartupService
{
    private const string RunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunWowSubKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRunSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32SubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedFolderSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    private readonly IElevationService _elevation;
    private readonly IOperationHistoryService _history;

    public StartupService(IElevationService elevation, IOperationHistoryService history)
    {
        _elevation = elevation;
        _history = history;
    }

    public Task<IReadOnlyList<StartupEntry>> GetStartupEntriesAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<StartupEntry>>(() =>
        {
            var entries = new List<StartupEntry>();

            ReadRunKey(Registry.CurrentUser, RunSubKey, ApprovedRunSubKey, StartupSourceType.RegistryCurrentUser, "HKCU\\Run", false, entries, ct);
            ReadRunKey(Registry.LocalMachine, RunSubKey, ApprovedRunSubKey, StartupSourceType.RegistryLocalMachine, "HKLM\\Run", true, entries, ct);
            ReadRunKey(Registry.LocalMachine, RunWowSubKey, ApprovedRun32SubKey, StartupSourceType.RegistryLocalMachine, "HKLM\\Run (32-bit)", true, entries, ct);

            ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Registry.CurrentUser, "Startup (User)", false, entries, ct);
            ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Registry.LocalMachine, "Startup (All Users)", true, entries, ct);

            ReadScheduledTasks(entries, ct);

            return entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }, ct);
    }

    public async Task<(bool Success, string Message)> SetEnabledAsync(StartupEntry entry, bool enable, CancellationToken ct = default)
    {
        if (!entry.CanToggle)
            return (false, $"'{entry.Name}' is a protected Windows security/system startup entry and cannot be disabled.");

        if (entry.RequiresElevation && !_elevation.IsElevated)
            return (false, "Administrator privileges are required to modify machine-wide startup items.");

        var result = await Task.Run(() =>
        {
            try
            {
                if (entry.SourceType == StartupSourceType.ScheduledTask)
                {
                    return ToggleScheduledTask(entry.InternalKeyOrPath, enable);
                }

                var isHklm = entry.SourceType == StartupSourceType.RegistryLocalMachine ||
                             entry.LocationLabel.Contains("All Users", StringComparison.OrdinalIgnoreCase);

                var root = isHklm ? Registry.LocalMachine : Registry.CurrentUser;
                var approvedSubKey = entry.SourceType == StartupSourceType.StartupFolder
                    ? ApprovedFolderSubKey
                    : (entry.LocationLabel.Contains("32-bit", StringComparison.OrdinalIgnoreCase) ? ApprovedRun32SubKey : ApprovedRunSubKey);

                using var key = root.CreateSubKey(approvedSubKey, writable: true);
                if (key is null)
                    return (false, "Unable to open StartupApproved registry key.");

                // Windows StartupApproved format: 12-byte value; byte[0] = 0x02 (enabled) or 0x03 (disabled)
                var data = new byte[12];
                data[0] = enable ? (byte)0x02 : (byte)0x03;
                if (!enable)
                {
                    var ft = DateTime.UtcNow.ToFileTimeUtc();
                    BitConverter.GetBytes(ft).CopyTo(data, 4);
                }

                key.SetValue(entry.InternalKeyOrPath, data, RegistryValueKind.Binary);
                entry.IsEnabled = enable;
                return (true, enable ? "Startup item enabled." : "Startup item disabled.");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }, ct);

        if (result.Item1)
        {
            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Startup",
                enable ? "Enable" : "Disable",
                $"{entry.Name} ({entry.LocationLabel})",
                0,
                true), CancellationToken.None);
        }

        return result;
    }

    public Task<(bool Success, string Message)> RestoreOriginalAsync(StartupEntry entry, CancellationToken ct = default)
        => SetEnabledAsync(entry, entry.OriginalEnabled, ct);

    private static void ReadRunKey(
        RegistryKey root,
        string runPath,
        string approvedPath,
        StartupSourceType sourceType,
        string label,
        bool requiresElevation,
        List<StartupEntry> entries,
        CancellationToken ct)
    {
        try
        {
            using var runKey = root.OpenSubKey(runPath, false);
            if (runKey is null) return;
            using var approvedKey = root.OpenSubKey(approvedPath, false);

            foreach (var name in runKey.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(name)) continue;

                var cmd = runKey.GetValue(name)?.ToString() ?? string.Empty;
                var exe = ExtractExecutablePath(cmd);
                var enabled = ReadStartupApprovedEnabled(approvedKey, name);

                var isProtected = IsProtectedWindowsStartup(name, exe);
                entries.Add(new StartupEntry
                {
                    Id = $"{label}:{name}",
                    Name = name,
                    Command = cmd,
                    ExecutablePath = exe,
                    Publisher = ReadPublisher(exe),
                    LocationLabel = label,
                    SourceType = sourceType,
                    Impact = EstimateImpact(exe),
                    IsEnabled = enabled,
                    OriginalEnabled = enabled,
                    CanToggle = !isProtected,
                    RequiresElevation = requiresElevation,
                    InternalKeyOrPath = name
                });
            }
        }
        catch { }
    }

    private static void ReadStartupFolder(
        string folderPath,
        RegistryKey root,
        string label,
        bool requiresElevation,
        List<StartupEntry> entries,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return;

        try
        {
            using var approvedKey = root.OpenSubKey(ApprovedFolderSubKey, false);
            foreach (var file in Directory.EnumerateFiles(folderPath))
            {
                ct.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;

                var enabled = ReadStartupApprovedEnabled(approvedKey, fileName);
                entries.Add(new StartupEntry
                {
                    Id = $"{label}:{fileName}",
                    Name = Path.GetFileNameWithoutExtension(fileName),
                    Command = file,
                    ExecutablePath = file,
                    Publisher = "Startup Shortcut",
                    LocationLabel = label,
                    SourceType = StartupSourceType.StartupFolder,
                    Impact = StartupImpact.Low,
                    IsEnabled = enabled,
                    OriginalEnabled = enabled,
                    RequiresElevation = requiresElevation,
                    InternalKeyOrPath = fileName
                });
            }
        }
        catch { }
    }

    private static void ReadScheduledTasks(List<StartupEntry> entries, CancellationToken ct)
    {
        try
        {
            var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType is null) return;
            dynamic? service = Activator.CreateInstance(schedulerType);
            if (service is null) return;

            service.Connect();
            var rootFolder = service.GetFolder(@"\");
            CollectTasksRecursive(rootFolder, entries, ct);
            Marshal.FinalReleaseComObject(service);
        }
        catch { }
    }

    private static void CollectTasksRecursive(dynamic folder, List<StartupEntry> entries, CancellationToken ct)
    {
        try
        {
            string folderPath = folder.Path;
            if (folderPath.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
                return;

            var tasks = folder.GetTasks(0);
            foreach (dynamic task in tasks)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    string name = task.Name;
                    string path = task.Path;
                    bool enabled = task.Enabled;
                    string cmd = string.Empty;
                    try
                    {
                        var def = task.Definition;
                        if (def.Actions.Count > 0)
                        {
                            var action = def.Actions[1];
                            if (action.Type == 0) // TASK_ACTION_EXEC
                                cmd = $"{action.Path} {action.Arguments}".Trim();
                        }
                    }
                    catch { }

                    var exe = ExtractExecutablePath(cmd);
                    entries.Add(new StartupEntry
                    {
                        Id = $"Task:{path}",
                        Name = name,
                        Command = string.IsNullOrWhiteSpace(cmd) ? "(Scheduled Task Action)" : cmd,
                        ExecutablePath = exe,
                        Publisher = ReadPublisher(exe),
                        LocationLabel = "Task Scheduler",
                        SourceType = StartupSourceType.ScheduledTask,
                        Impact = StartupImpact.Medium,
                        IsEnabled = enabled,
                        OriginalEnabled = enabled,
                        RequiresElevation = true,
                        InternalKeyOrPath = path
                    });
                }
                catch { }
            }

            var subFolders = folder.GetFolders(0);
            foreach (dynamic sub in subFolders)
                CollectTasksRecursive(sub, entries, ct);
        }
        catch { }
    }

    private static (bool Success, string Message) ToggleScheduledTask(string taskPath, bool enable)
    {
        try
        {
            var schedulerType = Type.GetTypeFromProgID("Schedule.Service");
            if (schedulerType is null) return (false, "Task Scheduler service unavailable.");
            dynamic? service = Activator.CreateInstance(schedulerType);
            if (service is null) return (false, "Unable to instantiate Task Scheduler.");
            service.Connect();
            var folder = service.GetFolder(Path.GetDirectoryName(taskPath) ?? @"\");
            var task = folder.GetTask(Path.GetFileName(taskPath));
            task.Enabled = enable;
            Marshal.FinalReleaseComObject(service);
            return (true, enable ? "Scheduled task enabled." : "Scheduled task disabled.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static bool IsProtectedWindowsStartup(string name, string exePath)
    {
        if (name.Equals("SecurityHealth", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("WindowsDefender", StringComparison.OrdinalIgnoreCase))
            return true;

        var sysDir = Environment.SystemDirectory;
        return !string.IsNullOrEmpty(exePath) &&
               !string.IsNullOrEmpty(sysDir) &&
               exePath.StartsWith(sysDir, StringComparison.OrdinalIgnoreCase) &&
               exePath.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReadStartupApprovedEnabled(RegistryKey? approvedKey, string name)
    {
        if (approvedKey is null) return true;
        if (approvedKey.GetValue(name) is byte[] bytes && bytes.Length > 0)
            return bytes[0] == 0x02 || bytes[0] == 0x06;
        return true;
    }

    public static string ExtractExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return string.Empty;

        var expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        if (expanded.StartsWith('"'))
        {
            var endQuote = expanded.IndexOf('"', 1);
            if (endQuote > 1)
                return expanded[1..endQuote];
        }

        var exeIdx = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return expanded[..(exeIdx + 4)];

        var firstSpace = expanded.IndexOf(' ');
        return firstSpace > 0 ? expanded[..firstSpace] : expanded;
    }

    private static string ReadPublisher(string exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return "Unknown";
            var info = FileVersionInfo.GetVersionInfo(exePath);
            return string.IsNullOrWhiteSpace(info.CompanyName) ? "Unknown" : info.CompanyName.Trim();
        }
        catch
        {
            return "Unknown";
        }
    }

    private static StartupImpact EstimateImpact(string exePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                return StartupImpact.NotMeasured;

            var len = new FileInfo(exePath).Length;
            return len > 40 * 1024 * 1024 ? StartupImpact.High
                : len > 8 * 1024 * 1024 ? StartupImpact.Medium
                : StartupImpact.Low;
        }
        catch
        {
            return StartupImpact.NotMeasured;
        }
    }
}
