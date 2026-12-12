using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SimpleDiskAnalyzer.App.Controls;
using SimpleDiskAnalyzer.App.ViewModels;
using SimpleDiskAnalyzer.Core.Layout;
using SimpleDiskAnalyzer.Core.Models;

namespace SimpleDiskAnalyzer.App.Views;

public partial class AnalyzerView : UserControl
{
    public AnalyzerView()
    {
        InitializeComponent();
        DataContextChanged += AnalyzerView_DataContextChanged;
    }

    public SpaceSnifferTreemapControl Treemap => TreemapControl;

    private void AnalyzerView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MainViewModel oldVm)
        {
            oldVm.PropertyChanged -= Vm_PropertyChanged;
        }
        if (e.NewValue is MainViewModel newVm)
        {
            newVm.PropertyChanged += Vm_PropertyChanged;
            UpdateGridColumns(newVm.ViewMode);
        }
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MainViewModel vm && e.PropertyName == nameof(MainViewModel.ViewMode))
        {
            UpdateGridColumns(vm.ViewMode);
        }
    }

    private void UpdateGridColumns(AnalyzerViewMode mode)
    {
        switch (mode)
        {
            case AnalyzerViewMode.Split:
                MapColumn.Width = new GridLength(1.25, GridUnitType.Star);
                SplitterColumn.Width = new GridLength(8);
                ListColumn.Width = new GridLength(1, GridUnitType.Star);
                break;
            case AnalyzerViewMode.MapOnly:
                MapColumn.Width = new GridLength(1, GridUnitType.Star);
                SplitterColumn.Width = new GridLength(0);
                ListColumn.Width = new GridLength(0);
                break;
            case AnalyzerViewMode.ListOnly:
            case AnalyzerViewMode.LargestFiles:
                MapColumn.Width = new GridLength(0);
                SplitterColumn.Width = new GridLength(0);
                ListColumn.Width = new GridLength(1, GridUnitType.Star);
                break;
        }
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void TreemapControl_NodeActivated(object? sender, FileSystemNode node)
        => Vm?.NavigateToDirectory(node, pushHistory: true);

    private void TreemapControl_OthersGroupActivated(object? sender, TreemapRect rect)
        => Vm?.InspectOthersGroup(rect);

    private void TreemapControl_ShowAllInListRequested(object? sender, FileSystemNode? parentDirectory)
        => Vm?.ShowAllDirectoryItems(parentDirectory);

    private void TreemapControl_NavigateUpRequested(object? sender, EventArgs e)
        => Vm?.NavigateUp();

    private void TreemapControl_NavigateBackRequested(object? sender, EventArgs e)
        => Vm?.NavigateBack();

    private void TreemapControl_RevealInExplorerRequested(object? sender, FileSystemNode node)
        => Vm?.RevealInExplorer(node);

    private void TreemapControl_CopyPathRequested(object? sender, FileSystemNode node)
        => Vm?.CopyNodePath(node);

    private void TreemapControl_RecycleBinDeleteRequested(object? sender, FileSystemNode node)
        => Vm?.MoveNodeToRecycleBin(node);

    private void ItemsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null || ItemsGrid.SelectedItem is not NodeRowViewModel row)
        {
            return;
        }

        if (row.Node.IsDirectory)
        {
            Vm.NavigateToDirectory(row.Node, pushHistory: true);
        }
        else if (!Vm.IsSnapshotMode)
        {
            Vm.RevealInExplorer(row.Node);
        }
    }

    private void RowContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var row = ItemsGrid.SelectedItem as NodeRowViewModel;
        bool hasRow = row is not null;
        bool isLive = Vm is not null && !Vm.IsSnapshotMode;

        CtxZoomIn.Visibility = (hasRow && row!.IsDirectory) ? Visibility.Visible : Visibility.Collapsed;
        CtxCopyPath.IsEnabled = hasRow;
        CtxReveal.Visibility = (hasRow && isLive) ? Visibility.Visible : Visibility.Collapsed;
        CtxDeleteSep.Visibility = (hasRow && isLive) ? Visibility.Visible : Visibility.Collapsed;
        CtxDelete.Visibility = (hasRow && isLive) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CtxZoomIn_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is NodeRowViewModel row && row.IsDirectory)
        {
            Vm?.NavigateToDirectory(row.Node, pushHistory: true);
        }
    }

    private void CtxCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is NodeRowViewModel row)
        {
            Vm?.CopyNodePath(row.Node);
        }
    }

    private void CtxReveal_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is NodeRowViewModel row)
        {
            Vm?.RevealInExplorer(row.Node);
        }
    }

    private void CtxDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsGrid.SelectedItem is NodeRowViewModel row)
        {
            Vm?.MoveNodeToRecycleBin(row.Node);
        }
    }
}
