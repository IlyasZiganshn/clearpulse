using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using ClearPulse.App.Services;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ClearPulse.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly ILocalizationService _loc;
    private readonly IThemeService _theme;
    private readonly IOperationHistoryService _history;
    private readonly IDialogService _dialog;
    private readonly INavigationService _nav;
    private bool _syncingAdvancedMode;

    [ObservableProperty] private int _selectedCategoryIndex;
    [ObservableProperty] private string _selectedLanguage;
    [ObservableProperty] private AppThemeMode _selectedTheme;
    [ObservableProperty] private int _tempAgeHours;
    [ObservableProperty] private bool _usePermanentDeleteDefault;
    [ObservableProperty] private bool _skipLockedSilently;
    [ObservableProperty] private bool _compactTableRows;
    [ObservableProperty] private bool _launchAtStartup;
    [ObservableProperty] private bool _advancedMode;
    [ObservableProperty] private string? _selectedExclusion;

    public ObservableCollection<string> Exclusions { get; } = [];
    public string AppVersionText
    {
        get
        {
            var asm = typeof(SettingsViewModel).Assembly;
            var ver = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion?.Split('+')[0]
                ?? asm.GetName().Version?.ToString(3)
                ?? "1.0.0";
            return $"ClearPulse v{ver} (.NET 10 LTS · WPF x64)";
        }
    }

    public string PublisherAndCopyrightText
    {
        get
        {
            var asm = typeof(SettingsViewModel).Assembly;
            var company = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyCompanyAttribute), false)
                .OfType<System.Reflection.AssemblyCompanyAttribute>()
                .FirstOrDefault()?.Company ?? "[Publisher Placeholder]";
            var copy = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyCopyrightAttribute), false)
                .OfType<System.Reflection.AssemblyCopyrightAttribute>()
                .FirstOrDefault()?.Copyright ?? string.Empty;
            return $"{company} · {copy}";
        }
    }

    public string RuntimeText => $"{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})";

    public SettingsViewModel(
        ISettingsService settings,
        ILocalizationService loc,
        IThemeService theme,
        IOperationHistoryService history,
        IDialogService dialog,
        INavigationService nav)
    {
        _settings = settings;
        _loc = loc;
        _theme = theme;
        _history = history;
        _dialog = dialog;
        _nav = nav;

        _selectedLanguage = _settings.Current.LanguageCode;
        _selectedTheme = _settings.Current.ThemeMode;
        _loc.PropertyChanged += (_, _) =>
            SetProperty(ref _selectedLanguage, _loc.CurrentLanguageCode, nameof(SelectedLanguage));
        _theme.ThemeChanged += (_, _) =>
            SetProperty(ref _selectedTheme, _theme.CurrentThemeMode, nameof(SelectedTheme));
        _tempAgeHours = _settings.Current.TempFileMinAgeHours;
        _usePermanentDeleteDefault = _settings.Current.DefaultDeletionMode == CleanupDeletionMode.Permanent;
        _skipLockedSilently = _settings.Current.SkipLockedFilesSilently;
        _compactTableRows = _settings.Current.CompactTableRows;
        _launchAtStartup = IsRegisteredInStartup();
        _advancedMode = _settings.Current.AdvancedMode;

        foreach (var ex in _settings.Current.ExcludedPaths)
            Exclusions.Add(ex);
    }

    partial void OnSelectedLanguageChanged(string value)
    {
        _loc.SetLanguage(value);
        _settings.Current.LanguageCode = value;
        _ = _settings.SaveAsync();
    }

    partial void OnSelectedThemeChanged(AppThemeMode value)
    {
        _theme.ApplyTheme(value);
        _settings.Current.ThemeMode = value;
        _ = _settings.SaveAsync();
    }

    partial void OnTempAgeHoursChanged(int value)
    {
        _settings.Current.TempFileMinAgeHours = Math.Clamp(value, 0, 720);
        _ = _settings.SaveAsync();
    }

    partial void OnUsePermanentDeleteDefaultChanged(bool value)
    {
        _settings.Current.DefaultDeletionMode = value ? CleanupDeletionMode.Permanent : CleanupDeletionMode.RecycleBin;
        _ = _settings.SaveAsync();
    }

    partial void OnSkipLockedSilentlyChanged(bool value)
    {
        _settings.Current.SkipLockedFilesSilently = value;
        _ = _settings.SaveAsync();
    }

    partial void OnCompactTableRowsChanged(bool value)
    {
        _settings.Current.CompactTableRows = value;
        if (Application.Current is not null)
            Application.Current.Resources["DataGridRowHeight"] = value ? 28.0 : 36.0;
        _ = _settings.SaveAsync();
    }

    partial void OnLaunchAtStartupChanged(bool value)
    {
        try
        {
            using var runKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (runKey is null) return;
            if (value)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                    runKey.SetValue("ClearPulse", $"\"{exe}\"");
            }
            else
            {
                runKey.DeleteValue("ClearPulse", throwOnMissingValue: false);
            }
            _settings.Current.LaunchAtStartup = value;
            _ = _settings.SaveAsync();
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Settings.Title"], ex.Message);
        }
    }

    private static bool IsRegisteredInStartup()
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false);
            return runKey?.GetValue("ClearPulse") is not null;
        }
        catch { return false; }
    }

    [RelayCommand]
    private async Task AddFolderExclusionAsync()
    {
        var folder = _dialog.PickFolder(_loc["Settings.AddFolderExclusion"]);
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (!Exclusions.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            Exclusions.Add(folder);
            _settings.Current.ExcludedPaths.Add(folder);
            await _settings.SaveAsync();
        }
    }

    [RelayCommand]
    private async Task RemoveExclusionAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedExclusion)) return;
        _settings.Current.ExcludedPaths.Remove(SelectedExclusion);
        Exclusions.Remove(SelectedExclusion);
        await _settings.SaveAsync();
    }

    partial void OnAdvancedModeChanged(bool value)
    {
        if (_syncingAdvancedMode) return;
        _settings.Current.AdvancedMode = value;
        _ = _settings.SaveAsync();
        if (Application.Current?.MainWindow?.DataContext is MainWindowViewModel mainVm && mainVm.IsAdvancedMode != value)
            mainVm.IsAdvancedMode = value;
    }

    public void SyncAdvancedMode(bool value)
    {
        if (AdvancedMode == value) return;
        _syncingAdvancedMode = true;
        AdvancedMode = value;
        _syncingAdvancedMode = false;
    }

    [RelayCommand]
    private void OpenBackups() => _nav.NavigateTo(NavigationSection.BackupRestore);

    [RelayCommand]
    private void OpenLogsFolder()
    {
        if (Directory.Exists(_history.LogsDirectory))
            Process.Start(new ProcessStartInfo("explorer.exe", _history.LogsDirectory) { UseShellExecute = true });
    }
}
