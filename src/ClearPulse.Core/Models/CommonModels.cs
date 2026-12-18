namespace ClearPulse.Core.Models;

public enum NavigationSection
{
    Dashboard,
    CleanupHub,
    StorageHub,
    SpeedHub,
    HealthCheck,
    CustomCleanup,
    Registry,
    SoftwareUninstaller,
    StartupManager,
    DiskAnalyzer,
    DuplicateFinder,
    SystemInformation,
    SystemMaintenance,
    PerformanceOptimizer,
    Privacy,
    BackupRestore,
    Settings,
    QuickClean
}

public enum RiskLevel
{
    Safe,
    Review,
    Advanced,
    Protected
}

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

public enum CleanupDeletionMode
{
    RecycleBin,
    Permanent
}

public sealed record ConfirmationRequest(
    string Title,
    string Message,
    string ConfirmButtonText,
    RiskLevel Risk,
    IReadOnlyList<string> PreviewItems,
    string? BackupNote = null,
    bool IsDestructive = true);
