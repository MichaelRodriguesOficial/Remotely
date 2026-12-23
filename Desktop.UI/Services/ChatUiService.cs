using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Desktop.Shared.Services;
using Monitaris.Desktop.UI.Controls.Dialogs;
using Monitaris.Shared.Models;
using Monitaris.Shared.Models.Dtos;
using System.ComponentModel;
using Monitaris.Shared.Protocol;

namespace Monitaris.Desktop.UI.Services;

public class ChatUiService : IChatUiService
{
    private readonly IUiDispatcher _dispatcher;
    private readonly IViewModelFactory _viewModelFactory;
    private readonly ISessionChat _sessionChat;
    private readonly ILogger<ChatUiService> _logger;

    private ChatWindowViewModel? _pipeViewModel;
    private PipeChatChannel? _pipeChannel;
    private ChatWindow? _sessionWindow;
    private ChatWindowViewModel? _sessionViewModel;
    private int _unread;
    private string? _preview;
    private string? _typingPreview;
    private System.Threading.Timer? _typingTimer;
    private SessionChatState? _lastState;
    private Window? _followedPanel;

    public ChatUiService(
        IUiDispatcher dispatcher,
        IViewModelFactory viewModelFactory,
        ISessionChat sessionChat,
        ILogger<ChatUiService> logger)
    {
        _dispatcher = dispatcher;
        _viewModelFactory = viewModelFactory;
        _sessionChat = sessionChat;
        _logger = logger;
    }

    public event EventHandler? ChatWindowClosed;

    public event EventHandler<SessionChatState>? SessionChatChanged;

    // ---------- Chat avulso ----------

    public void ShowChatWindow(string organizationName, StreamWriter writer)
    {
        _dispatcher.Post(() =>
        {
            (_pipeViewModel, _pipeChannel) = _viewModelFactory.CreatePipeChatViewModel(organizationName, writer);
            var chatWindow = new ChatWindow
            {
                DataContext = _pipeViewModel,
                ExitOnClose = true
            };
            chatWindow.Closing += ChatWindow_Closing;
            WindowPlacement.KeepBottomRight(chatWindow);
            _dispatcher.ShowMainWindow(chatWindow);
        });
    }

    public async Task ReceiveChat(ChatMessage chatMessage)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            if (_pipeViewModel is null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(chatMessage.FileToken) && _pipeChannel is not null)
            {
                _pipeChannel.FileToken = chatMessage.FileToken;
            }

            if (chatMessage.Disconnected)
            {
                _pipeViewModel.AddSystem("O técnico saiu do chat. Você pode fechar esta janela.");
                return;
            }

