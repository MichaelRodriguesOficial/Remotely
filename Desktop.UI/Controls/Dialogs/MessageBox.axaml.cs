using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CommunityToolkit.Diagnostics;
using Monitaris.Desktop.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Monitaris.Desktop.UI.Controls.Dialogs;

public partial class MessageBox : Window
{
    public MessageBox()
    {
        InitializeComponent();
        // Sem barra de título: arrasta pelo próprio cartão.
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };
    }

    public static async Task<MessageBoxResult> Show(string message, string caption, MessageBoxType type, CancellationToken cancellationToken = default)
    {
        Guard.IsNotNull(StaticServiceProvider.Instance, nameof(StaticServiceProvider.Instance));

        var dispatcher = StaticServiceProvider.Instance.GetRequiredService<IUiDispatcher>();

        return await dispatcher.InvokeAsync(async () =>
        {
            var viewModel = StaticServiceProvider.Instance.GetRequiredService<IMessageBoxViewModel>();
            var messageBox = new MessageBox()
            {
                DataContext = viewModel
            };
            viewModel.Caption = caption;
            viewModel.Message = message;

            switch (type)
            {
                case MessageBoxType.OK:
                    viewModel.IsOkButtonVisible = true;
                    break;
                case MessageBoxType.YesNo:
                    viewModel.AreYesNoButtonsVisible = true;
                    break;
                default:
                    break;
            }

            // Ex.: o técnico desistiu antes de o usuário responder: o pedido some da tela.
            using var registration = cancellationToken.Register(() =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    viewModel.Result = MessageBoxResult.Cancel;
                    messageBox.Close();
                }));

            if (cancellationToken.IsCancellationRequested)
            {
                return MessageBoxResult.Cancel;
            }

            await dispatcher.ShowDialog(messageBox);

            return cancellationToken.IsCancellationRequested ? MessageBoxResult.Cancel : viewModel.Result;
        });
    }
}