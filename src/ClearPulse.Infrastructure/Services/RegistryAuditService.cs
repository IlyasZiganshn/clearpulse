using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class RegistryAuditService : IRegistryAuditService
{
    private readonly IProtectedPathGuard _guard;
    private readonly IBackupService _backup;
    private readonly ISettingsService _settings;
    private readonly IOperationHistoryService _history;

    public RegistryAuditService(
        IProtectedPathGuard guard,
        IBackupService backup,
        ISettingsService settings,
        IOperationHistoryService history)
    {
        _guard = guard;
        _backup = backup;
        _settings = settings;
        _history = history;
    }

    public Task<IReadOnlyList<RegistryFinding>> ScanAsync(
        IReadOnlyCollection<RegistryIssueKind> kinds,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<RegistryFinding>>(() =>
        {
            var findings = new List<RegistryFinding>();
            var readyFixedDrives = DriveInfo.GetDrives()
                .Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
                .Select(d => d.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var exclusions = _settings.Current.ExcludedRegistryKeys;

            if (kinds.Contains(RegistryIssueKind.OrphanedUninstaller))
            {
                progress?.Report("Auditing Uninstall registry keys...");
                ScanUninstallKeys(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false, readyFixedDrives, exclusions, findings, ct);
                ScanUninstallKeys(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", true, readyFixedDrives, exclusions, findings, ct);
            }

            if (kinds.Contains(RegistryIssueKind.InvalidAppPath))
            {
                progress?.Report("Auditing App Paths...");
                ScanAppPaths(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", false, readyFixedDrives, exclusions, findings, ct);
                ScanAppPaths(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", true, readyFixedDrives, exclusions, findings, ct);
            }

            if (kinds.Contains(RegistryIssueKind.MissingSharedDll))
            {
                progress?.Report("Auditing SharedDLLs...");
                ScanSharedDlls(readyFixedDrives, exclusions, findings, ct);
            }

            if (kinds.Contains(RegistryIssueKind.BrokenStartupReference))
            {
                progress?.Report("Auditing Startup Run entries...");
                ScanRunReferences(Registry.CurrentUser, "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false, readyFixedDrives, exclusions, findings, ct);
                ScanRunReferences(Registry.LocalMachine, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true, readyFixedDrives, exclusions, findings, ct);
            }

            if (kinds.Contains(RegistryIssueKind.DeadMuiCache))
            {
                progress?.Report("Auditing MUI Cache...");
                ScanMuiCache(readyFixedDrives, exclusions, findings, ct);
            }

            return findings;
        }, ct);
    }

    public async Task<RegistryCleanupResult> ApplyFixesWithBackupAsync(
        IReadOnlyList<RegistryFinding> findings,
        bool alsoCreateRestorePoint,
        CancellationToken ct = default)
    {
        var selected = findings.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0)
            return new RegistryCleanupResult(string.Empty, false, 0, 0, ["No registry findings selected."]);

        var exclusions = _settings.Current.ExcludedRegistryKeys;
        var safeBatch = selected.Where(f => !_guard.IsRegistryPathProtected(f.FullKeyPath, exclusions)).ToList();
        if (safeBatch.Count == 0)
            return new RegistryCleanupResult(string.Empty, false, 0, 0, ["All selected keys are protected by safety policy."]);

        // Mandatory verified .reg backup BEFORE any modification
        var backup = await _backup.CreateRegistryBackupAsync(safeBatch, ct);
        if (!backup.IsVerified)
            return new RegistryCleanupResult(backup.FilePath, false, 0, safeBatch.Count, ["Backup verification failed. Aborted safely."]);

        string? restoreWarning = null;
        if (alsoCreateRestorePoint)
        {
            var rpRes = await _backup.CreateSystemRestorePointAsync("ClearPulse Registry Cleanup", ct);
            if (!rpRes.Success)
                restoreWarning = $"Note: Optional System Restore Point was not created ({rpRes.Message}). Registry cleanup proceeded with verified .reg backup.";
        }

        var fixedCount = 0;
        var failedCount = 0;
        var errors = new List<string>();
        if (restoreWarning is not null)
            errors.Add(restoreWarning);

        await Task.Run(() =>
        {
            foreach (var item in safeBatch)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var root = item.Hive.Equals("HKCU", StringComparison.OrdinalIgnoreCase)
                        ? Registry.CurrentUser
                        : Registry.LocalMachine;

                    if (string.IsNullOrEmpty(item.ValueName))
                    {
                        var lastSlash = item.SubKeyPath.LastIndexOf('\\');
                        if (lastSlash > 0)
                        {
                            var parentPath = item.SubKeyPath[..lastSlash];
                            var childName = item.SubKeyPath[(lastSlash + 1)..];
                            using var parent = root.OpenSubKey(parentPath, writable: true);
                            parent?.DeleteSubKeyTree(childName, throwOnMissingSubKey: false);
                        }
                    }
                    else
                    {
                        using var key = root.OpenSubKey(item.SubKeyPath, writable: true);
                        key?.DeleteValue(item.ValueName, throwOnMissingValue: false);
                    }

                    fixedCount++;
                }
                catch (Exception ex)
                {
                    failedCount++;
                    if (errors.Count < 20)
                        errors.Add($"{item.FullKeyPath}: {ex.Message}");
                }
            }
        }, ct);

        await _history.RecordAsync(new OperationLogEntry(
            Guid.NewGuid().ToString("N")[..10],
            DateTime.UtcNow,
            "Registry",
            "Backup & Clean",
            $"Fixed {fixedCount} registry items ({failedCount} failed). Backup: {Path.GetFileName(backup.FilePath)}",
            backup.FileSizeBytes,
            failedCount == 0,
            backup.FilePath), CancellationToken.None);

        return new RegistryCleanupResult(backup.FilePath, true, fixedCount, failedCount, errors);
    }

    private void ScanUninstallKeys(
        RegistryKey root,
        string hive,
        string subKey,
        bool requiresElevation,
        HashSet<string> fixedDrives,
        IReadOnlyCollection<string> exclusions,
        List<RegistryFinding> findings,
        CancellationToken ct)
    {
        try
        {
            using var key = root.OpenSubKey(subKey, false);
            if (key is null) return;

            foreach (var child in key.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                var fullKey = $"{hive}\\{subKey}\\{child}";
                if (_guard.IsRegistryPathProtected(fullKey, exclusions))
                    continue;

                // Never flag MSI product GUID entries or system components
                if (child.StartsWith('{') && child.EndsWith('}'))
                    continue;

                try
                {
                    using var appKey = key.OpenSubKey(child, false);
                    if (appKey is null) continue;
                    if (Convert.ToInt32(appKey.GetValue("SystemComponent") ?? 0) == 1)
                        continue;

                    var uninstall = appKey.GetValue("UninstallString")?.ToString() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(uninstall) ||
                        uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var exePath = StartupService.ExtractExecutablePath(uninstall);
                    if (!IsVerifiableMissingLocalPath(exePath, fixedDrives))
                        continue;

                    var installLoc = appKey.GetValue("InstallLocation")?.ToString();
                    if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(Environment.ExpandEnvironmentVariables(installLoc)))
                        continue;

                    findings.Add(new RegistryFinding
                    {
                        Kind = RegistryIssueKind.OrphanedUninstaller,
                        Hive = hive,
                        SubKeyPath = $"{subKey}\\{child}",
                        ValueName = null,
                        CurrentData = uninstall,
                        Reason = $"Uninstaller executable no longer exists: {exePath}",
                        Risk = RiskLevel.Review,
                        RequiresElevation = requiresElevation,
                        IsSelected = false
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    private void ScanAppPaths(
        RegistryKey root,
        string hive,
        string subKey,
        bool requiresElevation,
        HashSet<string> fixedDrives,
        IReadOnlyCollection<string> exclusions,
        List<RegistryFinding> findings,
        CancellationToken ct)
    {
        try
        {
            using var key = root.OpenSubKey(subKey, false);
            if (key is null) return;

            foreach (var child in key.GetSubKeyNames())
            {
                ct.ThrowIfCancellationRequested();
                var fullKey = $"{hive}\\{subKey}\\{child}";
                if (_guard.IsRegistryPathProtected(fullKey, exclusions))
                    continue;

                try
                {
                    using var appKey = key.OpenSubKey(child, false);
                    var raw = appKey?.GetValue(null)?.ToString();
                    if (string.IsNullOrWhiteSpace(raw)) continue;

                    var target = StartupService.ExtractExecutablePath(raw);
                    if (!IsVerifiableMissingLocalPath(target, fixedDrives))
                        continue;

                    findings.Add(new RegistryFinding
                    {
                        Kind = RegistryIssueKind.InvalidAppPath,
                        Hive = hive,
                        SubKeyPath = $"{subKey}\\{child}",
                        ValueName = null,
                        CurrentData = raw,
                        Reason = $"Registered App Path target is missing: {target}",
                        Risk = RiskLevel.Safe,
                        RequiresElevation = requiresElevation,
                        IsSelected = false
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    private void ScanSharedDlls(
        HashSet<string> fixedDrives,
        IReadOnlyCollection<string> exclusions,
        List<RegistryFinding> findings,
        CancellationToken ct)
    {
        const string subKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs";
        if (_guard.IsRegistryPathProtected($"HKLM\\{subKey}", exclusions))
            return;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(subKey, false);
            if (key is null) return;

            foreach (var valueName in key.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (!IsVerifiableMissingLocalPath(valueName, fixedDrives))
                    continue;

                findings.Add(new RegistryFinding
                {
                    Kind = RegistryIssueKind.MissingSharedDll,
                    Hive = "HKLM",
                    SubKeyPath = subKey,
                    ValueName = valueName,
                    CurrentData = key.GetValue(valueName)?.ToString() ?? "1",
                    Reason = $"Referenced shared file does not exist on disk: {valueName}",
                    Risk = RiskLevel.Safe,
                    RequiresElevation = true,
                    IsSelected = false
                });
            }
        }
        catch { }
    }

    private void ScanRunReferences(
        RegistryKey root,
        string hive,
        string subKey,
        bool requiresElevation,
        HashSet<string> fixedDrives,
        IReadOnlyCollection<string> exclusions,
        List<RegistryFinding> findings,
        CancellationToken ct)
    {
        if (_guard.IsRegistryPathProtected($"{hive}\\{subKey}", exclusions))
            return;

        try
        {
            using var key = root.OpenSubKey(subKey, false);
            if (key is null) return;

            foreach (var valueName in key.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(valueName)) continue;

                var cmd = key.GetValue(valueName)?.ToString() ?? string.Empty;
                var exe = StartupService.ExtractExecutablePath(cmd);
                if (!IsVerifiableMissingLocalPath(exe, fixedDrives))
                    continue;

                findings.Add(new RegistryFinding
                {
                    Kind = RegistryIssueKind.BrokenStartupReference,
                    Hive = hive,
                    SubKeyPath = subKey,
                    ValueName = valueName,
                    CurrentData = cmd,
                    Reason = $"Startup target executable is missing: {exe}",
                    Risk = RiskLevel.Safe,
                    RequiresElevation = requiresElevation,
                    IsSelected = false
                });
            }
        }
        catch { }
    }

    private void ScanMuiCache(
        HashSet<string> fixedDrives,
        IReadOnlyCollection<string> exclusions,
        List<RegistryFinding> findings,
        CancellationToken ct)
    {
        const string subKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache";
        if (_guard.IsRegistryPathProtected($"HKCU\\{subKey}", exclusions))
            return;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey, false);
            if (key is null) return;

            foreach (var valueName in key.GetValueNames())
            {
                ct.ThrowIfCancellationRequested();
                if (valueName.Equals("LangID", StringComparison.OrdinalIgnoreCase))
                    continue;

                var cleanPath = valueName;
                var suffixIdx = cleanPath.IndexOf(".FriendlyAppName", StringComparison.OrdinalIgnoreCase);
                if (suffixIdx < 0)
                    suffixIdx = cleanPath.IndexOf(".ApplicationCompany", StringComparison.OrdinalIgnoreCase);
                if (suffixIdx > 0)
                    cleanPath = cleanPath[..suffixIdx];

                if (!IsVerifiableMissingLocalPath(cleanPath, fixedDrives))
                    continue;

                findings.Add(new RegistryFinding
                {
                    Kind = RegistryIssueKind.DeadMuiCache,
                    Hive = "HKCU",
                    SubKeyPath = subKey,
                    ValueName = valueName,
                    CurrentData = key.GetValue(valueName)?.ToString() ?? string.Empty,
                    Reason = $"Cached application description for missing executable: {cleanPath}",
                    Risk = RiskLevel.Safe,
                    RequiresElevation = false,
                    IsSelected = false
                });
            }
        }
        catch { }
    }

    private static bool IsVerifiableMissingLocalPath(string rawPath, HashSet<string> fixedDrives)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return false;

        var expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(expanded))
            return false;

        var root = Path.GetPathRoot(expanded);
        if (string.IsNullOrEmpty(root) || !fixedDrives.Contains(root))
            return false;

        // Avoid flagging Windows System32 files due to 32/64-bit WoW64 redirection nuances
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(winDir) &&
            expanded.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
            return false;

        return !File.Exists(expanded) && !Directory.Exists(expanded);
    }
}