            switch (chatMessage.Kind)
            {
                case ChatKinds.Typing:
                    _pipeViewModel.ShowTyping(chatMessage.SenderName);
                    break;
                case ChatKinds.Read:
                    _pipeViewModel.MarkReadUpTo(chatMessage.Message);
                    break;
                default:
                    _pipeViewModel.AddIncoming(new ChatMessageDto
                    {
                        Id = chatMessage.Id,
                        SenderName = chatMessage.SenderName,
                        Text = chatMessage.Message,
                        Timestamp = chatMessage.Timestamp.ToString("O"),
                        Attachments = chatMessage.Attachments ?? []
                    }, chatMessage.SenderName);
                    break;
            }
        });
    }

    // ---------- Chat da sessão ----------

    public async Task ReceiveSessionMessage(ChatMessageDto message, string viewerName)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            var window = EnsureSessionWindow(viewerName);
            var sender = string.IsNullOrWhiteSpace(message.SenderName) ? viewerName : message.SenderName;
            _sessionViewModel!.AddIncoming(message, sender);

            var wasVisible = window.IsVisible;
            if (!wasVisible)
            {
                // Aparece na frente, sem tirar o foco do que o usuário está digitando.
                ShowSessionWindow(window, activate: false);
            }

            if (window.IsActive)
            {
                _sessionViewModel.MarkRead();
                return;
            }

            window.Topmost = true;
            window.Topmost = false;
            _unread++;
            // Com o chat aberto a mensagem já está à vista: o painel só mostra o número no botão Chat,
            // sem repetir o texto (e sem crescer por cima do chat).
            _preview = window.IsVisible ? null : $"{sender}: {Preview(message)}";
            PublishState();
        });
    }

    public void ReceiveSessionTyping(string senderName)
    {
        _dispatcher.Post(() =>
        {
            _sessionViewModel?.ShowTyping(senderName);
            if (_sessionWindow?.IsVisible != true && _unread == 0)
            {
                _typingPreview = $"{(string.IsNullOrWhiteSpace(senderName) ? _sessionChat.TechnicianName : senderName)} está digitando...";
                PublishState();
                _typingTimer?.Dispose();
                _typingTimer = new System.Threading.Timer(_ => _dispatcher.Post(() =>
                {
                    _typingPreview = null;
                    PublishState();
                }), null, ChatLimits.TypingVisibleFor, System.Threading.Timeout.InfiniteTimeSpan);
            }
        });
    }

    public void ReceiveSessionRead(string messageId)
    {
        _dispatcher.Post(() => _sessionViewModel?.MarkReadUpTo(messageId));
    }

    public void OpenSessionChat()
    {
        _dispatcher.Post(() => ShowSessionWindow(EnsureSessionWindow(_sessionChat.TechnicianName), activate: true));
    }

    public void ToggleSessionChat()
    {
        _dispatcher.Post(() =>
        {
            if (_sessionWindow?.IsVisible == true && _unread == 0)
            {
                HideSessionWindow();
                return;
            }
            ShowSessionWindow(EnsureSessionWindow(_sessionChat.TechnicianName), activate: true);
        });
    }

    private void HideSessionWindow()
    {
        if (_sessionWindow is null)
        {
            return;
        }
        _sessionWindow.Hide();
        // Ao abrir de novo, o chat volta a ficar junto do painel.
        _sessionWindow.UserMoved = false;
        PublishState();
    }

    private void ShowSessionWindow(ChatWindow window, bool activate)
    {
        FollowPanel();
        if (!window.IsVisible)
        {
            DockToPanel(window);
        }
        window.ShowActivated = activate;
        window.Show();
        if (activate)
        {
            window.Activate();
            _unread = 0;
            _preview = null;
            _sessionViewModel?.MarkRead();
        }
        _typingPreview = null;
        PublishState();
    }

    /// <summary>
    /// O chat acompanha o painel: quando o painel muda de lugar ou de tamanho (abre a confirmação,
    /// é recolhido, o usuário arrasta), o chat vai junto, a menos que o usuário tenha arrastado o chat.
    /// </summary>
    private void FollowPanel()
    {
        var panel = _dispatcher.MainWindow;
        if (panel is null || ReferenceEquals(panel, _followedPanel) || ReferenceEquals(panel, _sessionWindow))
        {
            return;
        }
        _followedPanel = panel;
        panel.PositionChanged += (_, _) => Redock();
        panel.SizeChanged += (_, _) => Redock();
    }

    private void Redock()
    {
        if (_sessionWindow is { IsVisible: true, UserMoved: false } window)
        {
            DockToPanel(window);
        }
    }

    /// <summary>
    /// Encaixa o chat no painel da sessão: mesma largura e mesma borda direita, logo acima dele,
    /// com o mesmo espaço que separa o painel do canto da tela. A altura usa o espaço que houver
    /// (entre 300 e 520). Painel recolhido na lateral: o chat fica ao lado da aba.
    /// </summary>
    private void DockToPanel(ChatWindow window)
    {
        var panel = _dispatcher.MainWindow;
        if (ReferenceEquals(panel, window))
        {
            panel = null;
        }
        var screen = panel?.Screens.ScreenFromPoint(panel.Position) ?? window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        if (screen is null)
        {
            return;
        }

        const double MinHeight = 300;
        const double MaxHeight = 520;
        // As duas janelas têm 8 px de margem transparente em volta do cartão (para a sombra).
        const double CardMargin = 8;
        const double Gap = 8;

        var scaling = screen.Scaling > 0 ? screen.Scaling : 1;
        var area = screen.WorkingArea;
        int Px(double value) => (int)Math.Round(value * scaling);

        var width = Px(window.Width);
        double height;
        int x;
        int y;

        // Sem gerenciador de janelas (alguns Linux) FrameSize vem nulo: usa o tamanho do conteúdo.
        var panelSize = panel?.FrameSize ?? panel?.ClientSize ?? default;
        if (panel is { IsVisible: true } && panelSize.Width > 0)
        {
            var panelWidth = Px(panelSize.Width);
            var panelHeight = Px(panelSize.Height);
            var collapsed = panelSize.Width < 120;

            if (collapsed)
            {
                // Aba na borda direita: o chat fica à esquerda dela, encostado embaixo.
                height = Math.Clamp((area.Height / scaling) - 24, MinHeight, MaxHeight);
                x = panel.Position.X - width + Px(CardMargin) - Px(Gap);
                y = area.Bottom - Px(height) - Px(12) + Px(CardMargin);
            }
            else
            {
                // Espaço livre acima do painel (o cartão do chat termina 8 px acima do cartão do painel).
                var above = (panel.Position.Y - area.Y) / scaling + CardMargin - Gap;
                var below = (area.Bottom - (panel.Position.Y + panelHeight)) / scaling + CardMargin - Gap;
                x = panel.Position.X + panelWidth - width;

                if (above >= MinHeight || above >= below)
                {
                    height = window.UserResized ? Math.Min(window.Height, Math.Max(MinHeight, above)) : Math.Clamp(above, MinHeight, MaxHeight);
                    y = panel.Position.Y + Px(CardMargin) - Px(Gap) - Px(height) + Px(CardMargin);
                }
                else
                {
                    // Painel arrastado para o alto da tela: o chat vai para baixo dele.
                    height = window.UserResized ? Math.Min(window.Height, Math.Max(MinHeight, below)) : Math.Clamp(below, MinHeight, MaxHeight);
                    y = panel.Position.Y + panelHeight - Px(CardMargin) + Px(Gap) - Px(CardMargin);
                }
            }
        }
        else
        {
            height = window.UserResized ? window.Height : Math.Clamp((area.Height / scaling) - 24, MinHeight, MaxHeight);
            x = area.Right - width - Px(12) + Px(CardMargin);
            y = area.Bottom - Px(height) - Px(12) + Px(CardMargin);
        }

        if (Math.Abs(window.Height - height) > 0.5)
        {
            window.Height = height;
        }
        var pixelHeight = Px(height);
        x = Math.Clamp(x, area.X, Math.Max(area.X, area.Right - width));
        y = Math.Clamp(y, area.Y, Math.Max(area.Y, area.Bottom - pixelHeight));
        var position = new Avalonia.PixelPoint(x, y);
        if (window.Position != position)
        {
            window.Position = position;
        }
    }

    private ChatWindow EnsureSessionWindow(string technicianName)
    {
        if (_sessionWindow is not null && _sessionViewModel is not null)
        {
            _sessionViewModel.SetPeer(technicianName);
            return _sessionWindow;
        }

        _sessionViewModel = _viewModelFactory.CreateSessionChatViewModel(technicianName);
        _sessionWindow = new ChatWindow
        {
            DataContext = _sessionViewModel,
            ExitOnClose = false
        };
        _sessionWindow.Activated += (_, _) =>
        {
            _sessionViewModel?.MarkRead();
            if (_unread > 0 || _preview is not null)
            {
                _unread = 0;
                _preview = null;
                PublishState();
            }
        };
        // Fechar só esconde: a conversa continua enquanto a sessão durar.
        _sessionWindow.Closing += (_, e) =>
        {
            if (_sessionWindow is not null)
            {
                e.Cancel = true;
                HideSessionWindow();
            }
        };
        // Mudou a altura puxando a borda de cima: continua encaixado no painel.
        _sessionWindow.SizeChanged += (_, _) =>
        {
            if (_sessionWindow is { IsVisible: true, UserMoved: false, UserResized: true })
            {
                DockToPanel(_sessionWindow);
            }
        };
        return _sessionWindow;
    }

    private void PublishState()
    {
        var state = new SessionChatState(_sessionWindow?.IsVisible == true, _unread, _preview ?? _typingPreview);
        if (state == _lastState)
        {
            return;
        }
        _lastState = state;
        SessionChatChanged?.Invoke(this, state);
    }

    private static string Preview(ChatMessageDto message)
    {
        var text = (message.Text ?? string.Empty).ReplaceLineEndings(" ").Trim();
        if (text.Length > 0)
        {
            return text.Length > 80 ? $"{text[..80]}…" : text;
        }
        var count = message.Attachments?.Count ?? 0;
        if (count == 0)
        {
            return "mensagem";
        }
        return count == 1
            ? $"📎 {message.Attachments![0].FileName}"
            : $"📎 {count} anexos";
    }

    private void ChatWindow_Closing(object? sender, CancelEventArgs e)
    {
        ChatWindowClosed?.Invoke(this, e);
    }
}
