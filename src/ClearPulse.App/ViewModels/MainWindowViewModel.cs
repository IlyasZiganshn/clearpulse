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

    public bool IsElevated => _elevation.IsElevated;
    public string MachineLabel => $"{Environment.MachineName} · {Environment.OSVersion.Version.Build}";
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

        _nav.Navigated += (_, section) => ActivateSection(section);
        _loc.PropertyChanged += (_, _) => OnPropertyChanged(nameof(LanguageBadge));
        ActivateSection(NavigationSection.Dashboard);
    }

    partial void OnSelectedSectionChanged(NavigationSection value)
    {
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

    private void ActivateSection(NavigationSection section)
    {
        SelectedSection = section;
        if (!_viewModelCache.TryGetValue(section, out var vm))
        {
            vm = section switch
            {
                NavigationSection.Dashboard => _services.GetRequiredService<DashboardViewModel>(),
                NavigationSection.QuickClean => _services.GetRequiredService<QuickCleanViewModel>(),
                NavigationSection.HealthCheck => _services.GetRequiredService<HealthCheckViewModel>(),
                NavigationSection.CustomCleanup => _services.GetRequiredService<CustomCleanupViewModel>(),
                NavigationSection.Registry => _services.GetRequiredService<RegistryCleanerViewModel>(),
                NavigationSection.SoftwareUninstaller => _services.GetRequiredService<UninstallerViewModel>(),
                NavigationSection.StartupManager => _services.GetRequiredService<StartupManagerViewModel>(),
                NavigationSection.DiskAnalyzer => _services.GetRequiredService<DiskAnalyzerViewModel>(),
                NavigationSection.DuplicateFinder => _services.GetRequiredService<DuplicateFinderViewModel>(),
                NavigationSection.SystemInformation => _services.GetRequiredService<SystemInfoViewModel>(),
                NavigationSection.SystemMaintenance => _services.GetRequiredService<SystemMaintenanceViewModel>(),
                NavigationSection.PerformanceOptimizer => _services.GetRequiredService<PerformanceOptimizerViewModel>(),
                NavigationSection.Privacy => _services.GetRequiredService<PrivacyViewModel>(),
                NavigationSection.BackupRestore => _services.GetRequiredService<BackupRestoreViewModel>(),
                NavigationSection.Settings => _services.GetRequiredService<SettingsViewModel>(),
                _ => _services.GetRequiredService<DashboardViewModel>()
            };
            _viewModelCache[section] = vm;
        }

        CurrentViewModel = vm;
        if (vm is IActivatableViewModel activatable)
            _ = activatable.OnActivatedAsync();
    }
}

public interface IActivatableViewModel
{
    Task OnActivatedAsync();
}
