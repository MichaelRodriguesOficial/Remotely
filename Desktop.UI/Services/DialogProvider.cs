using Remotely.Desktop.UI.Controls.Dialogs;

namespace Remotely.Desktop.UI.Services;

public interface IDialogProvider
{
    /// <param name="cancellationToken">Cancelado: a janela fecha sozinha e o resultado é Cancel.</param>
    Task<MessageBoxResult> Show(string message, string caption, MessageBoxType type, CancellationToken cancellationToken = default);
}

internal class DialogProvider : IDialogProvider
{
    public async Task<MessageBoxResult> Show(string message, string caption, MessageBoxType type, CancellationToken cancellationToken = default)
    {
        return await MessageBox.Show(message, caption, type, cancellationToken);
    }
}
