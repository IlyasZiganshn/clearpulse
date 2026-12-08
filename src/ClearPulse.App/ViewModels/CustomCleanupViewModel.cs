using System.Collections.ObjectModel;
using System.IO;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class CleanupCategoryNodeViewModel : ObservableObject
{
    public CleanupCategoryItem Model { get; }
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private int _fileCount;
    [ObservableProperty] private long _totalBytes;

    public CleanupCategoryNodeViewModel(CleanupCategoryItem model)
    {
        Model = model;
        _isChecked = model.DefaultSelected;
    }
}

public sealed partial class CustomCleanupViewModel : ObservableObject
{
    private readonly ICleanupService _cleanup;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private CancellationTokenSource? _cts;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasAnalyzed;
    [ObservableProperty] private int _selectedGroupIndex; // 0 = Windows, 1 = Applications
    [ObservableProperty] private bool _usePermanentDelete;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string _selectionSummary = string.Empty;
    [ObservableProperty] private CleanupCategoryNodeViewModel? _selectedCategory;

    public ObservableCollection<CleanupCategoryNodeViewModel> WindowsCategories { get; } = [];
    public ObservableCollection<CleanupCategoryNodeViewModel> AppCategories { get; } = [];
    public ObservableCollection<CleanupFileEntry> DisplayedFiles { get; } = [];

    public CustomCleanupViewModel(
        ICleanupService cleanup,
        ISettingsService settings,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _cleanup = cleanup;
        _settings = settings;
        _loc = loc;
        _dialog = dialog;

        UsePermanentDelete = _settings.Current.DefaultDeletionMode == CleanupDeletionMode.Permanent;

        foreach (var cat in _cleanup.GetDefaultCategories())
        {
            var vm = new CleanupCategoryNodeViewModel(cat);
            if (cat.GroupKey == "Windows") WindowsCategories.Add(vm);
            else AppCategories.Add(vm);
        }
    }

    partial void OnSelectedCategoryChanged(CleanupCategoryNodeViewModel? value)
    {
        DisplayedFiles.Clear();
        if (value is null) return;
        foreach (var f in value.Model.Files.Take(2000))
            DisplayedFiles.Add(f);
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        HasAnalyzed = false;
        DisplayedFiles.Clear();

        var allNodes = WindowsCategories.Concat(AppCategories).ToList();
        var ids = allNodes.Where(n => n.IsChecked).Select(n => n.Model.Id).ToList();
        if (ids.Count == 0)
        {
            IsBusy = false;
            StatusMessage = _loc["Cleanup.EmptyPrompt"];
            return;
        }

        try
        {
            var progress = new Progress<string>(catId => StatusMessage = $"{_loc["Common.Working"]} ({catId})");
            var res = await _cleanup.AnalyzeAsync(ids, progress, _cts.Token);

            foreach (var node in allNodes)
            {
                var updated = res.Categories.FirstOrDefault(c => c.Id == node.Model.Id);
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
            }

            SelectedCategory = allNodes.FirstOrDefault(n => n.FileCount > 0) ?? allNodes.FirstOrDefault();
            HasAnalyzed = true;
            UpdateSummary(res.TotalFiles, res.TotalBytes, res.SkippedInaccessible);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Cleanup.Title"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private async Task RunCleanupAsync()
    {
        if (IsBusy) return;

        var files = WindowsCategories.Concat(AppCategories)
            .Where(n => n.IsChecked)
            .SelectMany(n => n.Model.Files)
            .Where(f => f.IsSelected)
            .ToList();

        if (files.Count == 0)
        {
            _dialog.ShowInfo(_loc["Cleanup.Title"], _loc["QuickClean.NoSelection"]);
            return;
        }

        var totalBytes = files.Sum(f => f.SizeBytes);
        var mode = UsePermanentDelete ? CleanupDeletionMode.Permanent : CleanupDeletionMode.RecycleBin;
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Cleanup.ConfirmTitle"],
            _loc.Format("Cleanup.ConfirmMsg", files.Count, ByteSizeFormatter.Format(totalBytes, _loc.CurrentLanguageCode)),
            UsePermanentDelete ? _loc["Cleanup.Mode.Permanent"] : _loc["Disk.SendToRecycle"],
            UsePermanentDelete ? RiskLevel.Advanced : RiskLevel.Safe,
            files.Take(30).Select(f => f.FullPath).ToList(),
            UsePermanentDelete ? null : _loc["Cleanup.Mode.RecycleBin"],
            IsDestructive: UsePermanentDelete));

        if (!confirmed) return;

        _cts = new CancellationTokenSource();
        IsBusy = true;
        try
        {
            var progress = new Progress<(int Done, int Total, string CurrentPath)>(p =>
                StatusMessage = $"{p.Done}/{p.Total}: {p.CurrentPath}");

            var res = await _cleanup.ExecuteCleanupAsync(files, mode, progress, _cts.Token);
            if (res.Errors.Count > 0)
                _dialog.ShowError(_loc["Cleanup.Title"], string.Join("\n", res.Errors.Take(10)));

            var completedSummary = _loc.Format("Health.CompletedSummary",
                ByteSizeFormatter.Format(res.FreedBytes, _loc.CurrentLanguageCode),
                res.DeletedCount);
            await AnalyzeAsync();
            StatusMessage = string.IsNullOrWhiteSpace(SelectionSummary)
                ? completedSummary
                : $"{completedSummary} · {SelectionSummary}";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Cleanup.Title"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExcludeFileAsync(CleanupFileEntry? entry)
    {
        if (entry is null) return;
        var dir = Path.GetDirectoryName(entry.FullPath);
        if (string.IsNullOrWhiteSpace(dir)) return;
        if (!_settings.Current.ExcludedPaths.Contains(dir, StringComparer.OrdinalIgnoreCase))
        {
            _settings.Current.ExcludedPaths.Add(dir);
            await _settings.SaveAsync();
        }

        if (SelectedCategory is not null)
        {
            SelectedCategory.Model.Files.RemoveAll(f =>
                string.Equals(Path.GetDirectoryName(f.FullPath), dir, StringComparison.OrdinalIgnoreCase));
            SelectedCategory.FileCount = SelectedCategory.Model.Files.Count;
            SelectedCategory.TotalBytes = SelectedCategory.Model.Files.Sum(f => f.SizeBytes);
        }

        for (var i = DisplayedFiles.Count - 1; i >= 0; i--)
        {
            if (string.Equals(Path.GetDirectoryName(DisplayedFiles[i].FullPath), dir, StringComparison.OrdinalIgnoreCase))
                DisplayedFiles.RemoveAt(i);
        }
    }

    private void UpdateSummary(int count, long bytes, int skipped)
    {
        SelectionSummary = $"{_loc["Common.Selected"]}: {count:N0} · {ByteSizeFormatter.Format(bytes, _loc.CurrentLanguageCode)}";
        StatusMessage = skipped > 0 ? $"{SelectionSummary} (Skipped protected/inaccessible: {skipped})" : SelectionSummary;
    }
}
