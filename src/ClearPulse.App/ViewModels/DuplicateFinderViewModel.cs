using System.Collections.ObjectModel;
using System.IO;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class DuplicateFinderViewModel : ObservableObject
{
    private readonly IDuplicateFinderService _duplicates;
    private readonly IFileOperationService _fileOps;
    private readonly IProtectedPathGuard _guard;
    private readonly IOperationHistoryService _history;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private CancellationTokenSource? _cts;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _minSizeMb = 1;
    [ObservableProperty] private bool _ignoreEmptyFiles = true;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private string _selectionSummary = string.Empty;
    [ObservableProperty] private DuplicateFileItem? _selectedFile;

    public ObservableCollection<string> TargetFolders { get; } = [];
    public ObservableCollection<DuplicateGroup> Groups { get; } = [];

    public DuplicateFinderViewModel(
        IDuplicateFinderService duplicates,
        IFileOperationService fileOps,
        IProtectedPathGuard guard,
        IOperationHistoryService history,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _duplicates = duplicates;
        _fileOps = fileOps;
        _guard = guard;
        _history = history;
        _loc = loc;
        _dialog = dialog;

        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads))
            TargetFolders.Add(downloads);
    }

    [RelayCommand]
    private void AddFolder()
    {
        var folder = _dialog.PickFolder(_loc["Duplicate.Title"]);
        if (!string.IsNullOrWhiteSpace(folder) && !TargetFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            TargetFolders.Add(folder);
    }

    [RelayCommand]
    private void RemoveFolder(string? folder)
    {
        if (!string.IsNullOrWhiteSpace(folder))
            TargetFolders.Remove(folder);
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (TargetFolders.Count == 0)
        {
            _dialog.ShowInfo(_loc["Duplicate.Title"], "Add at least one folder to scan for duplicate files.");
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Groups.Clear();
        SelectedFile = null;

        try
        {
            var progress = new Progress<(int FilesHashed, int TotalCandidates, string CurrentFile)>(p =>
                StatusMessage = $"SHA-256 {p.FilesHashed}/{p.TotalCandidates}: {p.CurrentFile}");

            var minBytes = Math.Max(0, MinSizeMb) * 1024L * 1024L;
            var res = await _duplicates.ScanAsync(TargetFolders.ToList(), minBytes, IgnoreEmptyFiles, null, progress, _cts.Token);

            foreach (var g in res.Groups)
                Groups.Add(g);

            StatusMessage = $"{res.Groups.Count} duplicate groups ({ByteSizeFormatter.Format(res.TotalWastedBytes, _loc.CurrentLanguageCode)} recoverable) — none auto-selected";
            UpdateSelectionSummary();
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Duplicate.Title"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void MarkAllExceptNewest()
    {
        foreach (var g in Groups)
        {
            var keeper = g.Files.OrderByDescending(f => f.LastModifiedUtc).FirstOrDefault();
            foreach (var f in g.Files)
                f.IsSelected = !ReferenceEquals(f, keeper);
        }
        RefreshGroups();
    }

    [RelayCommand]
    private void MarkAllExceptOldest()
    {
        foreach (var g in Groups)
        {
            var keeper = g.Files.OrderBy(f => f.LastModifiedUtc).FirstOrDefault();
            foreach (var f in g.Files)
                f.IsSelected = !ReferenceEquals(f, keeper);
        }
        RefreshGroups();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var g in Groups)
        {
            foreach (var f in g.Files)
                f.IsSelected = false;
        }
        RefreshGroups();
    }

    [RelayCommand]
    private void UpdateSelectionSummary()
    {
        var selected = Groups.SelectMany(g => g.Files).Where(f => f.IsSelected).ToList();
        var bytes = selected.Sum(f => f.SizeBytes);
        SelectionSummary = $"{_loc["Common.Selected"]}: {selected.Count} ({ByteSizeFormatter.Format(bytes, _loc.CurrentLanguageCode)})";
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Groups.SelectMany(g => g.Files).Where(f => f.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialog.ShowInfo(_loc["Duplicate.Title"], _loc["QuickClean.NoSelection"]);
            return;
        }

        // Safety warning if user selected EVERY copy in any group
        var allCopiesGroups = Groups.Where(g => g.Files.All(f => f.IsSelected)).ToList();
        var extraWarn = allCopiesGroups.Count > 0
            ? $"WARNING: In {allCopiesGroups.Count} group(s), ALL copies are selected! No copy will remain."
            : _loc["Duplicate.ZeroAutoRule"];

        var totalBytes = selected.Sum(f => f.SizeBytes);
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Duplicate.DeleteSelected"],
            $"Move {selected.Count} selected duplicate file(s) ({ByteSizeFormatter.Format(totalBytes, _loc.CurrentLanguageCode)}) to the Recycle Bin?",
            _loc["Disk.SendToRecycle"],
            allCopiesGroups.Count > 0 ? RiskLevel.Advanced : RiskLevel.Review,
            selected.Take(30).Select(f => f.FullPath).ToList(),
            extraWarn,
            IsDestructive: true));

        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var (removed, freedBytes, failures, deletedItems) = await Task.Run(() =>
            {
                var count = 0;
                long freed = 0;
                var errs = new List<string>();
                var deleted = new HashSet<DuplicateFileItem>();

                foreach (var f in selected)
                {
                    if (_guard.IsPathProtectedForDirectDelete(f.FullPath))
                    {
                        errs.Add($"{f.FileName}: Protected path.");
                        continue;
                    }

                    if (_fileOps.MoveToRecycleBin(f.FullPath, out var err))
                    {
                        count++;
                        freed += f.SizeBytes;
                        deleted.Add(f);
                    }
                    else
                    {
                        errs.Add($"{f.FileName}: {err ?? "Failed to move to Recycle Bin."}");
                    }
                }

                return (count, freed, errs, deleted);
            });

            foreach (var g in Groups.ToList())
            {
                foreach (var f in g.Files.Where(deletedItems.Contains).ToList())
                    g.Files.Remove(f);
                if (g.Files.Count <= 1)
                    Groups.Remove(g);
            }

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Duplicate Finder",
                "Move to Recycle Bin",
                $"Moved {removed} duplicate file(s) ({failures.Count} failed)",
                freedBytes,
                failures.Count == 0), CancellationToken.None);

            RefreshGroups();
            StatusMessage = _loc.Format("Health.CompletedSummary",
                ByteSizeFormatter.Format(freedBytes, _loc.CurrentLanguageCode),
                removed);

            if (failures.Count > 0)
                _dialog.ShowError(_loc["Duplicate.Title"], string.Join("\n", failures.Take(10)));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RefreshGroups()
    {
        var copy = Groups.ToList();
        Groups.Clear();
        foreach (var g in copy) Groups.Add(g);
        UpdateSelectionSummary();
    }
}
