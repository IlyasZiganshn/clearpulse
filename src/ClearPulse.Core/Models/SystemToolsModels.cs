using System.ComponentModel;

namespace ClearPulse.Core.Models;

public enum RegistryIssueKind
{
    OrphanedUninstaller,
    InvalidAppPath,
    MissingSharedDll,
    BrokenStartupReference,
    DeadMuiCache
}

public sealed class RegistryFinding : INotifyPropertyChanged
{
    private bool _isSelected;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public RegistryIssueKind Kind { get; init; }
    public string Hive { get; init; } = string.Empty;
    public string SubKeyPath { get; init; } = string.Empty;
    public string? ValueName { get; init; }
    public string CurrentData { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
    public RiskLevel Risk { get; init; } = RiskLevel.Review;
    public bool RequiresElevation { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public string FullKeyPath => $"{Hive}\\{SubKeyPath}";

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed record RegistryCleanupResult(
    string BackupFilePath,
    bool BackupVerified,
    int FixedCount,
    int FailedCount,
    IReadOnlyList<string> Errors);

public enum AppSourceType
{
    Win32,
    Msi,
    StoreMsix
}

public sealed class InstalledApplication
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string InstallDate { get; init; } = string.Empty;
    public long? EstimatedSizeBytes { get; init; }
    public string InstallLocation { get; init; } = string.Empty;
    public string UninstallString { get; init; } = string.Empty;
    public string QuietUninstallString { get; init; } = string.Empty;
    public string ModifyPath { get; init; } = string.Empty;
    public string RegistryKeyPath { get; init; } = string.Empty;
    public string IconPath { get; init; } = string.Empty;
    public AppSourceType SourceType { get; init; }
    public string PackageFullName { get; init; } = string.Empty;
    public bool IsSystemComponent { get; init; }
}

public sealed class LeftoverItem
{
    public string Path { get; init; } = string.Empty;
    public bool IsRegistryKey { get; init; }
    public long SizeBytes { get; init; }
    public bool IsSelected { get; set; }
}

public enum StartupSourceType
{
    RegistryCurrentUser,
    RegistryLocalMachine,
    StartupFolder,
    ScheduledTask
}

public enum StartupImpact
{
    NotMeasured,
    Low,
    Medium,
    High
}

public sealed class StartupEntry
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Publisher { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string LocationLabel { get; init; } = string.Empty;
    public StartupSourceType SourceType { get; init; }
    public StartupImpact Impact { get; init; } = StartupImpact.NotMeasured;
    public bool IsEnabled { get; set; }
    public bool OriginalEnabled { get; init; }
    public bool CanToggle { get; init; } = true;
    public bool RequiresElevation { get; init; }
    public string InternalKeyOrPath { get; init; } = string.Empty;
}
