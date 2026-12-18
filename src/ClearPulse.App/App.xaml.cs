using System.IO;
using System.Windows;
using ClearPulse.App.Helpers;
using ClearPulse.App.Services;
using ClearPulse.App.ViewModels;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Safety;
using ClearPulse.Infrastructure.Localization;
using ClearPulse.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;

namespace ClearPulse.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            TryWriteCrashLog(args.Exception);
            MessageBox.Show(
                $"An unexpected error occurred:\n{args.Exception.Message}",
                "ClearPulse",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            args.Handled = true;
        };

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var loc = _serviceProvider.GetRequiredService<ILocalizationService>();
        LocBridge.Service = loc;

        var settings = _serviceProvider.GetRequiredService<ISettingsService>();
        await settings.LoadAsync();

        loc.SetLanguage(settings.Current.LanguageCode);
        var theme = _serviceProvider.GetRequiredService<IThemeService>();
        theme.ApplyTheme(settings.Current.ThemeMode);
        Resources["DataGridRowHeight"] = settings.Current.CompactTableRows ? 28.0 : 36.0;

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Core & Safety
        services.AddSingleton<IProtectedPathGuard, ProtectedPathGuard>();

        // Infrastructure Services
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IOperationHistoryService, OperationHistoryService>();
        services.AddSingleton<IBackupService, BackupService>();
        services.AddSingleton<IElevationService, ElevationService>();
        services.AddSingleton<IFileOperationService, FileOperationService>();
        services.AddSingleton<ISystemInfoService, SystemInfoService>();
        services.AddSingleton<ICleanupService, CleanupService>();
        services.AddSingleton<IHealthCheckService, HealthCheckService>();
        services.AddSingleton<IRegistryAuditService, RegistryAuditService>();
        services.AddSingleton<IUninstallerService, UninstallerService>();
        services.AddSingleton<IStartupService, StartupService>();
        services.AddSingleton<IDiskAnalyzerService, DiskAnalyzerService>();
        services.AddSingleton<IDuplicateFinderService, DuplicateFinderService>();
        services.AddSingleton<IMaintenanceService, MaintenanceService>();
        services.AddSingleton<IPerformanceService, PerformanceService>();
        services.AddSingleton<IPrivacyService, PrivacyService>();

        // App Services
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, DialogService>();

        // ViewModels
        services.AddSingleton<MainWindowViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<CleanupHubViewModel>();
        services.AddTransient<StorageHubViewModel>();
        services.AddTransient<SpeedHubViewModel>();
        services.AddTransient<QuickCleanViewModel>();
        services.AddTransient<HealthCheckViewModel>();
        services.AddTransient<CustomCleanupViewModel>();
        services.AddTransient<RegistryCleanerViewModel>();
        services.AddTransient<UninstallerViewModel>();
        services.AddTransient<StartupManagerViewModel>();
        services.AddTransient<DiskAnalyzerViewModel>();
        services.AddTransient<DuplicateFinderViewModel>();
        services.AddTransient<SystemInfoViewModel>();
        services.AddTransient<SystemMaintenanceViewModel>();
        services.AddTransient<PerformanceOptimizerViewModel>();
        services.AddTransient<PrivacyViewModel>();
        services.AddTransient<BackupRestoreViewModel>();
        services.AddTransient<SettingsViewModel>();

        // Shell
        services.AddSingleton<MainWindow>();
    }

    private static void TryWriteCrashLog(Exception ex)
    {
        try
        {
            var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrWhiteSpace(localAppData))
                localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var logsDir = Path.Combine(localAppData, "ClearPulse", "Logs");
            Directory.CreateDirectory(logsDir);
            var file = Path.Combine(logsDir, $"clearpulse-unhandled-{DateTime.UtcNow:yyyy-MM-dd}.log");
            File.AppendAllText(file, $"[{DateTime.UtcNow:O}] {ex}{Environment.NewLine}");
        }
        catch { }
    }
}
