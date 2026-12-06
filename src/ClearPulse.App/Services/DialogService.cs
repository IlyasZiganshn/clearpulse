using System.Windows;
using ClearPulse.App.Controls;
using ClearPulse.Core.Models;
using Microsoft.Win32;

namespace ClearPulse.App.Services;

public interface IDialogService
{
    bool Confirm(ConfirmationRequest request);
    void ShowInfo(string title, string message);
    void ShowError(string title, string message);
    string? PickFolder(string title);
}

public sealed class DialogService : IDialogService
{
    public bool Confirm(ConfirmationRequest request)
    {
        var dialog = new ConfirmationDialog(request);
        if (Application.Current?.MainWindow is { IsVisible: true } owner)
            dialog.Owner = owner;

        return dialog.ShowDialog() == true;
    }

    public void ShowInfo(string title, string message)
    {
        MessageBox.Show(Application.Current?.MainWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowError(string title, string message)
    {
        MessageBox.Show(Application.Current?.MainWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public string? PickFolder(string title)
    {
        var dlg = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }
}
