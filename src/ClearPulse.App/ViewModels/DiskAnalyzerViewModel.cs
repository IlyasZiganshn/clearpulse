using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClearPulse.App.Services;
using ClearPulse.Core.Helpers;
using ClearPulse.Core.Interfaces;
using ClearPulse.Core.Models;
using ClearPulse.Core.Safety;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClearPulse.App.ViewModels;

public sealed partial class DiskAnalyzerViewModel : ObservableObject
{
    private readonly IDiskAnalyzerService _disk;
    private readonly IFileOperationService _fileOps;
    private readonly IProtectedPathGuard _guard;
    private readonly IOperationHistoryService _history;
    private readonly ILocalizationService _loc;
    private readonly IDialogService _dialog;
    private readonly Stack<DiskNode> _historyStack = new();
    private CancellationTokenSource? _cts;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _selectedDrivePath = string.Empty;
    [ObservableProperty] private string _currentFolderPath = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private int _selectedViewTab; // 0 = Folder Contents, 1 = Largest Files
    [ObservableProperty] private DiskNode? _currentNode;
    [ObservableProperty] private DiskNode? _selectedRow;

    public ObservableCollection<string> AvailableRoots { get; } = [];
    public ObservableCollection<DiskNode> CurrentChildren { get; } = [];
    public ObservableCollection<DiskNode> LargestFiles { get; } = [];
    public ObservableCollection<FileTypeDistributionItem> Distribution { get; } = [];

    public DiskAnalyzerViewModel(
        IDiskAnalyzerService disk,
        IFileOperationService fileOps,
        IProtectedPathGuard guard,
        IOperationHistoryService history,
        ILocalizationService loc,
        IDialogService dialog)
    {
        _disk = disk;
        _fileOps = fileOps;
        _guard = guard;
        _history = history;
        _loc = loc;
        _dialog = dialog;

        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
            AvailableRoots.Add(d.Name);

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile))
            AvailableRoots.Insert(0, userProfile);

        SelectedDrivePath = AvailableRoots.FirstOrDefault() ?? @"C:\";
    }

    [RelayCommand]
    private void PickCustomFolder()
    {
        var folder = _dialog.PickFolder(_loc["Disk.Title"]);
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (!AvailableRoots.Contains(folder, StringComparer.OrdinalIgnoreCase))
            AvailableRoots.Insert(0, folder);
        SelectedDrivePath = folder;
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedDrivePath) || !Directory.Exists(SelectedDrivePath))
            return;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsBusy = true;
        _historyStack.Clear();
        CurrentChildren.Clear();
        LargestFiles.Clear();
        Distribution.Clear();

        try
        {
            var progress = new Progress<(int FilesScanned, string CurrentFolder)>(p =>
                StatusMessage = $"{p.FilesScanned:N0} files · {p.CurrentFolder}");

            var res = await _disk.AnalyzeAsync(SelectedDrivePath, progress, _cts.Token);
            foreach (var d in res.Distribution)
                Distribution.Add(d);
            foreach (var lf in res.LargestFiles)
                LargestFiles.Add(lf);

            SetCurrentNode(res.RootNode, pushHistory: false);
            StatusMessage = $"{res.TotalFiles:N0} files analyzed in {res.Duration.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)}s · Total: {ByteSizeFormatter.Format(res.RootNode.SizeBytes, _loc.CurrentLanguageCode)}";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = _loc["Common.Cancel"];
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_loc["Disk.Title"], ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void DrillDown(DiskNode? node)
    {
        if (node is null || !node.IsDirectory) return;
        SetCurrentNode(node, pushHistory: true);
    }

    [RelayCommand]
    private void UpOneLevel()
    {
        if (_historyStack.Count == 0) return;
        var prev = _historyStack.Pop();
        SetCurrentNode(prev, pushHistory: false);
    }

    [RelayCommand]
    private void OpenInExplorer(DiskNode? node)
    {
        var target = node ?? SelectedRow;
        if (target is null) return;
        if (Directory.Exists(target.FullPath))
            Process.Start(new ProcessStartInfo("explorer.exe", target.FullPath) { UseShellExecute = true });
        else if (File.Exists(target.FullPath))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{target.FullPath}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private async Task SendToRecycleBinAsync(DiskNode? node)
    {
        var target = node ?? SelectedRow;
        if (target is null) return;

        if (_guard.IsPathProtectedForDirectDelete(target.FullPath))
        {
            _dialog.ShowError(_loc["Disk.Title"], $"Blocked: '{target.FullPath}' is a protected Windows system location.");
            return;
        }

        var confirmed = _dialog.Confirm(new ConfirmationRequest(
            _loc["Disk.SendToRecycle"],
            $"Move '{target.Name}' ({ByteSizeFormatter.Format(target.SizeBytes, _loc.CurrentLanguageCode)}) to the Recycle Bin?",
            _loc["Disk.SendToRecycle"],
            RiskLevel.Review,
            [target.FullPath],
            IsDestructive: true));

        if (!confirmed) return;

        string? err = null;
        var ok = await Task.Run(() => _fileOps.MoveToRecycleBin(target.FullPath, out err));
        if (ok)
        {
            CurrentChildren.Remove(target);
            LargestFiles.Remove(target);
            if (target.IsDirectory)
            {
                var prefix = target.FullPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                for (var i = LargestFiles.Count - 1; i >= 0; i--)
                {
                    if (LargestFiles[i].FullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        LargestFiles.RemoveAt(i);
                }
            }
            CurrentNode?.Children.Remove(target);

            await _history.RecordAsync(new OperationLogEntry(
                Guid.NewGuid().ToString("N")[..10],
                DateTime.UtcNow,
                "Disk Analyzer",
                "Move to Recycle Bin",
                target.FullPath,
                target.SizeBytes,
                true), CancellationToken.None);

            StatusMessage = $"Moved '{target.Name}' ({ByteSizeFormatter.Format(target.SizeBytes, _loc.CurrentLanguageCode)}) to Recycle Bin.";
        }
        else
        {
            _dialog.ShowError(_loc["Disk.Title"], err ?? "Failed to move item to Recycle Bin.");
        }
    }

    private void SetCurrentNode(DiskNode node, bool pushHistory)
    {
        if (pushHistory && CurrentNode is not null)
            _historyStack.Push(CurrentNode);

        CurrentNode = node;
        CurrentFolderPath = node.FullPath;
        CurrentChildren.Clear();
        foreach (var child in node.Children.Take(1000))
            CurrentChildren.Add(child);
    }
}
