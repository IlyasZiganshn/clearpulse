using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class SystemMaintenanceViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IMaintenanceService _maint;
    private readonly IElevationService _elevation;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private readonly StringBuilder _consoleBuffer = new();
    private CancellationTokenSource? _cts;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _storageSenseEnabled;
    [ObservableProperty] private string _consoleOutput = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public bool IsElevated => _elevation.IsElevated;
    public ObservableCollection<MaintenanceTaskInfo> Tasks { get; } = [];

    public SystemMaintenanceViewModel(
        IMaintenanceService maint,
        IElevationService elevation,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _maint = maint;
        _elevation = elevation;
        _loc = loc;
        _dialog = dialog;
    }

    public async Task OnActivatedAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        StorageSenseEnabled = await _maint.IsStorageSenseEnabledAsync();
        var list = await _maint.GetTasksAsync();
        Tasks.Clear();
        foreach (var t in list)
            Tasks.Add(t);
    }

    [RelayCommand]
    private async Task RunTaskAsync(MaintenanceTaskInfo? task)
    {
        if (task is null) return;
        if (task.RequiresElevation && !_elevation.IsElevated)
        {
            _dialog.ShowError(_loc["Maint.Title"], _loc["App.AdminRequiredHint"]);
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        _consoleBuffer.Clear();
        ConsoleOutput = string.Empty;
        StatusMessage = $"{_loc["Common.Working"]} ({_loc[task.TitleKey]})";

        var progress = new Progress<string>(line =>
        {
            _consoleBuffer.AppendLine(line);
            ConsoleOutput = _consoleBuffer.ToString();
        });

        try
        {
            var res = await _maint.RunTaskAsync(task.Id, progress, _cts.Token);
            StatusMessage = res.Summary;
            task.StatusText = res.Success ? "Completed" : "Failed";
            task.LastRunUtc = DateTime.UtcNow;
            await RefreshAsync();
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void OpenStorageSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true });
        }
        catch { }
    }
}
