using System.Collections.ObjectModel;
using System.Windows;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class RegistryCleanerViewModel : ObservableObject
{
    private readonly IRegistryAuditService _registry;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private CancellationTokenSource? _cts;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _checkOrphanUninstall = true;
    [ObservableProperty] private bool _checkInvalidAppPaths = true;
    [ObservableProperty] private bool _checkMissingSharedDlls = true;
    [ObservableProperty] private bool _checkBrokenStartup = true;
    [ObservableProperty] private bool _checkDeadMui = true;
    [ObservableProperty] private bool _alsoCreateRestorePoint;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private RegistryFinding? _selectedFinding;
    [ObservableProperty] private bool _hasSelectedFindings;

    public ObservableCollection<RegistryFinding> Findings { get; } = [];

    public RegistryCleanerViewModel(
        IRegistryAuditService registry,
        ISettingsService settings,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _registry = registry;
        _settings = settings;
        _loc = loc;
        _dialog = dialog;
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Findings.Clear();

        var kinds = new List<RegistryIssueKind>();
        if (CheckOrphanUninstall) kinds.Add(RegistryIssueKind.OrphanedUninstaller);
        if (CheckInvalidAppPaths) kinds.Add(RegistryIssueKind.InvalidAppPath);
        if (CheckMissingSharedDlls) kinds.Add(RegistryIssueKind.MissingSharedDll);
        if (CheckBrokenStartup) kinds.Add(RegistryIssueKind.BrokenStartupReference);
        if (CheckDeadMui) kinds.Add(RegistryIssueKind.DeadMuiCache);

        if (kinds.Count == 0)
        {
            IsBusy = false;
            return;
        }

        try
        {
            var progress = new Progress<string>(msg => StatusMessage = msg);
            var list = await _registry.ScanAsync(kinds, progress, _cts.Token);
            foreach (var item in list)
            {
                item.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(RegistryFinding.IsSelected))
                        UpdateSelectionState();
                };
                Findings.Add(item);
            }

            UpdateSelectionState();

            SelectedFinding = Findings.FirstOrDefault();
            StatusMessage = Findings.Count == 0
                ? _loc["Registry.NoFindings"]
                : $"{Findings.Count} findings (unchecked by default — review before applying)";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Registry.Title"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void SelectSafeOnly()
    {
        foreach (var item in Findings)
            item.IsSelected = item.Risk == RiskLevel.Safe;
        RefreshBindings();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var item in Findings)
            item.IsSelected = false;
        RefreshBindings();
    }

    [RelayCommand]
    private async Task FixSelectedAsync()
    {
        if (IsBusy) return;
        var selected = Findings.Where(f => f.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialog.ShowInfo(_loc["Registry.Title"], "Select at least one verified finding to fix.");
            return;
        }

        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Registry.FixSelected"],
            $"ClearPulse will export and verify a .reg backup before removing {selected.Count} selected registry entry(ies).",
            _loc["Registry.FixSelected"],
            RiskLevel.Review,
            selected.Take(30).Select(f => $"{f.FullKeyPath} [{f.ValueName ?? "(Key)"}]").ToList(),
            _loc["Registry.SafetyBanner"],
            IsDestructive: true));

        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var res = await _registry.ApplyFixesWithBackupAsync(selected, AlsoCreateRestorePoint);
            if (!res.BackupVerified)
            {
                _dialog.ShowError(_loc["Registry.Title"], string.Join("\n", res.Errors));
                return;
            }

            var fixedSummary = $"Fixed {res.FixedCount} item(s). Backup saved: {res.BackupFilePath}";
            if (res.Errors.Count > 0)
                _dialog.ShowError(_loc["Registry.Title"], string.Join("\n", res.Errors));

            await ScanAsync();
            StatusMessage = fixedSummary;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Registry.Title"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CopyKeyPath()
    {
        if (SelectedFinding is not null)
            Clipboard.SetText(SelectedFinding.FullKeyPath);
    }

    [RelayCommand]
    private async Task ExcludeSelectedAsync()
    {
        if (SelectedFinding is null) return;
        if (!_settings.Current.ExcludedRegistryKeys.Contains(SelectedFinding.FullKeyPath, StringComparer.OrdinalIgnoreCase))
        {
            _settings.Current.ExcludedRegistryKeys.Add(SelectedFinding.FullKeyPath);
            await _settings.SaveAsync();
        }
        Findings.Remove(SelectedFinding);
        SelectedFinding = Findings.FirstOrDefault();
        UpdateSelectionState();
    }

    private void RefreshBindings()
    {
        UpdateSelectionState();
    }

    private void UpdateSelectionState()
    {
        var selectedCount = Findings.Count(f => f.IsSelected);
        HasSelectedFindings = selectedCount > 0;
        if (Findings.Count > 0)
        {
            StatusMessage = selectedCount > 0
                ? $"{selectedCount} of {Findings.Count} selected — verified .reg backup created before applying"
                : $"{Findings.Count} findings (unchecked by default — review before applying)";
        }
    }
}
