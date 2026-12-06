using System.Diagnostics;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace ClearPulse.Infrastructure.Services;

public sealed class UninstallerService : IUninstallerService
{
    private readonly IOperationHistoryService _history;
    private readonly IProtectedPathGuard _guard;

    public UninstallerService(IOperationHistoryService history, IProtectedPathGuard guard)
    {
        _history = history;
        _guard = guard;
    }

    public Task<IReadOnlyList<InstalledApplication>> GetInstalledApplicationsAsync(bool includeSystemComponents = false, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<InstalledApplication>>(() =>
        {
            var apps = new Dictionary<string, InstalledApplication>(StringComparer.OrdinalIgnoreCase);

            ReadUninstallHive(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM", includeSystemComponents, apps, ct);
            ReadUninstallHive(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM (32-bit)", includeSystemComponents, apps, ct);
            ReadUninstallHive(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "HKCU", includeSystemComponents, apps, ct);

            ReadStorePackages(apps, ct);

            return apps.Values
                .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }, ct);
    }

    public async Task<(bool Launched, int? ExitCode, string Message)> LaunchUninstallerAsync(InstalledApplication app, CancellationToken ct = default)
    {
        try
        {
            if (app.SourceType == AppSourceType.StoreMsix && !string.IsNullOrWhiteSpace(app.PackageFullName))
            {
                var pm = new PackageManager();
                var op = pm.RemovePackageAsync(app.PackageFullName);
                await op.AsTask(ct);
                await _history.RecordAsync(new OperationLogEntry(
                    Guid.NewGuid().ToString("N")[..10],
                    DateTime.UtcNow,
                    "Uninstaller",
                    "Remove Store Package",
                    app.DisplayName,
                    app.EstimatedSizeBytes ?? 0,
                    true), CancellationToken.None);
                return (true, 0, $"{app.DisplayName} uninstalled.");
            }

            if (string.IsNullOrWhiteSpace(app.UninstallString))
                return (false, null, "No uninstall command registered for this application.");

            var (fileName, args) = ParseCommandLine(app.UninstallString);
            if (string.IsNullOrWhiteSpace(fileName))
                return (false, null, "Uninstall command format is invalid.");

            // Never execute arbitrary commands inside unverified temp/downloads without user awareness:
            // Here the command comes directly from Windows Uninstall registry key invoked by explicit user click.
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = true
            };

            using var proc = Process.Start(psi);
            if (proc is null)
                return (false, null, "Failed to start native uninstaller.");

            await proc.WaitForExitAsync(ct);

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Uninstaller",
                "Run Native Uninstaller",
                $"{app.DisplayName} (ExitCode {proc.ExitCode})",
                0,
                proc.ExitCode == 0), CancellationToken.None);

            return (true, proc.ExitCode, $"Uninstaller exited with code {proc.ExitCode}.");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public Task<IReadOnlyList<LeftoverItem>> ScanLeftoversAsync(InstalledApplication app, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<LeftoverItem>>(() =>
        {
            var results = new List<LeftoverItem>();
            if (string.IsNullOrWhiteSpace(app.DisplayName) || app.DisplayName.Length < 3)
                return results;

            var candidateFolders = new List<string>();
            if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
                candidateFolders.Add(app.InstallLocation);

            var cleanName = SanitizeFolderToken(app.DisplayName);
            var cleanPub = SanitizeFolderToken(app.Publisher);

            string[] appDataRoots =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
            ];

            foreach (var root in appDataRoots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                    continue;

                if (!string.IsNullOrEmpty(cleanName))
                {
                    var direct = Path.Combine(root, cleanName);
                    if (Directory.Exists(direct))
                        candidateFolders.Add(direct);
                }

                if (!string.IsNullOrEmpty(cleanPub) && !string.IsNullOrEmpty(cleanName))
                {
                    var nested = Path.Combine(root, cleanPub, cleanName);
                    if (Directory.Exists(nested))
                        candidateFolders.Add(nested);
                }
            }

            foreach (var folder in candidateFolders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (IsUnsafeLeftoverRoot(folder, appDataRoots) || _guard.IsPathProtectedForCleanup(folder))
                    continue;
                var size = ComputeFolderSizeSafe(folder, ct);
                results.Add(new LeftoverItem
                {
                    Path = folder,
                    IsRegistryKey = false,
                    SizeBytes = size,
                    IsSelected = false // Never auto-select leftovers for deletion
                });
            }

            return results;
        }, ct);
    }

