using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

/// <summary>One cleanup area shown on the Quick Clean screen, with a keep/clean toggle.</summary>
public sealed partial class QuickCleanCategoryViewModel : ObservableObject
{
    public CleanupCategoryItem Model { get; }

    [ObservableProperty] private bool _isIncluded;
    [ObservableProperty] private int _fileCount;
    [ObservableProperty] private long _totalBytes;
    [ObservableProperty] private string _sizeText = "0 B";

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _description;
    public string IconPath { get; }

    /// <summary>Windows system areas — the ones worth a restore point before cleaning.</summary>
    public bool IsSystemCategory { get; }

    public bool NeedsReview => Model.Risk != RiskLevel.Safe || Model.ContainsPersonalData;

    public QuickCleanCategoryViewModel(CleanupCategoryItem model, string title, string description, string sizeText)
    {
        Model = model;
        _title = title;
        _description = description;
        SizeText = sizeText;
        IconPath = IconFor(model.Id);
        IsSystemCategory = string.Equals(model.GroupKey, "Windows", StringComparison.Ordinal);
        _isIncluded = model.DefaultSelected;
        _fileCount = model.FileCount;
        _totalBytes = model.TotalBytes;
    }

    private static string IconFor(string categoryId) => categoryId switch
    {
        "win_temp" => "M3,5 H8 L10,7 H21 V19 H3 Z",
        "explorer_cache" => "M3,4 H11 V19 H3 Z M13,4 H21 V10 H13 Z M13,12 H21 V19 H13 Z",
        "crash_dumps" => "M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M11,7 H13 V13 H11 Z M11,15 H13 V17 H11 Z",
        "user_logs" => "M5,3 H15 L19,7 V21 H5 Z M7,11 H17 V12.6 H7 Z M7,15 H17 V16.6 H7 Z",
        "recycle_bin" => "M6,7 H18 L17,21 H7 Z M9,3 H15 L16,5 H8 Z",
        _ => "M12,2 A10,10 0 1,0 12,22 A10,10 0 1,0 12,2 Z M2,11 H22 V13 H2 Z M12,2 C9,5 9,19 12,22 C15,19 15,5 12,2 Z"
    };
}

public sealed partial class QuickCleanViewModel : ObservableObject, IActivatableViewModel
{
    private readonly ICleanupService _cleanup;
    private readonly IBackupService _backup;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private readonly INavigationService _nav;
    private CancellationTokenSource? _cts;

    [ObservableProperty] private bool _isIdle = true;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private bool _isCleaning;
    [ObservableProperty] private bool _canStopCleanup;
    [ObservableProperty] private double _cleanupPercent;
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private bool _isCompleted;
    [ObservableProperty] private bool _hasSystemSelection;
    [ObservableProperty] private bool _createRestorePoint = true;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string _reclaimableText = "0 B";
    [ObservableProperty] private string _selectionSummary = string.Empty;
    [ObservableProperty] private string _cleanButtonText = string.Empty;
    [ObservableProperty] private string _completionBody = string.Empty;
    [ObservableProperty] private string _completionDetail = string.Empty;
    [ObservableProperty] private string _scanningCategory = string.Empty;

    public ObservableCollection<QuickCleanCategoryViewModel> Categories { get; } = [];

    public bool IsBusy => IsScanning || IsCleaning;

    public QuickCleanViewModel(
        ICleanupService cleanup,
        IBackupService backup,
        ISettingsService settings,
        ILocalizationService loc,
        IDialogService dialog,
        INavigationService nav)
    {
        _cleanup = cleanup;
        _backup = backup;
        _settings = settings;
        _loc = loc;
        _dialog = dialog;
        _nav = nav;

        foreach (var category in _cleanup.GetDefaultCategories())
        {
            var vm = new QuickCleanCategoryViewModel(
                category,
                _loc[category.TitleKey],
                _loc[category.DescriptionKey],
                ByteSizeFormatter.Format(0, _loc.CurrentLanguageCode));
            vm.PropertyChanged += OnCategoryChanged;
            Categories.Add(vm);
        }

        _loc.PropertyChanged += (_, _) =>
        {
            foreach (var c in Categories)
            {
                c.Title = _loc[c.Model.TitleKey];
                c.Description = _loc[c.Model.DescriptionKey];
                c.SizeText = ByteSizeFormatter.Format(c.TotalBytes, _loc.CurrentLanguageCode);
            }
            RefreshSelection();
        };

        RefreshSelection();
    }

    public Task OnActivatedAsync() => Task.CompletedTask;

