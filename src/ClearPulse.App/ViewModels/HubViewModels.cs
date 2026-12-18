using CommunityToolkit.Mvvm.ComponentModel;

namespace ClearPulse.App.ViewModels;

/// <summary>Shared base for multi-tab workspace hubs that unify related modules cleanly.</summary>
public abstract partial class HubViewModelBase : ObservableObject, IActivatableViewModel
{
    private readonly IReadOnlyList<ObservableObject> _tabs;

    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private ObservableObject? _activeViewModel;

    protected HubViewModelBase(IReadOnlyList<ObservableObject> tabs)
    {
        _tabs = tabs;
        if (_tabs.Count > 0)
            _activeViewModel = _tabs[0];
    }

    partial void OnSelectedTabChanged(int value)
    {
        if (value < 0 || value >= _tabs.Count) return;
        ActiveViewModel = _tabs[value];
        if (ActiveViewModel is IActivatableViewModel activatable)
            _ = activatable.OnActivatedAsync();
    }

    public Task OnActivatedAsync()
    {
        return ActiveViewModel is IActivatableViewModel activatable
            ? activatable.OnActivatedAsync()
            : Task.CompletedTask;
    }
}

public sealed class CleanupHubViewModel : HubViewModelBase
{
    public CleanupHubViewModel(
        QuickCleanViewModel quickClean,
        HealthCheckViewModel healthCheck,
        CustomCleanupViewModel customCleanup,
        PrivacyViewModel privacy)
        : base([quickClean, healthCheck, customCleanup, privacy])
    {
    }
}

public sealed class StorageHubViewModel : HubViewModelBase
{
    public StorageHubViewModel(
        DiskAnalyzerViewModel diskAnalyzer,
        UninstallerViewModel uninstaller,
        DuplicateFinderViewModel duplicateFinder)
        : base([diskAnalyzer, uninstaller, duplicateFinder])
    {
    }
}

public sealed class SpeedHubViewModel : HubViewModelBase
{
    public SpeedHubViewModel(
        StartupManagerViewModel startup,
        PerformanceOptimizerViewModel performance)
        : base([startup, performance])
    {
    }
}
