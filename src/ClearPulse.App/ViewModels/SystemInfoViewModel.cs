using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace ClearPulse.App.ViewModels;

public sealed record SpecPropertyRow(string Label, string Value);

public sealed partial class SystemInfoViewModel : ObservableObject, IActivatableViewModel
{
    private readonly ISystemInfoService _sysInfo;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private SystemInfoSnapshot? _snapshot;
    private bool _loadedOnce;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _headerSummary = "...";

    public ObservableCollection<SpecPropertyRow> OverviewRows { get; } = [];
    public ObservableCollection<SpecPropertyRow> MotherboardRows { get; } = [];
    public ObservableCollection<DriveSummary> Drives { get; } = [];
    public ObservableCollection<GpuInfo> Gpus { get; } = [];
    public ObservableCollection<PhysicalDiskInfo> PhysicalDisks { get; } = [];
    public ObservableCollection<NetworkAdapterInfo> NetworkAdapters { get; } = [];

    public SystemInfoViewModel(ISystemInfoService sysInfo, ILocalizationService loc, IDialogService dialog)
    {
        _sysInfo = sysInfo;
        _loc = loc;
        _dialog = dialog;
    }

    public async Task OnActivatedAsync()
    {
        if (!_loadedOnce)
            await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            _snapshot = await _sysInfo.GetSnapshotAsync();
            _loadedOnce = true;
            var lang = _loc.CurrentLanguageCode;

            HeaderSummary = $"{_snapshot.WindowsEdition} {_snapshot.WindowsDisplayVersion} (Build {_snapshot.WindowsBuild}) · {_snapshot.CpuName} · {ByteSizeFormatter.Format(_snapshot.TotalRamBytes, lang)}";

            OverviewRows.Clear();
            OverviewRows.Add(new("Host Name", _snapshot.HostName));
            OverviewRows.Add(new("Operating System", $"{_snapshot.WindowsEdition} ({_snapshot.Architecture})"));
            OverviewRows.Add(new("Version / Build", $"{_snapshot.WindowsDisplayVersion} (Build {_snapshot.WindowsBuild})"));
            OverviewRows.Add(new("System Uptime", $"{(int)_snapshot.Uptime.TotalDays}d {_snapshot.Uptime.Hours}h {_snapshot.Uptime.Minutes}m"));
            OverviewRows.Add(new("Processor (CPU)", _snapshot.CpuName));
            OverviewRows.Add(new("Cores / Threads", $"{_snapshot.PhysicalCores} Cores / {_snapshot.LogicalProcessors} Logical Processors"));
            OverviewRows.Add(new("Max Clock Speed", $"{_snapshot.MaxClockMhz} MHz"));
            OverviewRows.Add(new("Physical Memory (RAM)", $"{ByteSizeFormatter.Format(_snapshot.TotalRamBytes, lang)} ({ByteSizeFormatter.Format(_snapshot.AvailableRamBytes, lang)} available)"));
            OverviewRows.Add(new("Memory Modules", _snapshot.RamDetails));

            MotherboardRows.Clear();
            MotherboardRows.Add(new("Motherboard Manufacturer", _snapshot.MotherboardManufacturer));
            MotherboardRows.Add(new("Motherboard Model", _snapshot.MotherboardProduct));
            MotherboardRows.Add(new("BIOS Vendor", _snapshot.BiosVendor));
            MotherboardRows.Add(new("BIOS Version", _snapshot.BiosVersion));

            Drives.Clear();
            foreach (var d in _snapshot.LogicalDrives) Drives.Add(d);

            Gpus.Clear();
            foreach (var g in _snapshot.Gpus) Gpus.Add(g);

            PhysicalDisks.Clear();
            foreach (var p in _snapshot.PhysicalDisks) PhysicalDisks.Add(p);

            NetworkAdapters.Clear();
            foreach (var n in _snapshot.NetworkAdapters) NetworkAdapters.Add(n);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CopySummary()
    {
        if (_snapshot is null) return;
        var sb = new StringBuilder();
        foreach (var r in OverviewRows)
            sb.AppendLine($"{r.Label}: {r.Value}");
        foreach (var r in MotherboardRows)
            sb.AppendLine($"{r.Label}: {r.Value}");
        Clipboard.SetText(sb.ToString());
        _dialog.ShowInfo(_loc["SysInfo.Title"], "System summary copied to clipboard.");
    }

    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        if (_snapshot is null) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"ClearPulse-SysInfo-{Environment.MachineName}.json",
            Filter = "JSON files (*.json)|*.json"
        };
        if (dlg.ShowDialog() != true) return;

        var json = JsonSerializer.Serialize(_snapshot, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(dlg.FileName, json);
        _dialog.ShowInfo(_loc["SysInfo.Title"], $"Saved report to {dlg.FileName}");
    }
}
