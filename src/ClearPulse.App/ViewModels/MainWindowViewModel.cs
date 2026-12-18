using System.Windows;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace ClearPulse.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly INavigationService _nav;
    private readonly IServiceProvider _services;
    private readonly ILocalizationService _loc;
    private readonly IThemeService _theme;
    private readonly ISettingsService _settings;
    private readonly IElevationService _elevation;
    private readonly Dictionary<NavigationSection, ObservableObject> _viewModelCache = [];

    [ObservableProperty]
    private ObservableObject? _currentViewModel;

    [ObservableProperty]
    private NavigationSection _selectedSection = NavigationSection.Dashboard;

    [ObservableProperty]
    private bool _isSidebarCompact;

    [ObservableProperty]
    private bool _isAdvancedMode;

    public bool IsElevated => _elevation.IsElevated;
    public string MachineLabel => $"ClearPulse {typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString(3)} · x64";
    public string LanguageBadge => _loc.CurrentLanguageCode.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "RU" : "EN";

    public MainWindowViewModel(
        INavigationService nav,
        IServiceProvider services,
        ILocalizationService loc,
        IThemeService theme,
        ISettingsService settings,
        IElevationService elevation)
    {
        _nav = nav;
        _services = services;
        _loc = loc;
        _theme = theme;
        _settings = settings;
        _elevation = elevation;
        _isAdvancedMode = _settings.Current.AdvancedMode;

        _nav.Navigated += (_, section) => ActivateSection(section);
        _loc.PropertyChanged += (_, _) => OnPropertyChanged(nameof(LanguageBadge));
        ActivateSection(NavigationSection.Dashboard);
    }

    private bool _updatingSelection;

    partial void OnSelectedSectionChanged(NavigationSection value)
    {
        if (_updatingSelection) return;
        if (_nav.CurrentSection != value)
            _nav.NavigateTo(value);
    }

    [RelayCommand]
    private void Navigate(NavigationSection section) => _nav.NavigateTo(section);

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCompact = !IsSidebarCompact;

    [RelayCommand]
    private async Task ToggleLanguageAsync()
    {
        var next = _loc.CurrentLanguageCode.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ? "en-US" : "ru-RU";
        _loc.SetLanguage(next);
        _settings.Current.LanguageCode = next;
        OnPropertyChanged(nameof(LanguageBadge));
        await _settings.SaveAsync();
    }

    [RelayCommand]
    private async Task ToggleThemeAsync()
    {
        var next = _theme.IsDarkEffective ? AppThemeMode.Light : AppThemeMode.Dark;
        _theme.ApplyTheme(next);
        _settings.Current.ThemeMode = next;
        await _settings.SaveAsync();
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        if (_elevation.RestartElevated())
            Application.Current?.Shutdown();
    }

    partial void OnIsAdvancedModeChanged(bool value)
    {
        if (_settings.Current.AdvancedMode != value)
        {
            _settings.Current.AdvancedMode = value;
            _ = _settings.SaveAsync();
        }

        if (_viewModelCache.TryGetValue(NavigationSection.Settings, out var cached) && cached is SettingsViewModel svm)
            svm.SyncAdvancedMode(value);

        if (!value && SelectedSection is NavigationSection.Registry or NavigationSection.SystemMaintenance or NavigationSection.SystemInformation or NavigationSection.BackupRestore)
            _nav.NavigateTo(NavigationSection.Dashboard);
    }

    private void ActivateSection(NavigationSection section)
    {
        var (cacheKey, tabIndex) = section switch
        {
            NavigationSection.CleanupHub => (NavigationSection.CleanupHub, (int?)null),
            NavigationSection.QuickClean => (NavigationSection.CleanupHub, 0),
            NavigationSection.HealthCheck => (NavigationSection.CleanupHub, 1),
            NavigationSection.CustomCleanup => (NavigationSection.CleanupHub, 2),
            NavigationSection.Privacy => (NavigationSection.CleanupHub, 3),
            NavigationSection.StorageHub => (NavigationSection.StorageHub, (int?)null),
            NavigationSection.DiskAnalyzer => (NavigationSection.StorageHub, 0),
            NavigationSection.SoftwareUninstaller => (NavigationSection.StorageHub, 1),
            NavigationSection.DuplicateFinder => (NavigationSection.StorageHub, 2),
            NavigationSection.SpeedHub => (NavigationSection.SpeedHub, (int?)null),
            NavigationSection.StartupManager => (NavigationSection.SpeedHub, 0),
            NavigationSection.PerformanceOptimizer => (NavigationSection.SpeedHub, 1),
            _ => (section, (int?)null)
        };

        _updatingSelection = true;
        try { SelectedSection = cacheKey; }
        finally { _updatingSelection = false; }
        if (!_viewModelCache.TryGetValue(cacheKey, out var vm))
        {
            vm = cacheKey switch
            {
                NavigationSection.Dashboard => _services.GetRequiredService<DashboardViewModel>(),
                NavigationSection.CleanupHub => _services.GetRequiredService<CleanupHubViewModel>(),
                NavigationSection.StorageHub => _services.GetRequiredService<StorageHubViewModel>(),
                NavigationSection.SpeedHub => _services.GetRequiredService<SpeedHubViewModel>(),
                NavigationSection.Registry => _services.GetRequiredService<RegistryCleanerViewModel>(),
                NavigationSection.SystemInformation => _services.GetRequiredService<SystemInfoViewModel>(),
                NavigationSection.SystemMaintenance => _services.GetRequiredService<SystemMaintenanceViewModel>(),
                NavigationSection.BackupRestore => _services.GetRequiredService<BackupRestoreViewModel>(),
                NavigationSection.Settings => _services.GetRequiredService<SettingsViewModel>(),
                _ => _services.GetRequiredService<DashboardViewModel>()
            };
            _viewModelCache[cacheKey] = vm;
        }

        CurrentViewModel = vm;
        if (tabIndex.HasValue && vm is HubViewModelBase hub && hub.SelectedTab != tabIndex.Value)
            hub.SelectedTab = tabIndex.Value; // Changing tabs activates the destination.
        else if (vm is IActivatableViewModel activatable)
            _ = activatable.OnActivatedAsync();
    }
}

public interface IActivatableViewModel
{
    Task OnActivatedAsync();
}
