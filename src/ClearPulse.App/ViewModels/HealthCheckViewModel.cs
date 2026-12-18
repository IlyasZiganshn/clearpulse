using System.Collections.ObjectModel;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class HealthCheckViewModel : ObservableObject
{
    private readonly IHealthCheckService _health;
    private readonly ICleanupService _cleanup;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private CancellationTokenSource? _cts;

    public enum Stage { Ready, Scanning, Review, Completed }

    [ObservableProperty] private Stage _currentStage = Stage.Ready;
    [ObservableProperty] private int _progressPercent;
    [ObservableProperty] private string _progressStatus = string.Empty;
    [ObservableProperty] private string _summaryText = string.Empty;
    [ObservableProperty] private string _completedSummary = string.Empty;
    [ObservableProperty] private HealthPillarResult? _inspectedPillar;

    public ObservableCollection<HealthPillarResult> Pillars { get; } = [];

    public HealthCheckViewModel(
        IHealthCheckService health,
        ICleanupService cleanup,
        ISettingsService settings,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _health = health;
        _cleanup = cleanup;
        _settings = settings;
        _loc = loc;
        _dialog = dialog;
    }

    [RelayCommand]
    private async Task StartScanAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        CurrentStage = Stage.Scanning;
        ProgressPercent = 0;
        InspectedPillar = null;
        Pillars.Clear();

        var progress = new Progress<(int Step, int TotalSteps, string Status)>(p =>
        {
            ProgressPercent = (int)Math.Round((double)p.Step / p.TotalSteps * 100.0);
            ProgressStatus = p.Status;
        });

        try
        {
            var report = await _health.RunScanAsync(progress, _cts.Token);
            foreach (var pillar in report.Pillars)
                Pillars.Add(pillar);

            SummaryText = _loc.Format("Health.ScanSummary",
                ByteSizeFormatter.Format(report.TotalRecoverableBytes, _loc.CurrentLanguageCode),
                report.TotalFindings);
            CurrentStage = Stage.Review;
        }
        catch (OperationCanceledException)
        {
            CurrentStage = Stage.Ready;
        }
        catch (Exception ex)
        {
            CurrentStage = Stage.Ready;
            _dialog.ShowError(_loc["Health.Title"], ex.Message);
        }
    }

    [RelayCommand]
    private void CancelScan() => _cts?.Cancel();

    [RelayCommand]
    private void InspectPillar(HealthPillarResult? pillar) =>
        InspectedPillar = ReferenceEquals(InspectedPillar, pillar) ? null : pillar;

    [RelayCommand]
    private async Task ApplySelectedAsync()
    {
        var filesToClean = Pillars
            .Where(p => p.IsSelected && p.CleanableFiles.Count > 0)
            .SelectMany(p => p.CleanableFiles)
            .ToList();

        if (filesToClean.Count == 0)
        {
            _dialog.ShowInfo(_loc["Health.Title"], _loc["Health.ProtectedNote"]);
            return;
        }

        var totalBytes = filesToClean.Sum(f => f.SizeBytes);
        var mode = _settings.Current.DefaultDeletionMode;
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Cleanup.ConfirmTitle"],
            _loc.Format("Cleanup.ConfirmMsg", filesToClean.Count, ByteSizeFormatter.Format(totalBytes, _loc.CurrentLanguageCode)),
            mode == CleanupDeletionMode.RecycleBin ? _loc["Disk.SendToRecycle"] : _loc["Cleanup.Mode.Permanent"],
            mode == CleanupDeletionMode.Permanent ? RiskLevel.Advanced : RiskLevel.Safe,
            filesToClean.Take(25).Select(f => f.FullPath).ToList(),
            _loc["Health.ProtectedNote"],
            IsDestructive: mode == CleanupDeletionMode.Permanent));

        if (!confirmed) return;

        _cts = new CancellationTokenSource();
        CurrentStage = Stage.Scanning;
        ProgressPercent = 0;

        var progress = new Progress<(int Done, int Total, string CurrentPath)>(p =>
        {
            ProgressPercent = p.Total > 0 ? (int)Math.Round((double)p.Done / p.Total * 100.0) : 100;
            ProgressStatus = p.CurrentPath;
        });

        try
        {
            var result = await _cleanup.ExecuteCleanupAsync(filesToClean, mode, progress, _cts.Token);
            if (result.DeletedCount == 0 && result.FailedCount > 0)
            {
                if (result.Errors.Count > 0)
                    _dialog.ShowError(_loc["Health.Title"], string.Join("\n", result.Errors.Take(10)));
                CurrentStage = Stage.Review;
                return;
            }

            if (result.Errors.Count > 0)
                _dialog.ShowError(_loc["Health.Title"], string.Join("\n", result.Errors.Take(10)));

            CompletedSummary = _loc.Format("Health.CompletedSummary",
                ByteSizeFormatter.Format(result.FreedBytes, _loc.CurrentLanguageCode),
                result.DeletedCount);
            var notCleaned = result.SkippedCount + result.FailedCount;
            if (notCleaned > 0)
                CompletedSummary += $" ({_loc.Format("QuickClean.Completed.Failed", notCleaned)})";

            CurrentStage = Stage.Completed;
        }
        catch (OperationCanceledException)
        {
            CurrentStage = Stage.Review;
        }
        catch (Exception ex)
        {
            CurrentStage = Stage.Review;
            _dialog.ShowError(_loc["Health.Title"], ex.Message);
        }
    }
}
