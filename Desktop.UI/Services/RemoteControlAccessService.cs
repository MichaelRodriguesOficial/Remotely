using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Shared.Enums;
using Microsoft.Extensions.Logging;

namespace Monitaris.Desktop.UI.Services;

public class RemoteControlAccessService : IRemoteControlAccessService
{
    private readonly IViewModelFactory _viewModelFactory;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<RemoteControlAccessService> _logger;
    private volatile int _promptCount = 0;

    public RemoteControlAccessService(
        IViewModelFactory viewModelFactory,
        IUiDispatcher dispatcher,
        ILogger<RemoteControlAccessService> logger)
    {
        _viewModelFactory = viewModelFactory;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    public bool IsPromptOpen => _promptCount > 0;

    public async Task<PromptForAccessResult> PromptForAccess(
        string requesterName,
        string organizationName,
        int autoAcceptSeconds = 0,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return PromptForAccessResult.Canceled;
        }

        return await _dispatcher.InvokeAsync(async () =>
        {
            try
            {
                Interlocked.Increment(ref _promptCount);
                var viewModel = _viewModelFactory.CreatePromptForAccessViewModel(requesterName, organizationName, autoAcceptSeconds);
                var promptWindow = new PromptForAccessWindow()
                {
                    DataContext = viewModel
                };

                var timeout = autoAcceptSeconds > 0 ? TimeSpan.FromSeconds(autoAcceptSeconds) : TimeSpan.FromMinutes(1);

                // O técnico fechou a janela de conexão: o pedido some da tela do usuário.
                using var cancelRegistration = cancellationToken.Register(() =>
                    _dispatcher.Post(() => promptWindow.Close()));

                var result = await _dispatcher.Show(promptWindow, timeout);

                if (cancellationToken.IsCancellationRequested)
                {
                    return PromptForAccessResult.Canceled;
                }

                if (!result)
                {
                    // Ninguém respondeu: no modo "perguntar e aceitar sozinho", a sessão começa.
                    return autoAcceptSeconds > 0
                        ? PromptForAccessResult.Accepted
                        : PromptForAccessResult.TimedOut;
                }
                
                return viewModel.PromptResult ?
                    PromptForAccessResult.Accepted :
                    PromptForAccessResult.Denied;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while prompting for remote control access.");
                return PromptForAccessResult.Error;
            }
            finally
            {
                Interlocked.Decrement(ref _promptCount);
            }
        });
    }
}
