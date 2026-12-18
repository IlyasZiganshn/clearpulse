namespace ClearPulse.Core.Models;

public sealed class CleanupFileEntry : System.ComponentModel.INotifyPropertyChanged
{
    public string FullPath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public string CategoryId { get; init; } = string.Empty;
    private bool _isSelected = true;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new(nameof(IsSelected)));
        }
    }
}

public sealed class CleanupCategoryItem
{
    public string Id { get; init; } = string.Empty;
    public string GroupKey { get; init; } = "Windows"; // "Windows" | "Applications"
    public string TitleKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public RiskLevel Risk { get; init; } = RiskLevel.Safe;
    public bool RequiresElevation { get; init; }
    public bool ContainsPersonalData { get; init; }
    public bool DefaultSelected { get; init; }
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public List<CleanupFileEntry> Files { get; } = [];
}

public sealed record CleanupAnalysisResult(
    IReadOnlyList<CleanupCategoryItem> Categories,
    long TotalBytes,
    int TotalFiles,
    int SkippedInaccessible,
    TimeSpan Duration);

public sealed record CleanupExecutionResult(
    int DeletedCount,
    int FailedCount,
    int SkippedCount,
    long FreedBytes,
    bool UsedRecycleBin,
    IReadOnlyList<string> Errors,
    TimeSpan Duration);

public sealed class HealthPillarResult
{
    public string Id { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string SummaryText { get; set; } = string.Empty;
    public RiskLevel Risk { get; set; } = RiskLevel.Safe;
    public int IssueCount { get; set; }
    public long RecoverableBytes { get; set; }
    public bool IsSelected { get; set; } = true;
    public bool RequiresElevation { get; set; }
    public List<string> DetailLines { get; } = [];
    public List<CleanupFileEntry> CleanableFiles { get; } = [];
}

public sealed record HealthCheckReport(
    DateTime ScannedAtUtc,
    IReadOnlyList<HealthPillarResult> Pillars,
    long TotalRecoverableBytes,
    int TotalFindings,
    int ActiveStartupCount,
    TimeSpan Duration);
