using System.Collections.ObjectModel;
using System.Globalization;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject, IActivatableViewModel
{
    private readonly ISystemInfoService _sysInfo;
    private readonly IUninstallerService _uninstaller;
    private readonly IStartupService _startup;
    private readonly ICleanupService _cleanup;
    private readonly IOperationHistoryService _history;
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;
    private readonly INavigationService _nav;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _windowsLabel = string.Empty;
    [ObservableProperty] private string _heroHeadline = string.Empty;
    private long? _tempBytes;
    private SystemInfoSnapshot? _snapshot;
    private int? _installedCount;
    private int? _startupCount;
    [ObservableProperty] private string _systemDriveTitle = "C:\\";
    [ObservableProperty] private string _systemDriveSummary = "-";
    [ObservableProperty] private double _systemDriveUsedPercent;
    [ObservableProperty] private string _ramSummary = "-";
    [ObservableProperty] private double _cpuPercent;
    [ObservableProperty] private double _ramPercent;
    [ObservableProperty] private string _installedAppsText = "-";
    [ObservableProperty] private string _startupAppsText = "-";
    [ObservableProperty] private string _lastCheckText = "-";
    [ObservableProperty] private string _lastCleanupText = "-";

    public sealed record ActivityItem(DateTime LocalTime, string Module, string Summary);
    public ObservableCollection<ActivityItem> RecentActivity { get; } = [];

    public DashboardViewModel(
        ISystemInfoService sysInfo,
        IUninstallerService uninstaller,
        IStartupService startup,
        ICleanupService cleanup,
        IOperationHistoryService history,
        ISettingsService settings,
        ILocalizationService loc,
        INavigationService nav)
    {
        _sysInfo = sysInfo;
        _uninstaller = uninstaller;
        _startup = startup;
        _cleanup = cleanup;
        _history = history;
        _settings = settings;
        _loc = loc;
        _nav = nav;

        _loc.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ILocalizationService.CurrentLanguageCode))
                RefreshLabels();
        };
        _heroHeadline = _loc["Dashboard.Hero.Ready"];
        _windowsLabel = $"{Environment.OSVersion.VersionString}";
        RefreshLabels();
    }

    public async Task OnActivatedAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var snapTask = _sysInfo.GetSnapshotAsync();
            var historyTask = _history.GetRecentAsync(6);
            var appsTask = _uninstaller.GetInstalledApplicationsAsync();
            var startupTask = _startup.GetStartupEntriesAsync();
            var quickTempTask = _cleanup.AnalyzeAsync(["win_temp", "explorer_cache"]);

            await Task.WhenAll(snapTask, historyTask, appsTask, startupTask, quickTempTask);
            _snapshot = snapTask.Result;
            _installedCount = appsTask.Result.Count;
            _startupCount = startupTask.Result.Count(s => s.IsEnabled);
            _tempBytes = quickTempTask.Result.TotalBytes;
            RecentActivity.Clear();
            foreach (var entry in historyTask.Result)
                RecentActivity.Add(new ActivityItem(entry.TimestampUtc.ToLocalTime(), entry.Module, entry.Summary));
        }
        catch
        {
            _tempBytes = null;
        }
        finally
        {
            IsLoading = false;
            RefreshLabels();
        }
    }

    private void RefreshLabels()
    {
        var language = _loc.CurrentLanguageCode;
        var culture = CultureInfo.GetCultureInfo(language);
        HeroHeadline = _tempBytes switch
        {
            null => _loc["Dashboard.Hero.Ready"],
            0 => _loc["Dashboard.Hero.Clean"],
            long bytes => _loc.Format("Dashboard.Hero.Attention", ByteSizeFormatter.Format(bytes, language))
        };
        if (_snapshot is { } snap)
        {
            WindowsLabel = $"{snap.WindowsEdition} {snap.WindowsDisplayVersion} ({snap.WindowsBuild})";
            var drive = snap.LogicalDrives.FirstOrDefault(d => d.IsSystemDrive) ?? snap.LogicalDrives.FirstOrDefault();
            if (drive is not null)
            {
                SystemDriveTitle = drive.Name;
                SystemDriveUsedPercent = Math.Clamp(drive.UsedPercentage, 0, 100);
                SystemDriveSummary = _loc.Format("Dashboard.DriveSummary",
                    string.IsNullOrWhiteSpace(drive.VolumeLabel) ? _loc["Dashboard.VolumeFallback"] : drive.VolumeLabel,
                    ByteSizeFormatter.Format(drive.FreeBytes, language), ByteSizeFormatter.Format(drive.TotalBytes, language));
            }

            CpuPercent = Math.Clamp(Math.Round(snap.CpuUsagePercent, 1), 0, 100);
            var usedRam = Math.Max(0, snap.TotalRamBytes - snap.AvailableRamBytes);
            RamPercent = snap.TotalRamBytes > 0 ? Math.Round((double)usedRam / snap.TotalRamBytes * 100, 1) : 0;
            RamSummary = $"{ByteSizeFormatter.Format(usedRam, language)} / {ByteSizeFormatter.Format(snap.TotalRamBytes, language)}";
        }

        if (_installedCount is int installed)
            InstalledAppsText = _loc.Format("Dashboard.InstalledCount", installed);
        if (_startupCount is int startup)
            StartupAppsText = _loc.Format("Dashboard.StartupCount", startup);

        LastCheckText = _settings.Current.LastHealthCheckUtc is { } hc
            ? hc.ToLocalTime().ToString("g", culture)
            : _loc["Common.Never"];

        LastCleanupText = _settings.Current.LastCleanupUtc is { } cl
            ? cl.ToLocalTime().ToString("g", culture)
            : _loc["Common.Never"];
    }

    [RelayCommand]
    private void GoToHealthCheck() => _nav.NavigateTo(NavigationSection.HealthCheck);

    [RelayCommand]
    private void GoToQuickClean() => _nav.NavigateTo(NavigationSection.QuickClean);

    [RelayCommand]
    private void GoToCustomCleanup() => _nav.NavigateTo(NavigationSection.CustomCleanup);

    [RelayCommand]
    private void GoToStartup() => _nav.NavigateTo(NavigationSection.StartupManager);

    [RelayCommand]
    private void GoToDiskAnalyzer() => _nav.NavigateTo(NavigationSection.DiskAnalyzer);

    [RelayCommand]
    private void GoToUninstaller() => _nav.NavigateTo(NavigationSection.SoftwareUninstaller);

    [RelayCommand]
    private void GoToMaintenance() => _nav.NavigateTo(NavigationSection.SystemMaintenance);
}
