using Avalonia.Media;
using Monitaris.Desktop.Shared.Services;
using Monitaris.Desktop.Shared.Utilities;
using Monitaris.Shared.Models;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Shared.Reactive;
using Microsoft.Extensions.DependencyInjection;
using Monitaris.Desktop.UI.Controls.Dialogs;
using Monitaris.Desktop.Shared.Abstractions;

namespace Monitaris.Desktop.UI.ViewModels;

/// <summary>O que a janela principal mostra.</summary>
public enum MainViewState
{
    /// <summary>Preparando (antes de decidir o que mostrar).</summary>
    Loading,

    /// <summary>App baixado, sem agente: Instalar ou Apenas executar.</summary>
    Choice,

    /// <summary>Instalando o agente.</summary>
    Installing,

    /// <summary>Resultado da instalação.</summary>
    InstallResult,

    /// <summary>Sessão de suporte: código, técnicos conectados.</summary>
    Session,

    /// <summary>Sem servidor confiável: o app precisa ser baixado do painel.</summary>
    NoServer
}

public interface IMainViewViewModel : IBrandedViewModelBase
{
    IBrush AccentBrush { get; }
    IBrush AccentSoftBrush { get; }
    bool CanStartSessionAfterInstall { get; }
    AsyncRelayCommand CopyCodeCommand { get; }
    AsyncRelayCommand CopyInstallCommandCommand { get; }
    AsyncRelayCommand CopyLinkCommand { get; }
    string CopyFeedback { get; set; }
    string ConnectionStatus { get; set; }
    bool HasInstallCommand { get; }
    bool HasViewers { get; }
    ObservableCollection<PresenceEntry> PanelViewers { get; }
    bool HasPanelViewers { get; }
    string Host { get; }
    string InstallCommandText { get; set; }
    AsyncRelayCommand InstallAgentCommand { get; }
    string InstallMessage { get; set; }
    bool InstallSucceeded { get; set; }
    bool IsAgentInstalled { get; }
    bool IsChoiceVisible { get; }
    bool IsConnected { get; set; }
    bool IsInstallResultVisible { get; }
    bool IsInstallingVisible { get; }
    bool IsLoadingVisible { get; }
    bool IsNoServerVisible { get; }
    bool IsSessionVisible { get; }
    AsyncRelayCommand RemoveViewersCommand { get; }
    AsyncRelayCommand RunOnlyCommand { get; }
    IList<IViewer> SelectedViewers { get; }
    string ServerName { get; }
    string SessionCode { get; set; }
    ICommand ShowChoiceCommand { get; }
    MainViewState State { get; set; }
    ObservableCollection<IViewer> Viewers { get; }
    Task Init();
}

public class MainViewViewModel : BrandedViewModelBase, IMainViewViewModel
{
    private readonly IAppState _appState;
    private readonly IAgentInstaller _agentInstaller;
    private readonly IDesktopEnvironment _environment;
    private readonly IDialogProvider _dialogProvider;
    private readonly IDesktopHubConnection _hubConnection;
    private readonly IServiceProvider _serviceProvider;
    private IList<IViewer> _selectedViewers = new List<IViewer>();
    private bool _sessionStarted;
    private CancellationTokenSource? _copyFeedbackCts;

    public MainViewViewModel(
      IBrandingProvider brandingProvider,
      IUiDispatcher dispatcher,
      IAppState appState,
      IAgentInstaller agentInstaller,
      IDesktopHubConnection hubConnection,
      IServiceProvider serviceProvider,
      IDesktopEnvironment environmentHelper,
      IDialogProvider dialogProvider,
      ILogger<MainViewViewModel> logger)
      : base(brandingProvider, dispatcher, logger)
    {
        _appState = appState;
        _agentInstaller = agentInstaller;
        _hubConnection = hubConnection;
        _serviceProvider = serviceProvider;
        _environment = environmentHelper;
        _dialogProvider = dialogProvider;

        _appState.ViewerRemoved += ViewerRemoved;
        _appState.ViewerAdded += ViewerAdded;
        _appState.ScreenCastRequested += ScreenCastRequested;

        CopyCodeCommand = new AsyncRelayCommand(CopyCode, () => SessionCode.Any(char.IsDigit));
        CopyLinkCommand = new AsyncRelayCommand(CopyLink, () => SessionCode.Any(char.IsDigit));
        CopyInstallCommandCommand = new AsyncRelayCommand(CopyInstallCommand);
        InstallAgentCommand = new AsyncRelayCommand(InstallAgent);
        RunOnlyCommand = new AsyncRelayCommand(StartSession);
        RemoveViewersCommand = new AsyncRelayCommand(RemoveViewers, () => SelectedViewers.Any());
        ShowChoiceCommand = new RelayCommand(() => State = MainViewState.Choice);
        Viewers.CollectionChanged += (_, _) => NotifyPropertyChanged(nameof(HasViewers));
        PanelViewers.CollectionChanged += (_, _) =>
        {
            NotifyPropertyChanged(nameof(HasViewers));
            NotifyPropertyChanged(nameof(HasPanelViewers));
        };
    }