    private void OnCategoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuickCleanCategoryViewModel.IsIncluded))
            RefreshSelection();
    }

    partial void OnIsScanningChanged(bool value) => OnPropertyChanged(nameof(IsBusy));

    partial void OnIsCleaningChanged(bool value) => OnPropertyChanged(nameof(IsBusy));

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsBusy) return;
        await ScanCoreAsync();
    }

    private async Task ScanCoreAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsIdle = false;
        IsScanning = true;
        IsCompleted = false;
        HasResults = false;
        StatusMessage = string.Empty;
        ScanningCategory = _loc["Common.Working"];

        try
        {
            var ids = Categories.Select(c => c.Model.Id).ToList();
            var progress = new Progress<string>(id =>
            {
                var node = Categories.FirstOrDefault(c => c.Model.Id == id);
                ScanningCategory = node is null
                    ? _loc["Common.Working"]
                    : _loc.Format("QuickClean.ScanningCategory", node.Title);
            });

            var result = await _cleanup.AnalyzeAsync(ids, progress, _cts.Token);

            foreach (var node in Categories)
            {
                var updated = result.Categories.FirstOrDefault(c => c.Id == node.Model.Id);
                node.Model.Files.Clear();
                if (updated is not null)
                {
                    node.Model.Files.AddRange(updated.Files);
                    node.FileCount = updated.FileCount;
                    node.TotalBytes = updated.TotalBytes;
                }
                else
                {
                    node.FileCount = 0;
                    node.TotalBytes = 0;
                }

                node.SizeText = ByteSizeFormatter.Format(node.TotalBytes, _loc.CurrentLanguageCode);
                node.IsIncluded = node.Model.DefaultSelected && node.FileCount > 0;
            }

            HasResults = true;
            RefreshSelection();

            if (result.TotalFiles == 0)
                StatusMessage = _loc["QuickClean.NothingFound"];
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["QuickClean.Title"], ex.Message);
        }
        finally
        {
            IsScanning = false;
            IsIdle = !HasResults && !IsCompleted;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        CanStopCleanup = false;
        _cts?.Cancel();
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var node in Categories.Where(c => c.FileCount > 0 && c.Model.Id != "recycle_bin"))
            node.IsIncluded = true;
    }

    [RelayCommand]
    private void ClearAll()
    {
        foreach (var node in Categories)
            node.IsIncluded = false;
    }

    [RelayCommand]
    private void ReviewDetails() => _nav.NavigateTo(NavigationSection.CustomCleanup);

    [RelayCommand]
    private async Task RunCleanAsync()
    {
        try
        {
            await RunCleanCoreAsync();
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["QuickClean.Title"], ex.Message);
        }
        finally
        {
            IsCleaning = false;
            IsIdle = !HasResults && !IsCompleted;
        }
    }

    private async Task RunCleanCoreAsync()
    {
        if (IsBusy) return;

        var included = Categories.Where(c => c.IsIncluded).ToList();
        var files = included.SelectMany(c => c.Model.Files).Where(f => f.IsSelected).ToList();
        if (files.Count == 0)
        {
            _dialog.ShowInfo(_loc["QuickClean.Title"], _loc["QuickClean.NoSelection"]);
            return;
        }

        var totalBytes = files.Sum(f => f.SizeBytes);
        var emptyBin = included.Any(c => c.Model.Id == "recycle_bin");
        if (emptyBin && files.Count > 1)
        {
            _dialog.ShowInfo(_loc["QuickClean.Title"], _loc["Cleanup.BinSeparate"]);
            return;
        }

        var permanent = emptyBin || _settings.Current.DefaultDeletionMode == CleanupDeletionMode.Permanent;
        var touchesSystem = included.Any(c => c.IsSystemCategory && c.FileCount > 0);

        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["QuickClean.ConfirmTitle"],
            _loc.Format(permanent ? "QuickClean.ConfirmMsg" : "QuickClean.RecycleConfirm",
                files.Count, ByteSizeFormatter.Format(totalBytes, _loc.CurrentLanguageCode)),
            permanent ? _loc["Cleanup.Mode.Permanent"] : _loc["Disk.SendToRecycle"],
            touchesSystem && !permanent ? RiskLevel.Review : (permanent ? RiskLevel.Advanced : RiskLevel.Safe),
            files.Take(30).Select(f => f.FullPath).ToList(),
            emptyBin ? _loc["Cleanup.BinWarning"] : _loc["QuickClean.ConfirmNote"],
            IsDestructive: permanent));

        if (!confirmed) return;

        _cts = new CancellationTokenSource();
        CleanupPercent = 0;
        IsCleaning = true;
        IsCompleted = false;
        StatusMessage = string.Empty;

        try
        {
            var restorePointNote = string.Empty;
            if (CreateRestorePoint && touchesSystem)
            {
                StatusMessage = _loc["QuickClean.RestorePointCreating"];
                var rp = await _backup.CreateSystemRestorePointAsync(_loc["QuickClean.RestorePointDescription"], _cts.Token);
                StatusMessage = string.Empty;

                if (rp.Success)
                {
                    restorePointNote = _loc["QuickClean.RestorePointCreated"];
                }
                else
                {
                    var proceed = _dialog.Confirm(new ConfirmationRequest(
                        _loc["QuickClean.RestorePointFailed"],
                        rp.Message,
                        _loc["QuickClean.RestorePointSkipPrompt"],
                        RiskLevel.Advanced,
                        [],
                        null,
                        IsDestructive: true));

                    if (!proceed)
                    {
                        StatusMessage = _loc["Common.Cancel"];
                        return;
                    }

                    restorePointNote = _loc["QuickClean.RestorePointFailed"];
                }
            }

            var mode = permanent ? CleanupDeletionMode.Permanent : CleanupDeletionMode.RecycleBin;
            CanStopCleanup = !emptyBin;
            var timer = Stopwatch.StartNew();
            var progress = new Progress<(int Done, int Total, string CurrentPath)>(p =>
            {
                if (!IsCleaning || _cts.IsCancellationRequested) return;
                CleanupPercent = 100.0 * p.Done / p.Total;
                if (emptyBin)
                {
                    StatusMessage = _loc["Common.Working"];
                    return;
                }
                var seconds = timer.Elapsed.TotalSeconds;
                var speed = seconds >= 1 && p.Done > 0
                    ? " · " + _loc.Format("QuickClean.Rate", Math.Round(p.Done / seconds, 1))
                    : string.Empty;
                StatusMessage = $"{p.Done:N0} / {p.Total:N0} ({(int)CleanupPercent}%){speed} · {p.CurrentPath}";
            });

            var result = await _cleanup.ExecuteCleanupAsync(files, mode, progress, _cts.Token);
            CanStopCleanup = false;

            if (result.DeletedCount == 0 && result.FailedCount > 0)
            {
                if (result.Errors.Count > 0)
                    _dialog.ShowError(_loc["QuickClean.Title"], string.Join("\n", result.Errors.Take(10)));
                await ScanCoreAsync();
                return;
            }

            if (result.Errors.Count > 0)
                _dialog.ShowError(_loc["QuickClean.Title"], string.Join("\n", result.Errors.Take(10)));

            CompletionBody = _loc.Format(result.UsedRecycleBin ? "QuickClean.Recycled" : "QuickClean.Completed.Body",
                ByteSizeFormatter.Format(result.FreedBytes, _loc.CurrentLanguageCode),
                result.DeletedCount);

            var details = new List<string>();
            var notCleaned = result.SkippedCount + result.FailedCount;
            if (notCleaned > 0)
                details.Add(_loc.Format("QuickClean.Completed.Failed", notCleaned));
            if (!string.IsNullOrEmpty(restorePointNote))
                details.Add(restorePointNote);
            CompletionDetail = string.Join(" · ", details);

            IsCompleted = true;
            HasResults = false;
            StatusMessage = string.Empty;
        }
        catch (OperationCanceledException)
        {
            HasResults = false;
            StatusMessage = _loc["QuickClean.Stopped"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["QuickClean.Title"], ex.Message);
        }
        finally
        {
            CanStopCleanup = false;
            IsCleaning = false;
            IsIdle = !HasResults && !IsCompleted;
        }
    }

    private void RefreshSelection()
    {
        var included = Categories.Where(c => c.IsIncluded).ToList();
        var files = included.SelectMany(c => c.Model.Files);

        var bytes = files.Sum(f => f.SizeBytes);
        var count = files.Count();

        var totalFound = Categories.Sum(c => c.TotalBytes);

        HasSystemSelection = included.Any(c => c.IsSystemCategory && c.FileCount > 0);

        // The headline mirrors the primary action so the two numbers always agree.
        ReclaimableText = ByteSizeFormatter.Format(bytes, _loc.CurrentLanguageCode);
        SelectionSummary = _loc.Format("QuickClean.SelectionSummary",
            included.Count(c => c.FileCount > 0),
            Categories.Count(c => c.FileCount > 0),
            count,
            ByteSizeFormatter.Format(totalFound, _loc.CurrentLanguageCode));

        CleanButtonText = bytes > 0
            ? _loc.Format("QuickClean.CleanNow", ByteSizeFormatter.Format(bytes, _loc.CurrentLanguageCode))
            : _loc["QuickClean.CleanNowEmpty"];
    }
}
