using System.Collections.ObjectModel;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class PerformanceOptimizerViewModel : ObservableObject, IActivatableViewModel
{
    private readonly IPerformanceService _perf;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private ProcessResourceInfo? _selectedProcess;

    public ObservableCollection<ProcessResourceInfo> Processes { get; } = [];
    public ObservableCollection<PerformanceTweakItem> Tweaks { get; } = [];

    public PerformanceOptimizerViewModel(
        IPerformanceService perf,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _perf = perf;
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
            var procsTask = _perf.GetTopProcessesAsync(20);
            var tweaksTask = _perf.GetTweaksAsync();
            await Task.WhenAll(procsTask, tweaksTask);

            Processes.Clear();
            foreach (var p in procsTask.Result) Processes.Add(p);

            Tweaks.Clear();
            foreach (var t in tweaksTask.Result) Tweaks.Add(t);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleTweakAsync(PerformanceTweakItem? tweak)
    {
        if (tweak is null) return;
        var res = await _perf.ApplyTweakAsync(tweak, tweak.IsEnabled);
        StatusMessage = res.Message;
        var list = Tweaks.ToList();
        Tweaks.Clear();
        foreach (var item in list) Tweaks.Add(item);
    }

    [RelayCommand]
    private async Task ResetAllDefaultsAsync()
    {
        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Perf.ResetDefaults"],
            "Restore all ClearPulse performance tweaks back to standard Windows default values?",
            _loc["Common.Restore"],
            RiskLevel.Safe,
            [],
            IsDestructive: false));

        if (!confirmed) return;

        await _perf.ResetAllToDefaultsAsync();
        await RefreshAsync();
        StatusMessage = "All performance settings restored to Windows defaults.";
    }

    [RelayCommand]
    private async Task EndSelectedProcessAsync()
    {
        if (SelectedProcess is null) return;
        var proc = SelectedProcess;

        if (proc.IsProtectedSystemProcess)
        {
            _dialog.ShowError(_loc["Perf.Title"], $"'{proc.Name}' is a protected Windows system process.");
            return;
        }

        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Perf.EndProcess"],
            $"Terminate process '{proc.Name}' (PID {proc.ProcessId})? Unsaved work inside that application may be lost.",
            _loc["Perf.EndProcess"],
            RiskLevel.Review,
            [proc.ExecutablePath],
            IsDestructive: true));

        if (!confirmed) return;

        var res = await _perf.TryEndProcessAsync(proc);
        StatusMessage = res.Message;
        if (res.Success)
            Processes.Remove(proc);
        else
            _dialog.ShowError(_loc["Perf.Title"], res.Message);
    }
}
