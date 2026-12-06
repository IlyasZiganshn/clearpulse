using System.Windows;
using ClearPulse.App.Helpers;
using ClearPulse.Core.Models;

namespace ClearPulse.App.Controls;

public partial class ConfirmationDialog : Window
{
    public ConfirmationDialog(ConfirmationRequest request)
    {
        InitializeComponent();
        var loc = LocBridge.Service;
        Title = request.Title;
        TitleText.Text = request.Title;
        MessageText.Text = request.Message;
        RiskBadgeControl.Risk = request.Risk;

        CancelBtn.Content = loc?["Common.Cancel"] ?? "Cancel";
        ConfirmBtn.Content = request.ConfirmButtonText;

        if (request.Risk == RiskLevel.Advanced && request.IsDestructive)
            ConfirmBtn.Style = (Style)FindResource("DangerButtonStyle");

        if (!string.IsNullOrWhiteSpace(request.BackupNote))
        {
            BackupBanner.Visibility = Visibility.Visible;
            BackupNoteText.Text = request.BackupNote;
        }

        if (request.PreviewItems.Count > 0)
        {
            PreviewContainer.Visibility = Visibility.Visible;
            PreviewList.ItemsSource = request.PreviewItems.Take(50).ToList();
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
