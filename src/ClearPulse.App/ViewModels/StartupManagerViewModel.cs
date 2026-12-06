using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class StartupManagerViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IStartupService _startup;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private List<StartupEntry> _allEntries = [];
    private bool _loadedOnce;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _selectedTab; // 0 = All, 1 = Apps, 2 = Scheduled Tasks
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private StartupEntry? _selectedEntry;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<StartupEntry> FilteredEntries { get; } = [];

    public StartupManagerViewModel(
        IStartupService startup,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _startup = startup;
        _loc = loc;
        _dialog = dialog;
    }

    public async Task OnActivatedAsync()
    {
        if (!_loadedOnce)
            await RefreshAsync();
    }

    partial void OnSelectedTabChanged(int value) => ApplyFilter();
    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            _allEntries = (await _startup.GetStartupEntriesAsync()).ToList();
            _loadedOnce = true;
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleEntryAsync(StartupEntry? entry)
    {
        if (entry is null) return;
        var res = await _startup.SetEnabledAsync(entry, entry.IsEnabled);
        if (!res.Success)
        {
            entry.IsEnabled = !entry.IsEnabled;
            _dialog.ShowError(_loc["Startup.Title"], res.Message);
            ApplyFilter();
        }
        else
        {
            StatusMessage = res.Message;
        }
    }

    [RelayCommand]
    private async Task RestoreOriginalAsync()
    {
        if (SelectedEntry is null) return;
        var res = await _startup.RestoreOriginalAsync(SelectedEntry);
        if (!res.Success)
            _dialog.ShowError(_loc["Startup.Title"], res.Message);
        else
        {
            StatusMessage = res.Message;
            ApplyFilter();
        }
    }

    [RelayCommand]
    private void OpenLocation()
    {
        if (SelectedEntry is null || string.IsNullOrWhiteSpace(SelectedEntry.ExecutablePath)) return;
        if (File.Exists(SelectedEntry.ExecutablePath))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{SelectedEntry.ExecutablePath}\"") { UseShellExecute = true });
    }

    private void ApplyFilter()
    {
        IEnumerable<StartupEntry> query = _allEntries;

        query = SelectedTab switch
        {
            1 => query.Where(e => e.SourceType != StartupSourceType.ScheduledTask),
            2 => query.Where(e => e.SourceType == StartupSourceType.ScheduledTask),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            query = query.Where(e =>
                e.Name.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase) ||
                e.Publisher.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase));
        }

        FilteredEntries.Clear();
        foreach (var item in query)
            FilteredEntries.Add(item);

        StatusMessage = $"{FilteredEntries.Count} items";
    }
}
