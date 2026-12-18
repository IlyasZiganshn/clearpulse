using System.ComponentModel;
using ClearPulse.Core.Models;

namespace ClearPulse.Core.Interfaces;

public interface ILocalizationService : INotifyPropertyChanged
{
    string CurrentLanguageCode { get; }
    string this[string key] { get; }
    string Format(string key, params object[] args);
    void SetLanguage(string languageCode);
    IReadOnlyDictionary<string, string> GetAllStrings(string languageCode);
}

public interface IThemeService
{
    AppThemeMode CurrentThemeMode { get; }
    bool IsDarkEffective { get; }
    void ApplyTheme(AppThemeMode mode);
    event EventHandler? ThemeChanged;
}

public interface ISettingsService
{
    AppSettings Current { get; }
    Task LoadAsync(CancellationToken ct = default);
    Task SaveAsync(CancellationToken ct = default);
}

public interface IOperationHistoryService
{
    Task<IReadOnlyList<OperationLogEntry>> GetRecentAsync(int maxCount = 100, CancellationToken ct = default);
    Task RecordAsync(OperationLogEntry entry, CancellationToken ct = default);
    Task ClearHistoryAsync(CancellationToken ct = default);
    string LogsDirectory { get; }
}

public interface IBackupService
{
    string BackupsDirectory { get; }
    Task<BackupEntry> CreateRegistryBackupAsync(IReadOnlyList<RegistryFinding> findings, CancellationToken ct = default);
    Task<bool> RestoreRegistryBackupAsync(string backupFilePath, CancellationToken ct = default);
    Task<IReadOnlyList<BackupEntry>> GetBackupsAsync(CancellationToken ct = default);
    Task DeleteBackupAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<RestorePointInfo>> GetRestorePointsAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> CreateSystemRestorePointAsync(string description, CancellationToken ct = default);
}

public interface IElevationService
{
    bool IsElevated { get; }
    bool RestartElevated();
}

public interface IFileOperationService
{
    bool MoveToRecycleBin(string path, out string? error);
    // One result per path in input order. A null entry indicates success.
    IReadOnlyList<string?> MoveFilesToRecycleBin(IReadOnlyList<string> paths);
    bool DeletePermanent(string path, out string? error);
}

public interface ISystemInfoService
{
    Task<SystemInfoSnapshot> GetSnapshotAsync(CancellationToken ct = default);
    Task<double> SampleCpuUsagePercentAsync(CancellationToken ct = default);
}

public interface ICleanupService
{
    Task<CleanupAnalysisResult> AnalyzeAsync(
        IReadOnlyCollection<string> selectedCategoryIds,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    Task<CleanupExecutionResult> ExecuteCleanupAsync(
        IReadOnlyList<CleanupFileEntry> files,
        CleanupDeletionMode mode,
        IProgress<(int Done, int Total, string CurrentPath)>? progress = null,
        CancellationToken ct = default);

    IReadOnlyList<CleanupCategoryItem> GetDefaultCategories();
    Task<long> EmptyRecycleBinAsync(CancellationToken ct = default);
}

public interface IHealthCheckService
{
    Task<HealthCheckReport> RunScanAsync(IProgress<(int Step, int TotalSteps, string Status)>? progress = null, CancellationToken ct = default);
}

public interface IRegistryAuditService
{
    Task<IReadOnlyList<RegistryFinding>> ScanAsync(
        IReadOnlyCollection<RegistryIssueKind> kinds,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    Task<RegistryCleanupResult> ApplyFixesWithBackupAsync(
        IReadOnlyList<RegistryFinding> findings,
        bool alsoCreateRestorePoint,
        CancellationToken ct = default);
}

public interface IUninstallerService
{
    Task<IReadOnlyList<InstalledApplication>> GetInstalledApplicationsAsync(bool includeSystemComponents = false, CancellationToken ct = default);
    Task<(bool Launched, int? ExitCode, string Message)> LaunchUninstallerAsync(InstalledApplication app, CancellationToken ct = default);
    Task<IReadOnlyList<LeftoverItem>> ScanLeftoversAsync(InstalledApplication app, CancellationToken ct = default);
}

public interface IStartupService
{
    Task<IReadOnlyList<StartupEntry>> GetStartupEntriesAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> SetEnabledAsync(StartupEntry entry, bool enable, CancellationToken ct = default);
    Task<(bool Success, string Message)> RestoreOriginalAsync(StartupEntry entry, CancellationToken ct = default);
}

public interface IDiskAnalyzerService
{
    Task<DiskAnalysisResult> AnalyzeAsync(
        string rootPath,
        IProgress<(int FilesScanned, string CurrentFolder)>? progress = null,
        CancellationToken ct = default);
}

public interface IDuplicateFinderService
{
    Task<DuplicateScanResult> ScanAsync(
        IReadOnlyList<string> folders,
        long minSizeBytes,
        bool ignoreEmptyFiles,
        IReadOnlyCollection<string>? extensionsFilter = null,
        IProgress<(int FilesHashed, int TotalCandidates, string CurrentFile)>? progress = null,
        CancellationToken ct = default);
}

public interface IMaintenanceService
{
    Task<IReadOnlyList<MaintenanceTaskInfo>> GetTasksAsync(CancellationToken ct = default);
    Task<MaintenanceTaskResult> RunTaskAsync(string taskId, IProgress<string>? outputLine = null, CancellationToken ct = default);
    Task<bool> IsStorageSenseEnabledAsync(CancellationToken ct = default);
}

public interface IPerformanceService
{
    Task<IReadOnlyList<ProcessResourceInfo>> GetTopProcessesAsync(int count = 20, CancellationToken ct = default);
    Task<(bool Success, string Message)> TryEndProcessAsync(ProcessResourceInfo process, CancellationToken ct = default);
    Task<IReadOnlyList<PerformanceTweakItem>> GetTweaksAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> ApplyTweakAsync(PerformanceTweakItem tweak, bool enable, CancellationToken ct = default);
    Task ResetAllToDefaultsAsync(CancellationToken ct = default);
}

public interface IPrivacyService
{
    Task<IReadOnlyList<PrivacySettingItem>> GetWindowsPrivacySettingsAsync(CancellationToken ct = default);
    Task<(bool Success, string Message)> SetPrivacySettingAsync(PrivacySettingItem setting, bool protect, CancellationToken ct = default);
    Task<IReadOnlyList<BrowserPrivacySummary>> GetBrowserPrivacySummariesAsync(CancellationToken ct = default);
}
