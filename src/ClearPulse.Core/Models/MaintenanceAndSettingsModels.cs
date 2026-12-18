namespace ClearPulse.Core.Models;

public sealed class MaintenanceTaskInfo
{
    public string Id { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public bool RequiresElevation { get; init; }
    public string StatusText { get; set; } = string.Empty;
    public long? EstimatedReclaimableBytes { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public bool IsSupported { get; init; } = true;
}

public sealed record MaintenanceTaskResult(
    bool Success,
    string Summary,
    string ConsoleOutput,
    long FreedBytes = 0);

public sealed class ProcessResourceInfo
{
    public int ProcessId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public long WorkingSetBytes { get; init; }
    public bool IsProtectedSystemProcess { get; init; }
}

public sealed class PerformanceTweakItem
{
    public string Id { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public bool IsEnabled { get; set; }
    public bool DefaultWindowsValue { get; init; }
    public bool OriginalValue { get; set; }
    public bool RequiresElevation { get; init; }
    public string CurrentStateLabel { get; set; } = string.Empty;
}

public sealed class PrivacySettingItem
{
    public string Id { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public bool IsPrivacyProtected { get; set; }
    public string RegistryPath { get; init; } = string.Empty;
    public string ValueName { get; init; } = string.Empty;
    public int ProtectedValue { get; init; }
    public int DefaultValue { get; init; }
}

public sealed record BrowserPrivacySummary(
    string BrowserName,
    string ProfilePath,
    long CacheBytes,
    long CookiesAndSiteDataBytes,
    long HistoryBytes,
    bool HasCookiesOrLogins);

public sealed record BackupEntry(
    string Id,
    DateTime CreatedAtUtc,
    string Kind, // "Registry", "Setting", "RestorePoint"
    string Title,
    string FilePath,
    long FileSizeBytes,
    bool IsVerified,
    bool IsRestored);

public sealed record RestorePointInfo(
    uint SequenceNumber,
    string Description,
    DateTime CreatedAtUtc,
    string RestorePointType);

public sealed record OperationLogEntry(
    string Id,
    DateTime TimestampUtc,
    string Module,
    string Action,
    string Summary,
    long BytesAffected,
    bool Success,
    string? Details = null);

public sealed class AppSettings
{
    public string LanguageCode { get; set; } = "en-US";
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public CleanupDeletionMode DefaultDeletionMode { get; set; } = CleanupDeletionMode.RecycleBin;
    public int TempFileMinAgeHours { get; set; } = 24;
    public bool LaunchAtStartup { get; set; }
    public bool MinimizeToTrayOnClose { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public bool CompactTableRows { get; set; }
    public bool SkipLockedFilesSilently { get; set; } = true;
    public bool CheckUpdatesManuallyOnly { get; set; } = true;
    public bool AdvancedMode { get; set; }
    public DateTime? LastHealthCheckUtc { get; set; }
    public DateTime? LastCleanupUtc { get; set; }
    public List<string> ExcludedPaths { get; set; } = [];
    public List<string> ExcludedRegistryKeys { get; set; } = [];
    public Dictionary<string, string> OriginalTweaksState { get; set; } = [];
}
