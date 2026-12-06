using System.Windows.Controls;
using System.Windows.Input;
using ClearPulse.App.ViewModels;
using ClearPulse.Core.Models;

namespace ClearPulse.App.Views;

public partial class DiskAnalyzerView : UserControl
{
    public DiskAnalyzerView() => InitializeComponent();

    private void Treemap_NodeClicked(object? sender, DiskNode node)
    {
        if (DataContext is DiskAnalyzerViewModel vm)
            vm.DrillDownCommand.Execute(node);
    }

    private void FolderGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is DiskAnalyzerViewModel vm && vm.SelectedRow is { IsDirectory: true } dir)
            vm.DrillDownCommand.Execute(dir);
    }
}
