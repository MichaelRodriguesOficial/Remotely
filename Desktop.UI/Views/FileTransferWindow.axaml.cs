using Avalonia;
using Avalonia.Controls;

namespace Monitaris.Desktop.UI.Views;

public partial class FileTransferWindow : Window
{
    public FileTransferWindow()
    {
        InitializeComponent();
        Monitaris.Desktop.UI.Services.WindowPlacement.KeepBottomRight(this);
    }

    public IFileTransferWindowViewModel? ViewModel => DataContext as IFileTransferWindowViewModel;

}