    /// <summary>Técnicos conectados pelo painel (outra cópia do app neste computador).</summary>
    public ObservableCollection<PresenceEntry> PanelViewers { get; } = new();

    public bool HasPanelViewers => PanelViewers.Count > 0;

    private bool _watchingPresence;

    /// <summary>A cada 2 segundos, confere quem está conectado pelas outras cópias do app.</summary>
    private void WatchPanelViewers()
    {
        if (_watchingPresence || _serviceProvider.GetService(typeof(ISessionPresence)) is not ISessionPresence presence)
        {
            return;
        }
        _watchingPresence = true;

        _ = Task.Run(async () =>
        {
            var token = _dispatcher.ApplicationExitingToken;
            while (!token.IsCancellationRequested)
            {
                var others = presence.ReadOthers();
                await _dispatcher.InvokeAsync(() =>
                {
                    if (!others.SequenceEqual(PanelViewers))
                    {
                        PanelViewers.Clear();
                        foreach (var entry in others)
                        {
                            PanelViewers.Add(entry);
                        }
                    }
                });
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        });
    }

    public IBrush AccentBrush => new SolidColorBrush(AccentColor());

    public IBrush AccentSoftBrush
    {
        get
        {
            var color = AccentColor();
            return new SolidColorBrush(new Color(0x22, color.R, color.G, color.B));
        }
    }

    public bool CanStartSessionAfterInstall => InstallSucceeded && !_sessionStarted;

    public AsyncRelayCommand CopyCodeCommand { get; }

    public string CopyFeedback
    {
        get => Get<string>() ?? string.Empty;
        set => Set(value);
    }

    public AsyncRelayCommand CopyInstallCommandCommand { get; }

    public AsyncRelayCommand CopyLinkCommand { get; }

    public string ConnectionStatus
    {
        get => Get<string>() ?? string.Empty;
        set => Set(value);
    }

    public bool HasInstallCommand => !string.IsNullOrWhiteSpace(InstallCommandText);

    public bool HasViewers => Viewers.Count > 0 || PanelViewers.Count > 0;

    public string Host => _appState.Host;

    public string InstallCommandText
    {
        get => Get<string>() ?? string.Empty;
        set
        {
            Set(value);
            NotifyPropertyChanged(nameof(HasInstallCommand));
        }
    }

    public AsyncRelayCommand InstallAgentCommand { get; }

    public string InstallMessage
    {
        get => Get<string>() ?? string.Empty;
        set => Set(value);
    }

    public bool InstallSucceeded
    {
        get => Get<bool>();
        set
        {
            Set(value);
            NotifyPropertyChanged(nameof(CanStartSessionAfterInstall));
        }
    }

    public bool IsAgentInstalled => TrustedServer.IsAgentRunning();

    public bool IsChoiceVisible => State == MainViewState.Choice;

    public bool IsConnected
    {
        get => Get<bool>();
        set => Set(value);
    }

    public bool IsInstallResultVisible => State == MainViewState.InstallResult;

    public bool IsInstallingVisible => State == MainViewState.Installing;

    public bool IsLoadingVisible => State == MainViewState.Loading;

    public bool IsNoServerVisible => State == MainViewState.NoServer;

    public bool IsSessionVisible => State == MainViewState.Session;

    public AsyncRelayCommand RemoveViewersCommand { get; }

    public AsyncRelayCommand RunOnlyCommand { get; }

    public IList<IViewer> SelectedViewers
    {
        get => _selectedViewers;
        set
        {
            _selectedViewers = value ?? new List<IViewer>();
            NotifyPropertyChanged();
            RemoveViewersCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Endereço do servidor sem "https://", para o usuário ver com quem está falando.</summary>
    public string ServerName =>
        Uri.TryCreate(Host, UriKind.Absolute, out var uri) ? uri.Authority : Host;

    public string SessionCode
    {
        get => Get<string>() ?? string.Empty;
        set
        {
            Set(value);
            CopyCodeCommand.NotifyCanExecuteChanged();
            CopyLinkCommand.NotifyCanExecuteChanged();
        }
    }

    public ICommand ShowChoiceCommand { get; }

    public MainViewState State
    {
        get => Get<MainViewState>();
        set
        {
            Set(value);
            NotifyPropertyChanged(nameof(IsLoadingVisible));
            NotifyPropertyChanged(nameof(IsChoiceVisible));
            NotifyPropertyChanged(nameof(IsInstallingVisible));
            NotifyPropertyChanged(nameof(IsInstallResultVisible));
            NotifyPropertyChanged(nameof(IsSessionVisible));
            NotifyPropertyChanged(nameof(IsNoServerVisible));
        }
    }

    public ObservableCollection<IViewer> Viewers { get; } = new();

    public async Task Init()
    {
        State = MainViewState.Loading;

        if (!TrustedServer.IsValidServer(_appState.Host))
        {
            State = MainViewState.NoServer;
            return;
        }

        // App baixado do painel: se o servidor já tem versão mais nova, troca o arquivo e reabre.
        if (_appState.ServerSource == TrustedServerSource.Embedded &&
            _serviceProvider.GetService(typeof(ISelfUpdater)) is ISelfUpdater selfUpdater &&
            await selfUpdater.UpdateIfNeeded())
        {
            _dispatcher.Shutdown();
            return;
        }


        // App baixado do painel num computador sem o agente (ou com o agente parado, por exemplo depois de
        // uma atualização que não terminou): o usuário escolhe, como no TeamViewer. Instalar repara.
        if (_appState.ServerSource == TrustedServerSource.Embedded &&
            !TrustedServer.IsAgentRunning() &&
            _agentInstaller.CanInstall)
        {
            State = MainViewState.Choice;
            return;
        }

        await StartSession();
    }

    private async Task StartSession()
    {
        if (_sessionStarted)
        {
            State = MainViewState.Session;
            return;
        }
        _sessionStarted = true;
        NotifyPropertyChanged(nameof(CanStartSessionAfterInstall));
        WatchPanelViewers();
        State = MainViewState.Session;
        SessionCode = "··· ··· ···";
        ConnectionStatus = "Conectando ao suporte...";

        // No Linux o app roda como o usuário; dependências só quando já está como root
        // (o instalador do agente instala tudo).
        if (OperatingSystem.IsLinux() && _environment.IsElevated)
        {
            await InstallLinuxDependencies();
        }

        _appState.Mode = Shared.Enums.AppMode.Attended;

        try
        {
            var result = await _hubConnection.Connect(TimeSpan.FromSeconds(10), _dispatcher.ApplicationExitingToken);

            if (result && _hubConnection.Connection is not null)
            {
                _hubConnection.Connection.Closed += async (ex) =>
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        Viewers.Clear();
                        IsConnected = false;
                        SessionCode = "··· ··· ···";
                        ConnectionStatus = "Sem conexão com o suporte. Feche e abra o app de novo.";
                    });
                };

                _hubConnection.Connection.Reconnecting += async (ex) =>
                {
                    await _dispatcher.InvokeAsync(() =>
                    {
                        Viewers.Clear();
                        IsConnected = false;
                        ConnectionStatus = "Reconectando...";
                    });
                };

                _hubConnection.Connection.Reconnected += async (id) =>
                {
                    await GetSessionID();
                };

                await GetSessionID();
                return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during initialization.");
        }

        IsConnected = false;
        SessionCode = "··· ··· ···";
        ConnectionStatus = $"Não foi possível conectar a {ServerName}. Verifique a internet e abra o app de novo.";
    }

    private async Task GetSessionID()
    {
        var sessionId = await _hubConnection.GetSessionID();
        await _hubConnection.SendAttendedSessionInfo(Environment.MachineName);

        var formatted = string.Join(' ', Enumerable.Range(0, (sessionId.Length + 2) / 3)
            .Select(i => sessionId.Substring(i * 3, Math.Min(3, sessionId.Length - i * 3))));

        await _dispatcher.InvokeAsync(() =>
        {
            SessionCode = formatted;
            IsConnected = true;
            ConnectionStatus = "Pronto. Passe este código ao técnico.";
        });
    }

    private async Task InstallAgent()
    {
        State = MainViewState.Installing;
        InstallCommandText = string.Empty;
        InstallSucceeded = false;

        var result = await _agentInstaller.Install(_dispatcher.ApplicationExitingToken);

        InstallMessage = result.Message;
        InstallCommandText = result.Command ?? string.Empty;
        InstallSucceeded = result.Outcome == AgentInstallOutcome.Installed;
        NotifyPropertyChanged(nameof(IsAgentInstalled));
        State = MainViewState.InstallResult;
    }

    private async Task CopyCode()
    {
        await CopyText(new string(SessionCode.Where(char.IsDigit).ToArray()), "Código copiado");
    }

    private async Task CopyLink()
    {
        var digits = new string(SessionCode.Where(char.IsDigit).ToArray());
        await CopyText($"{Host.TrimEnd('/')}/Viewer?sessionId={digits}", "Link copiado");
    }

    private async Task CopyInstallCommand()
    {
        await CopyText(InstallCommandText, "Comando copiado");
    }

    private async Task CopyText(string text, string feedback)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // A área de transferência própria do app (no Windows, direto pela API do sistema) funciona
        // em qualquer modo; a do Avalonia às vezes não gravava nada e o botão não dava sinal.
        try
        {
            if (_serviceProvider.GetService(typeof(IClipboardService)) is IClipboardService clipboard)
            {
                await clipboard.SetText(text);
            }
            else if (_dispatcher?.Clipboard is { } avaloniaClipboard)
            {
                await avaloniaClipboard.SetTextAsync(text);
            }
            else
            {
                feedback = "Não foi possível copiar";
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not copy to the clipboard.");
            feedback = "Não foi possível copiar";
        }

        _copyFeedbackCts?.Cancel();
        var cts = _copyFeedbackCts = new CancellationTokenSource();
        CopyFeedback = feedback;
        try
        {
            await Task.Delay(2000, cts.Token);
            CopyFeedback = string.Empty;
        }
        catch (OperationCanceledException)
        {
            // Outra cópia trocou o aviso.
        }
    }

    /// <summary>Botão "Desconectar" de cada técnico na lista.</summary>
    public async Task DisconnectViewer(IViewer viewer)
    {
        await _hubConnection.DisconnectViewer(viewer, true);
    }

    private async Task RemoveViewers()
    {
        foreach (var viewer in SelectedViewers.ToList())
        {
            await _hubConnection.DisconnectViewer(viewer, true);
        }
    }

    private Color AccentColor()
    {
        try
        {
            return Color.Parse(BrandingTexts.AccentColor(CurrentBranding));
        }
        catch
        {
            return Color.Parse("#4F46E5");
        }
    }

    private async Task InstallLinuxDependencies()
    {
        try
        {
            // Já é root aqui: sem sudo e sem shell, um pacote por argumento.
            var psi = new ProcessStartInfo("apt-get")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in new[] { "-y", "install", "libx11-dev", "libxrandr-dev", "libc6-dev", "libxtst-dev", "xclip" })
            {
                psi.ArgumentList.Add(arg);
            }
            await Task.Run(() => Process.Start(psi)?.WaitForExit(120_000));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to install dependencies.");
        }
    }

