using Avalonia.Controls;
using Remotely.Desktop.Shared;
using Remotely.Desktop.Shared.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Remotely.Desktop.UI.Views;
public partial class MainView : UserControl
{
    public MainView()
    {
        if (!Design.IsDesignMode)
        {
            DataContext = StaticServiceProvider.Instance?.GetService<IMainViewViewModel>();
        }

        InitializeComponent();
        Loaded += MainView_Loaded;
    }

    private async void DisconnectViewer_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is MainViewViewModel viewModel &&
            sender is Button { DataContext: IViewer viewer })
        {
            await viewModel.DisconnectViewer(viewer);
        }
    }

    private async void MainView_Loaded(object? sender, System.EventArgs e)
    {
        if (DataContext is MainViewViewModel viewModel)
        {
            await viewModel.Init();
        }
    }
}
