using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class UninstallerViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IUninstallerService _uninstaller;
    private readonly IFileOperationService _fileOps;
    private readonly IOperationHistoryService _history;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private List<InstalledApplication> _allApps = [];
    private bool _loadedOnce;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private int _selectedFilterTab; // 0 = All, 1 = Desktop, 2 = Store
    [ObservableProperty] private bool _showSystemComponents;
    [ObservableProperty] private string _sortBy = "Name";
    [ObservableProperty] private InstalledApplication? _selectedApp;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<InstalledApplication> FilteredApps { get; } = [];
    public ObservableCollection<LeftoverItem> Leftovers { get; } = [];

    public UninstallerViewModel(
        IUninstallerService uninstaller,
        IFileOperationService fileOps,
        IOperationHistoryService history,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _uninstaller = uninstaller;
        _fileOps = fileOps;
        _history = history;
        _loc = loc;
        _dialog = dialog;
    }

    public async Task OnActivatedAsync()
    {
        if (!_loadedOnce)
            await RefreshAsync();
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnSelectedFilterTabChanged(int value) => ApplyFilter();
    partial void OnSortByChanged(string value) => ApplyFilter();
    partial void OnShowSystemComponentsChanged(bool value) => _ = RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        Leftovers.Clear();
        try
        {
            _allApps = (await _uninstaller.GetInstalledApplicationsAsync(ShowSystemComponents)).ToList();
            _loadedOnce = true;
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UninstallSelectedAsync()
    {
        if (SelectedApp is null) return;
        var app = SelectedApp;

        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Uninstaller.Uninstall"],
            $"Launch the native uninstaller for '{app.DisplayName}' ({app.Publisher})?",
            _loc["Uninstaller.Uninstall"],
            RiskLevel.Review,
            new[] { app.UninstallString, app.PackageFullName }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList(),
            IsDestructive: true));

        if (!confirmed) return;

        IsBusy = true;
        try
        {
            StatusMessage = $"Running uninstaller for {app.DisplayName}...";
            var res = await _uninstaller.LaunchUninstallerAsync(app);
            StatusMessage = res.Message;

            if (!res.Launched)
            {
                _dialog.ShowError(_loc["Uninstaller.Title"], res.Message);
                return;
            }

            if (res.ExitCode is null or 0)
            {
                var found = await _uninstaller.ScanLeftoversAsync(app);
                Leftovers.Clear();
                foreach (var l in found) Leftovers.Add(l);
                if (Leftovers.Count > 0)
                    StatusMessage = _loc["Uninstaller.LeftoversPrompt"];
            }
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ScanLeftoversAsync()
    {
        if (SelectedApp is null) return;
        IsBusy = true;
        try
        {
            Leftovers.Clear();
            var found = await _uninstaller.ScanLeftoversAsync(SelectedApp);
            foreach (var item in found)
                Leftovers.Add(item);
            StatusMessage = Leftovers.Count == 0
                ? "No obvious leftover folders detected."
                : $"Found {Leftovers.Count} potential leftover folder(s). Review carefully before removal.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CleanSelectedLeftoversAsync()
    {
        var selected = Leftovers.Where(l => l.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialog.ShowInfo(_loc["Uninstaller.Title"], _loc["QuickClean.NoSelection"]);
            return;
        }

        var totalBytes = selected.Sum(s => s.SizeBytes);
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Uninstaller.CleanLeftovers"],
            $"Move {selected.Count} leftover folder(s) ({ByteSizeFormatter.Format(totalBytes, _loc.CurrentLanguageCode)}) to the Recycle Bin?",
            _loc["Disk.SendToRecycle"],
            RiskLevel.Review,
            selected.Select(s => s.Path).ToList(),
            IsDestructive: true));

        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var (removed, freedBytes, failures, deletedItems) = await Task.Run(() =>
            {
                var errs = new List<string>();
                var count = 0;
                long freed = 0;
                var deleted = new HashSet<LeftoverItem>();
                foreach (var item in selected)
                {
                    if (_fileOps.MoveToRecycleBin(item.Path, out var err))
                    {
                        deleted.Add(item);
                        count++;
                        freed += item.SizeBytes;
                    }
                    else
                    {
                        errs.Add($"{item.Path}: {err}");
                    }
                }
                return (count, freed, errs, deleted);
            });

            foreach (var item in deletedItems)
                Leftovers.Remove(item);

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Uninstaller",
                "Remove Leftovers",
                $"Moved {removed} leftover folder(s) to Recycle Bin ({failures.Count} failed)",
                freedBytes,
                failures.Count == 0), CancellationToken.None);

            StatusMessage = $"Moved {removed} leftover folder(s) to Recycle Bin.";
            if (failures.Count > 0)
                _dialog.ShowError(_loc["Uninstaller.Title"], string.Join("\n", failures));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ModifySelected()
    {
        if (SelectedApp is null || string.IsNullOrWhiteSpace(SelectedApp.ModifyPath))
        {
            _dialog.ShowInfo(_loc["Uninstaller.Title"], "This application does not register a Modify/Repair command.");
            return;
        }

        try
        {
            var raw = Environment.ExpandEnvironmentVariables(SelectedApp.ModifyPath.Trim());
            string fileName;
            string args = string.Empty;
            if (raw.StartsWith('"'))
            {
                var close = raw.IndexOf('"', 1);
                fileName = close > 1 ? raw[1..close] : raw.Trim('"');
                args = close > 1 ? raw[(close + 1)..].Trim() : string.Empty;
            }
            else
            {
                var space = raw.IndexOf(' ');
                fileName = space > 0 ? raw[..space] : raw;
                args = space > 0 ? raw[(space + 1)..].Trim() : string.Empty;
            }

            Process.Start(new ProcessStartInfo(fileName, args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Uninstaller.Title"], ex.Message);
        }
    }

    [RelayCommand]
    private void OpenInstallFolder()
    {
        if (SelectedApp is { } app && Directory.Exists(app.InstallLocation))
            Process.Start(new ProcessStartInfo("explorer.exe", app.InstallLocation) { UseShellExecute = true });
    }

    private void ApplyFilter()
    {
        IEnumerable<InstalledApplication> query = _allApps;

        query = SelectedFilterTab switch
        {
            1 => query.Where(a => a.SourceType is AppSourceType.Win32 or AppSourceType.Msi),
            2 => query.Where(a => a.SourceType == AppSourceType.StoreMsix),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            query = query.Where(a =>
                a.DisplayName.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                a.Publisher.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase));
        }

        query = SortBy switch
        {
            "Size" => query.OrderByDescending(a => a.EstimatedSizeBytes ?? 0),
            "Date" => query.OrderByDescending(a => a.InstallDate),
            _ => query.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
        };

        FilteredApps.Clear();
        foreach (var item in query)
            FilteredApps.Add(item);

        StatusMessage = $"{FilteredApps.Count} applications";
    }
}