    private async void ScreenCastRequested(object? sender, ScreenCastRequest screenCastRequest)
    {
        // Se o técnico desistir (fechar a aba ou cancelar) antes da resposta, o pedido some da tela.
        using var viewerGone = new CancellationTokenSource();
        void OnViewerGone(object? _, string viewerId)
        {
            if (viewerId == screenCastRequest.ViewerId)
            {
                try
                {
                    viewerGone.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        _appState.ViewerGone += OnViewerGone;
        try
        {
            if (_appState.IsViewerGone(screenCastRequest.ViewerId))
            {
                return;
            }

            var result = await _dialogProvider.Show(
                $"{screenCastRequest.RequesterName} quer ver e controlar este computador. Permitir?",
                "Pedido de conexão",
                MessageBoxType.YesNo,
                viewerGone.Token);

            if (viewerGone.IsCancellationRequested)
            {
                _logger.LogInformation("Connection request from {name} closed: the technician left before an answer.", screenCastRequest.RequesterName);
                return;
            }

            if (result == MessageBoxResult.Yes && _appState.IsViewerGone(screenCastRequest.ViewerId))
            {
                await _dialogProvider.Show(
                    $"{screenCastRequest.RequesterName} já fechou o pedido de conexão.",
                    "Pedido de conexão",
                    MessageBoxType.OK);
            }
            else if (result == MessageBoxResult.Yes)
            {
                using var screenCaster = _serviceProvider.GetRequiredService<IScreenCaster>();
                await screenCaster.BeginScreenCasting(screenCastRequest);
            }
            else
            {
                await _hubConnection.SendConnectionRequestDenied(screenCastRequest.ViewerId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while handling a screen cast request.");
        }
        finally
        {
            _appState.ViewerGone -= OnViewerGone;
        }
    }

    private async void ViewerAdded(object? sender, IViewer viewer)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            Viewers.Add(viewer);
            ConnectionStatus = $"{viewer.Name} está conectado.";
        });
    }

    private async void ViewerRemoved(object? sender, string viewerID)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            var viewer = Viewers.FirstOrDefault(x => x.ViewerConnectionId == viewerID);
            if (viewer != null)
            {
                Viewers.Remove(viewer);
            }
            if (Viewers.Count == 0 && IsConnected)
            {
                ConnectionStatus = "Pronto. Passe este código ao técnico.";
            }
        });
    }
}
