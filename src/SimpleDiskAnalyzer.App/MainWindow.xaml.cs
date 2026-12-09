using System.Windows;
using SimpleDiskAnalyzer.App.Controls;
using SimpleDiskAnalyzer.App.ViewModels;

namespace SimpleDiskAnalyzer.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    public SpaceSnifferTreemapControl TreemapControl => AnalyzerViewHost.Treemap;
}
