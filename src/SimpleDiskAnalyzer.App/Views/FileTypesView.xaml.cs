using System.Windows.Controls;
using System.Windows.Input;
using SimpleDiskAnalyzer.App.ViewModels;

namespace SimpleDiskAnalyzer.App.Views;

public partial class FileTypesView : UserControl
{
    public FileTypesView()
    {
        InitializeComponent();
    }

    private void ExtFilesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && ExtFilesGrid.SelectedItem is NodeRowViewModel row)
        {
            vm.JumpToFileLocation(row.Node);
        }
    }
}