    private static void ReadUninstallHive(
        RegistryKey root,
        string subKeyPath,
        string hiveLabel,
        bool includeSystem,
        Dictionary<string, InstalledApplication> apps,
        CancellationToken ct)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath, false);
            if (key is null) return;

            foreach (var childName in key.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var appKey = key.OpenSubKey(childName, false);
                    if (appKey is null) continue;

                    var displayName = appKey.GetValue("DisplayName")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(displayName))
                        continue;

                    var isSys = Convert.ToInt32(appKey.GetValue("SystemComponent") ?? 0) == 1
                                || !string.IsNullOrWhiteSpace(appKey.GetValue("ParentKeyName")?.ToString());
                    if (isSys && !includeSystem)
                        continue;

                    var uninstall = appKey.GetValue("UninstallString")?.ToString()?.Trim() ?? string.Empty;
                    var quietUninstall = appKey.GetValue("QuietUninstallString")?.ToString()?.Trim() ?? string.Empty;
                    var isMsi = Convert.ToInt32(appKey.GetValue("WindowsInstaller") ?? 0) == 1
                                || uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase);

                    long? sizeBytes = null;
                    if (appKey.GetValue("EstimatedSize") is int kb && kb > 0)
                        sizeBytes = (long)kb * 1024;

                    var rawDate = appKey.GetValue("InstallDate")?.ToString()?.Trim() ?? string.Empty;
                    var formattedDate = rawDate.Length == 8
                        ? $"{rawDate[..4]}-{rawDate[4..6]}-{rawDate[6..8]}"
                        : rawDate;

                    var iconRaw = appKey.GetValue("DisplayIcon")?.ToString()?.Trim() ?? string.Empty;
                    var installLoc = appKey.GetValue("InstallLocation")?.ToString()?.Trim() ?? string.Empty;
                    if (string.IsNullOrEmpty(iconRaw) && !string.IsNullOrEmpty(uninstall))
                        iconRaw = StartupService.ExtractExecutablePath(uninstall);

                    var dedupKey = $"{displayName}|{appKey.GetValue("DisplayVersion")}";
                    if (apps.ContainsKey(dedupKey))
                        continue;

                    apps[dedupKey] = new InstalledApplication
                    {
                        Id = childName,
                        DisplayName = displayName,
                        Publisher = appKey.GetValue("Publisher")?.ToString()?.Trim() ?? "Unknown",
                        Version = appKey.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "-",
                        InstallDate = string.IsNullOrEmpty(formattedDate) ? "-" : formattedDate,
                        EstimatedSizeBytes = sizeBytes,
                        InstallLocation = installLoc,
                        UninstallString = uninstall,
                        QuietUninstallString = quietUninstall,
                        ModifyPath = appKey.GetValue("ModifyPath")?.ToString()?.Trim() ?? string.Empty,
                        RegistryKeyPath = $"{hiveLabel}\\{subKeyPath}\\{childName}",
                        IconPath = CleanIconPath(iconRaw),
                        SourceType = isMsi ? AppSourceType.Msi : AppSourceType.Win32,
                        IsSystemComponent = isSys
                    };
                }
                catch { }
            }
        }
        catch { }
    }

    private static void ReadStorePackages(Dictionary<string, InstalledApplication> apps, CancellationToken ct)
    {
        try
        {
            var pm = new PackageManager();
            foreach (var pkg in pm.FindPackagesForUser(string.Empty))
            {
                ct.ThrowIfCancellationRequested();
                if (pkg.IsFramework || pkg.IsResourcePackage)
                    continue;

                var name = pkg.DisplayName;
                if (string.IsNullOrWhiteSpace(name))
                    name = pkg.Id.Name;

                var ver = pkg.Id.Version;
                var versionStr = $"{ver.Major}.{ver.Minor}.{ver.Build}.{ver.Revision}";
                var key = $"MSIX:{pkg.Id.FullName}";
                if (apps.ContainsKey(key))
                    continue;

                string installLoc = string.Empty;
                try { installLoc = pkg.InstalledPath; } catch { }

                apps[key] = new InstalledApplication
                {
                    Id = pkg.Id.FullName,
                    DisplayName = name,
                    Publisher = string.IsNullOrWhiteSpace(pkg.PublisherDisplayName) ? pkg.Id.Publisher : pkg.PublisherDisplayName,
                    Version = versionStr,
                    InstallDate = pkg.InstalledDate.ToLocalTime().ToString("yyyy-MM-dd"),
                    InstallLocation = installLoc,
                    SourceType = AppSourceType.StoreMsix,
                    PackageFullName = pkg.Id.FullName,
                    RegistryKeyPath = "Windows PackageManager (MSIX)"
                };
            }
        }
        catch { }
    }

    private static (string FileName, string Args) ParseCommandLine(string command)
    {
        var trimmed = Environment.ExpandEnvironmentVariables(command.Trim());
        if (trimmed.StartsWith('"'))
        {
            var close = trimmed.IndexOf('"', 1);
            if (close > 1)
                return (trimmed[1..close], trimmed[(close + 1)..].Trim());
        }

        var exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return (trimmed[..(exeIdx + 4)], trimmed[(exeIdx + 4)..].Trim());

        var space = trimmed.IndexOf(' ');
        return space > 0 ? (trimmed[..space], trimmed[(space + 1)..].Trim()) : (trimmed, string.Empty);
    }

    private static string CleanIconPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var clean = raw.Trim().Trim('"');
        var comma = clean.IndexOf(',');
        if (comma > 0) clean = clean[..comma];
        return clean.Trim('"');
    }

    private static string SanitizeFolderToken(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        var invalid = Path.GetInvalidFileNameChars();
        return new string(input.Where(c => !invalid.Contains(c)).ToArray()).Trim();
    }

    private static bool IsUnsafeLeftoverRoot(string folder, string[] appDataRoots)
    {
        var normalized = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normalized.Length < 10)
            return true;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.IsNullOrEmpty(userProfile) && normalized.Equals(userProfile, StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var root in appDataRoots)
        {
            var r = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrEmpty(r) && normalized.Equals(r, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static long ComputeFolderSizeSafe(string folder, CancellationToken ct)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions
                     {
                         IgnoreInaccessible = true,
                         RecurseSubdirectories = true,
                         AttributesToSkip = FileAttributes.ReparsePoint
                     }))
            {
                ct.ThrowIfCancellationRequested();
                try { total += new FileInfo(file).Length; } catch { }
            }
        }
        catch { }
        return total;
    }
}
