using System.Collections.ObjectModel;
using System.Diagnostics;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class PrivacyViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IPrivacyService _privacy;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<PrivacySettingItem> WindowsSettings { get; } = [];
    public ObservableCollection<BrowserPrivacySummary> Browsers { get; } = [];

    public PrivacyViewModel(IPrivacyService privacy, ILocalizationService loc, IDialogService dialog)
    {
        _privacy = privacy;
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
            var winTask = _privacy.GetWindowsPrivacySettingsAsync();
            var browserTask = _privacy.GetBrowserPrivacySummariesAsync();
            await Task.WhenAll(winTask, browserTask);

            WindowsSettings.Clear();
            foreach (var item in winTask.Result) WindowsSettings.Add(item);

            Browsers.Clear();
            foreach (var b in browserTask.Result) Browsers.Add(b);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleSettingAsync(PrivacySettingItem? item)
    {
        if (item is null) return;
        var res = await _privacy.SetPrivacySettingAsync(item, item.IsPrivacyProtected);
        if (!res.Success)
        {
            item.IsPrivacyProtected = !item.IsPrivacyProtected;
            _dialog.ShowError(_loc["Privacy.Title"], res.Message);
            await RefreshAsync();
        }
        else
        {
            StatusMessage = res.Message;
        }
    }

    [RelayCommand]
    private async Task RestoreDefaultsAsync()
    {
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Perf.ResetDefaults"],
            "Restore all Windows privacy settings above back to standard Windows defaults?",
            _loc["Common.Restore"],
            RiskLevel.Safe,
            [],
            IsDestructive: false));

        if (!confirmed) return;

        foreach (var item in WindowsSettings)
            await _privacy.SetPrivacySettingAsync(item, protect: false);

        await RefreshAsync();
        StatusMessage = "Windows privacy settings restored to defaults.";
    }

    [RelayCommand]
    private void OpenWindowsPrivacyUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return;
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }
}
