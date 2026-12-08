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
    [ObservableProperty] private bool _hasAttentionItems;
    [ObservableProperty] private string _systemDriveTitle = "C:\\";
    [ObservableProperty] private string _systemDriveSummary = "-";
    [ObservableProperty] private double _systemDriveUsedPercent;
    [ObservableProperty] private string _cpuRamSummary = "-";
    [ObservableProperty] private double _cpuPercent;
    [ObservableProperty] private double _ramPercent;
    [ObservableProperty] private string _installedAppsText = "-";
    [ObservableProperty] private string _startupAppsText = "-";
    [ObservableProperty] private string _lastCheckText = "-";
    [ObservableProperty] private string _lastCleanupText = "-";

    public ObservableCollection<OperationLogEntry> RecentActivity { get; } = [];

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

        _loc.PropertyChanged += (_, _) => RefreshTimestampsAndLabels();
        _heroHeadline = _loc["Dashboard.Hero.Ready"];
        _windowsLabel = $"{Environment.OSVersion.VersionString}";
        RefreshTimestampsAndLabels();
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

            await Task.WhenAll(snapTask, historyTask);

            var snap = snapTask.Result;
            WindowsLabel = $"{snap.WindowsEdition} {snap.WindowsDisplayVersion} (Build {snap.WindowsBuild})";

            var sysDrive = snap.LogicalDrives.FirstOrDefault(d => d.IsSystemDrive) ?? snap.LogicalDrives.FirstOrDefault();
            if (sysDrive is not null)
            {
                SystemDriveTitle = sysDrive.Name;
                SystemDriveUsedPercent = sysDrive.UsedPercentage;
                SystemDriveSummary = _loc.Format("Dashboard.DriveSummary",
                    string.IsNullOrWhiteSpace(sysDrive.VolumeLabel) ? _loc["Dashboard.VolumeFallback"] : sysDrive.VolumeLabel,
                    ByteSizeFormatter.Format(sysDrive.FreeBytes, _loc.CurrentLanguageCode),
                    ByteSizeFormatter.Format(sysDrive.TotalBytes, _loc.CurrentLanguageCode));
            }

            CpuPercent = Math.Round(snap.CpuUsagePercent, 1);
            var usedRam = snap.TotalRamBytes - snap.AvailableRamBytes;
            RamPercent = snap.TotalRamBytes > 0 ? Math.Round((double)usedRam / snap.TotalRamBytes * 100.0, 1) : 0;
            CpuRamSummary = $"{string.Create(CultureInfo.InvariantCulture, $"CPU {CpuPercent:0.#}%")} · RAM {ByteSizeFormatter.Format(usedRam, _loc.CurrentLanguageCode)} / {ByteSizeFormatter.Format(snap.TotalRamBytes, _loc.CurrentLanguageCode)}";

            RecentActivity.Clear();
            foreach (var entry in historyTask.Result)
                RecentActivity.Add(entry);

            RefreshTimestampsAndLabels();

            await Task.WhenAll(appsTask, startupTask, quickTempTask);

            InstalledAppsText = _loc.Format("Dashboard.InstalledCount", appsTask.Result.Count);
            var activeStartup = startupTask.Result.Count(s => s.IsEnabled);
            StartupAppsText = _loc.Format("Dashboard.StartupCount", activeStartup);

            var tempBytes = quickTempTask.Result.TotalBytes;
            HasAttentionItems = tempBytes > 50 * 1024 * 1024;
            HeroHeadline = tempBytes > 1024 * 1024
                ? _loc.Format("Dashboard.Hero.Attention", ByteSizeFormatter.Format(tempBytes, _loc.CurrentLanguageCode))
                : _loc["Dashboard.Hero.Clean"];
        }
        catch
        {
            HeroHeadline = _loc["Dashboard.Hero.Ready"];
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void RefreshTimestampsAndLabels()
    {
        LastCheckText = _settings.Current.LastHealthCheckUtc is { } hc
            ? hc.ToLocalTime().ToString("g")
            : _loc["Common.Never"];

        LastCleanupText = _settings.Current.LastCleanupUtc is { } cl
            ? cl.ToLocalTime().ToString("g")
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
    private void GoToMaintenance() => _nav.NavigateTo(NavigationSection.SystemMaintenance);
}
