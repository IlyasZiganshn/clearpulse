using System.Diagnostics;
using System.Management;
using System.Text;
using System.Text.Json;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.Infrastructure.Services;

public sealed class BackupService : IBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _manifestPath;
    private readonly IOperationHistoryService? _history;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string BackupsDirectory { get; }

    public BackupService(IOperationHistoryService? history = null)
    {
        _history = history;
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var baseDir = Path.Combine(localAppData, "ClearPulse");
        BackupsDirectory = Path.Combine(baseDir, "Backups");
        Directory.CreateDirectory(BackupsDirectory);
        _manifestPath = Path.Combine(BackupsDirectory, "backups.json");
    }

    public async Task<BackupEntry> CreateRegistryBackupAsync(IReadOnlyList<RegistryFinding> findings, CancellationToken ct = default)
    {
        if (findings.Count == 0)
            throw new InvalidOperationException("Cannot create an empty registry backup.");

        var id = Guid.NewGuid().ToString("N")[..12];
        var timestamp = DateTime.UtcNow;
        var fileName = $"reg-backup-{timestamp:yyyyMMdd-HHmmss}-{id}.reg";
        var fullPath = Path.Combine(BackupsDirectory, fileName);

        var sb = new StringBuilder();
        sb.AppendLine("Windows Registry Editor Version 5.00");
        sb.AppendLine($"; ClearPulse Registry Backup created at {timestamp:O}");
        sb.AppendLine();

        var exportedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exportedCount = 0;
        foreach (var finding in findings)
        {
            ct.ThrowIfCancellationRequested();
            var keyPath = ExpandHiveName(finding.FullKeyPath);
            if (!exportedKeys.Add(keyPath))
                continue;

            if (ExportKeyToRegFormat(finding.Hive, finding.SubKeyPath, keyPath, sb))
                exportedCount++;
        }

        if (exportedCount == 0)
            throw new InvalidOperationException("None of the targeted registry keys could be read for backup.");

        await File.WriteAllTextAsync(fullPath, sb.ToString(), new UnicodeEncoding(false, true), ct);

        // Mandatory verification of backup on disk before allowing any modification
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length < 40)
            throw new IOException("Registry backup file verification failed.");

        var header = await File.ReadAllTextAsync(fullPath, ct);
        if (!header.StartsWith("Windows Registry Editor Version 5.00", StringComparison.Ordinal))
            throw new IOException("Registry backup header verification failed.");

        var entry = new BackupEntry(
            id,
            timestamp,
            "Registry",
            $"Registry Backup ({exportedKeys.Count} keys)",
            fullPath,
            info.Length,
            IsVerified: true,
            IsRestored: false);

        await SaveManifestEntryAsync(entry, ct);
        return entry;
    }

    public async Task<bool> RestoreRegistryBackupAsync(string backupFilePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(backupFilePath) || !File.Exists(backupFilePath))
            return false;

        try
        {
            var header = await File.ReadAllTextAsync(backupFilePath, ct);
            if (!header.StartsWith("Windows Registry Editor Version 5.00", StringComparison.Ordinal))
                return false;
        }
        catch
        {
            return false;
        }

        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "reg.exe"),
            Arguments = $"import \"{backupFilePath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var proc = Process.Start(psi);
        if (proc is null)
            return false;

        await proc.WaitForExitAsync(ct);
        var ok = proc.ExitCode == 0;

        if (ok)
        {
            await _gate.WaitAsync(ct);
            try
            {
                var list = await ReadManifestAsync(ct);
                var updated = list.Select(b =>
                    string.Equals(b.FilePath, backupFilePath, StringComparison.OrdinalIgnoreCase)
                        ? b with { IsRestored = true }
                        : b).ToList();
                await WriteManifestAsync(updated, ct);
            }
            finally
            {
                _gate.Release();
            }
        }

        return ok;
    }

    public async Task<IReadOnlyList<BackupEntry>> GetBackupsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = await ReadManifestAsync(ct);
            return list.OrderByDescending(b => b.CreatedAtUtc).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteBackupAsync(string id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = await ReadManifestAsync(ct);
            var target = list.FirstOrDefault(x => x.Id == id);
            if (target is not null && File.Exists(target.FilePath))
                File.Delete(target.FilePath);

            list.RemoveAll(x => x.Id == id);
            await WriteManifestAsync(list, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<IReadOnlyList<RestorePointInfo>> GetRestorePointsAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<RestorePointInfo>>(() =>
        {
            var result = new List<RestorePointInfo>();
            try
            {
                using var searcher = new ManagementObjectSearcher(@"root\default", "SELECT SequenceNumber, Description, CreationTime, RestorePointType FROM SystemRestore");
                foreach (ManagementObject obj in searcher.Get())
                {
                    ct.ThrowIfCancellationRequested();
                    var seq = Convert.ToUInt32(obj["SequenceNumber"] ?? 0);
                    var desc = obj["Description"]?.ToString() ?? string.Empty;
                    var rawTime = obj["CreationTime"]?.ToString();
                    var created = DateTime.UtcNow;
                    if (!string.IsNullOrEmpty(rawTime))
                    {
                        try { created = ManagementDateTimeConverter.ToDateTime(rawTime).ToUniversalTime(); } catch { }
                    }
                    var typeCode = Convert.ToInt32(obj["RestorePointType"] ?? 0);
                    var typeName = typeCode switch
                    {
                        0 => "Application Install",
                        1 => "Application Uninstall",
                        10 => "Device Driver Install",
                        12 => "Modify Settings",
                        _ => "Manual / System"
                    };
                    result.Add(new RestorePointInfo(seq, desc, created, typeName));
                }
            }
            catch
            {
                // SystemRestore WMI may be unavailable on some Windows configurations or without elevation.
            }

            return result.OrderByDescending(x => x.CreatedAtUtc).ToList();
        }, ct);
    }

    public async Task<(bool Success, string Message)> CreateSystemRestorePointAsync(string description, CancellationToken ct = default)
    {
        var cleanDesc = string.IsNullOrWhiteSpace(description)
            ? "ClearPulse Restore Point"
            : description.Trim();
        if (cleanDesc.Length > 250)
            cleanDesc = cleanDesc[..250];

        var beforePoints = await GetRestorePointsAsync(ct);
        var beforeMaxSeq = beforePoints.Count > 0 ? beforePoints.Max(p => p.SequenceNumber) : 0u;

        var outcome = await Task.Run(() =>
        {
            try
            {
                using var restoreClass = new ManagementClass(@"\\.\root\default", "SystemRestore", new ObjectGetOptions());
                using var inParams = restoreClass.GetMethodParameters("CreateRestorePoint");
                inParams["Description"] = cleanDesc;
                inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                inParams["EventType"] = 100; // BEGIN_SYSTEM_CHANGE

                using var outParams = restoreClass.InvokeMethod("CreateRestorePoint", inParams, null);
                var returnVal = Convert.ToUInt32(outParams?["ReturnValue"] ?? 1);
                if (returnVal == 0)
                    return (true, "OK");

                var detail = returnVal switch
                {
                    5 => "Access denied (code 5). Run ClearPulse as Administrator.",
                    1058 => "System Protection or Volume Shadow Copy service is disabled (code 1058).",
                    1260 => "Blocked by Windows Group Policy (code 1260).",
                    _ => $"Windows returned code {returnVal}. Ensure System Protection is enabled on the system drive and ClearPulse is running as Administrator."
                };
                return (false, detail);
            }
            catch (ManagementException mex)
            {
                if (mex.ErrorCode == ManagementStatus.NotFound)
                    return (false, "Windows System Restore is not available on this edition or configuration (WMI SystemRestore NotFound).");
                return (false, $"WMI SystemRestore error ({mex.ErrorCode}): {mex.Message}");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }, ct);

        if (outcome.Item1)
        {
            var afterPoints = await GetRestorePointsAsync(ct);
            var newest = afterPoints.OrderByDescending(p => p.SequenceNumber).FirstOrDefault();
            if (newest is not null && newest.SequenceNumber > beforeMaxSeq)
            {
                outcome = (true, $"System Restore Point #{newest.SequenceNumber} created.");
            }
            else
            {
                outcome = (false, "Windows skipped creating a new Restore Point (24-hour System Restore cooldown active or System Protection disabled on C:).");
            }
        }

        if (_history is not null)
        {
            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Backup & Restore",
                "Create Restore Point",
                $"{cleanDesc}: {outcome.Item2}",
                0,
                outcome.Item1), CancellationToken.None);
        }

        return outcome;
    }

    private async Task SaveManifestEntryAsync(BackupEntry entry, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = await ReadManifestAsync(ct);
            list.Insert(0, entry);
            await WriteManifestAsync(list, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<BackupEntry>> ReadManifestAsync(CancellationToken ct)
    {
        if (!File.Exists(_manifestPath))
            return [];

        try
        {
            await using var fs = File.OpenRead(_manifestPath);
            return await JsonSerializer.DeserializeAsync<List<BackupEntry>>(fs, JsonOptions, ct) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private async Task WriteManifestAsync(List<BackupEntry> list, CancellationToken ct)
    {
        await using var fs = File.Create(_manifestPath);
        await JsonSerializer.SerializeAsync(fs, list, JsonOptions, ct);
    }

    private static string ExpandHiveName(string fullPath)
    {
        if (fullPath.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_CURRENT_USER\\" + fullPath[5..];
        if (fullPath.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase))
            return "HKEY_LOCAL_MACHINE\\" + fullPath[5..];
        return fullPath;
    }

    private static bool ExportKeyToRegFormat(string hiveName, string subKeyPath, string expandedKeyPath, StringBuilder sb)
    {
        var baseKey = hiveName.StartsWith("HKCU", StringComparison.OrdinalIgnoreCase) || hiveName.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)
            ? Registry.CurrentUser
            : Registry.LocalMachine;

        using var key = baseKey.OpenSubKey(subKeyPath, writable: false);
        if (key is null)
            return false;

        WriteSubtree(key, expandedKeyPath, sb);
        return true;
    }

    private static void WriteSubtree(RegistryKey key, string expandedKeyPath, StringBuilder sb)
    {
        sb.AppendLine($"[{expandedKeyPath}]");
        foreach (var valueName in key.GetValueNames())
        {
            var rawVal = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (rawVal is null) continue;
            var kind = key.GetValueKind(valueName);
            var formattedName = string.IsNullOrEmpty(valueName) ? "@" : $"\"{EscapeRegString(valueName)}\"";
            sb.AppendLine($"{formattedName}={FormatRegValue(kind, rawVal)}");
        }
        sb.AppendLine();

        foreach (var childName in key.GetSubKeyNames())
        {
            try
            {
                using var child = key.OpenSubKey(childName, writable: false);
                if (child is not null)
                    WriteSubtree(child, $"{expandedKeyPath}\\{childName}", sb);
            }
            catch
            {
                // Skip inaccessible subkeys
            }
        }
    }

    private static string FormatRegValue(RegistryValueKind kind, object value) => kind switch
    {
        RegistryValueKind.String => $"\"{EscapeRegString(value.ToString() ?? string.Empty)}\"",
        RegistryValueKind.DWord => $"dword:{unchecked((uint)Convert.ToInt32(value)):x8}",
        RegistryValueKind.QWord => $"hex(b):{FormatBytesHex(BitConverter.GetBytes(unchecked((ulong)Convert.ToInt64(value))))}",
        RegistryValueKind.ExpandString => $"hex(2):{FormatBytesHex(Encoding.Unicode.GetBytes((value.ToString() ?? string.Empty) + '\0'))}",
        RegistryValueKind.MultiString when value is string[] arr =>
            $"hex(7):{FormatBytesHex(Encoding.Unicode.GetBytes(string.Join('\0', arr) + "\0\0"))}",
        RegistryValueKind.Binary when value is byte[] bytes => $"hex:{FormatBytesHex(bytes)}",
        _ => $"\"{EscapeRegString(value.ToString() ?? string.Empty)}\""
    };

    private static string FormatBytesHex(byte[] bytes) =>
        string.Join(',', bytes.Select(b => b.ToString("x2")));

    private static string EscapeRegString(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
