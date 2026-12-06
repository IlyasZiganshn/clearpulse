using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class BackupRestoreViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IBackupService _backup;
    private readonly IOperationHistoryService _history;
    private readonly IElevationService _elevation;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _selectedTab; // 0 = Registry Backups, 1 = Operation Logs, 2 = Restore Points
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<BackupEntry> RegistryBackups { get; } = [];
    public ObservableCollection<OperationLogEntry> Logs { get; } = [];
    public ObservableCollection<RestorePointInfo> RestorePoints { get; } = [];

    public BackupRestoreViewModel(
        IBackupService backup,
        IOperationHistoryService history,
        IElevationService elevation,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _backup = backup;
        _history = history;
        _elevation = elevation;
        _loc = loc;
        _dialog = dialog;
    }

    public async Task OnActivatedAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var bTask = _backup.GetBackupsAsync();
            var hTask = _history.GetRecentAsync(150);
            var rpTask = _backup.GetRestorePointsAsync();
            await Task.WhenAll(bTask, hTask, rpTask);

            RegistryBackups.Clear();
            foreach (var b in bTask.Result) RegistryBackups.Add(b);

            Logs.Clear();
            foreach (var l in hTask.Result) Logs.Add(l);

            RestorePoints.Clear();
            foreach (var rp in rpTask.Result) RestorePoints.Add(rp);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync(BackupEntry? entry)
    {
        if (entry is null) return;
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Common.Restore"],
            $"Import registry backup '{Path.GetFileName(entry.FilePath)}' back into Windows Registry?",
            _loc["Common.Restore"],
            RiskLevel.Review,
            [entry.FilePath],
            IsDestructive: false));

        if (!confirmed) return;

        var ok = await _backup.RestoreRegistryBackupAsync(entry.FilePath);
        if (ok)
        {
            StatusMessage = $"Restored {Path.GetFileName(entry.FilePath)}";
            await RefreshAsync();
        }
        else
        {
            _dialog.ShowError(_loc["Backup.Title"], "Failed to import .reg backup. Administrator rights may be required for HKLM keys.");
        }
    }

    [RelayCommand]
    private async Task DeleteBackupAsync(BackupEntry? entry)
    {
        if (entry is null) return;
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Common.Delete"],
            $"Delete backup '{Path.GetFileName(entry.FilePath)}'? You will no longer be able to restore from this snapshot.",
            _loc["Common.Delete"],
            RiskLevel.Review,
            [entry.FilePath],
            IsDestructive: true));

        if (!confirmed) return;

        await _backup.DeleteBackupAsync(entry.Id);
        RegistryBackups.Remove(entry);
        StatusMessage = $"Deleted backup {Path.GetFileName(entry.FilePath)}.";
    }

    [RelayCommand]
    private async Task CreateRestorePointAsync()
    {
        if (!_elevation.IsElevated)
        {
            _dialog.ShowError(_loc["Backup.Title"], _loc["App.AdminRequiredHint"]);
            return;
        }

        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Backup.CreateRestorePoint"],
            "Create a Windows System Restore Point on the system drive? Note: Windows may skip creating duplicate restore points within 24 hours if frequency limits apply.",
            _loc["Backup.CreateRestorePoint"],
            RiskLevel.Safe,
            [],
            IsDestructive: false));

        if (!confirmed) return;

        IsBusy = true;
        StatusMessage = _loc["Common.Working"];
        try
        {
            var res = await _backup.CreateSystemRestorePointAsync("ClearPulse Manual Restore Point");
            StatusMessage = res.Message;
            SelectedTab = 2;
            if (!res.Success)
                _dialog.ShowError(_loc["Backup.Title"], res.Message);
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenSystemProtection()
    {
        try
        {
            Process.Start(new ProcessStartInfo("SystemPropertiesProtection.exe") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Backup.Title"], ex.Message);
        }
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        if (Directory.Exists(_backup.BackupsDirectory))
            Process.Start(new ProcessStartInfo("explorer.exe", _backup.BackupsDirectory) { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task ClearLogsAsync()
    {
        await _history.ClearHistoryAsync();
        Logs.Clear();
    }
}
