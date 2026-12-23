using Monitaris.Desktop.Shared.Abstractions;
using Monitaris.Desktop.Shared.Enums;
using Monitaris.Shared.Helpers;
using Monitaris.Shared.Models.Dtos;
using MessagePack;
using Microsoft.Extensions.Logging;
using Monitaris.Desktop.Native.Windows;

namespace Monitaris.Desktop.Shared.Services;

public interface IDtoMessageHandler
{
    Task ParseMessage(IViewer viewer, byte[] message);
}
public class DtoMessageHandler : IDtoMessageHandler
{
    private readonly IAudioCapturer _audioCapturer;

    private readonly IClipboardService _clipboardService;

    private readonly IFileTransferService _fileTransferService;

    private readonly IKeyboardMouseInput _keyboardMouseInput;

    private readonly IPrivacyScreen _privacyScreen;

    private readonly IChatUiService _chatUi;

    private readonly IVideoEncoderFactory _videoEncoders;

    private readonly ILogger<DtoMessageHandler> _logger;


    public DtoMessageHandler(
        IKeyboardMouseInput keyboardMouseInput,
        IAudioCapturer audioCapturer,
        IClipboardService clipboardService,
        IFileTransferService fileTransferService,
        IPrivacyScreen privacyScreen,
        IChatUiService chatUi,
        ILogger<DtoMessageHandler> logger,
        IVideoEncoderFactory? videoEncoders = null)
    {
        _videoEncoders = videoEncoders ?? new UnsupportedVideoEncoderFactory();
        _chatUi = chatUi;
        _privacyScreen = privacyScreen;
        _keyboardMouseInput = keyboardMouseInput;
        _audioCapturer = audioCapturer;
        _clipboardService = clipboardService;
        _fileTransferService = fileTransferService;
        _logger = logger;
    }

    public async Task ParseMessage(IViewer viewer, byte[] message)
    {
        try
        {
            var wrapper = MessagePackSerializer.Deserialize<DtoWrapper>(message);

            switch (wrapper.DtoType)
            {
                case DtoType.MouseMove:
                case DtoType.MouseDown:
                case DtoType.MouseUp:
                case DtoType.Tap:
                case DtoType.MouseWheel:
                case DtoType.KeyDown:
                case DtoType.KeyUp:
                case DtoType.CtrlAltDel:
                case DtoType.ToggleBlockInput:
                case DtoType.TextTransfer:
                case DtoType.KeyPress:
                case DtoType.SetKeyStatesUp:
                // Sem "Pode controlar" (desmarcado pelo usuário), também não mexe em arquivos nem na tela preta.
                case DtoType.File:
                case DtoType.FolderListRequest:
                case DtoType.DownloadFilesRequest:
                case DtoType.OpenFileTransferWindow:
                case DtoType.TogglePrivacyScreen:
                    {
                        if (!viewer.HasControl)
                        {
                            return;
                        }
                    }
                    break;
                default:
                    break;
            }

            switch (wrapper.DtoType)
            {
                case DtoType.SelectScreen:
                    SelectScreen(wrapper, viewer);
                    break;
                case DtoType.MouseMove:
                    MouseMove(wrapper, viewer);
                    break;
                case DtoType.MouseDown:
                    MouseDown(wrapper, viewer);
                    break;
                case DtoType.MouseUp:
                    MouseUp(wrapper, viewer);
                    break;
                case DtoType.Tap:
                    Tap(wrapper, viewer);
                    break;
                case DtoType.MouseWheel:
                    MouseWheel(wrapper);
                    break;
                case DtoType.KeyDown:
                    KeyDown(wrapper);
                    break;
                case DtoType.KeyUp:
                    KeyUp(wrapper);
                    break;
                case DtoType.CtrlAltDel:
                    CtrlAltDel();
                    break;
                case DtoType.ToggleAudio:
                    ToggleAudio(wrapper, viewer);
                    break;
                case DtoType.ToggleBlockInput:
                    ToggleBlockInput(wrapper);
                    break;
                case DtoType.TextTransfer:
                    await TransferText(wrapper);
                    break;
                case DtoType.KeyPress:
                    await KeyPress(wrapper);
                    break;
                case DtoType.File:
                    await DownloadFile(wrapper, viewer);
                    break;
                case DtoType.FolderListRequest:
                    await ListFolders(wrapper, viewer);
                    break;
                case DtoType.DownloadFilesRequest:
                    await DownloadFilesRequest(wrapper, viewer);
                    break;
                case DtoType.TogglePrivacyScreen:
                    await TogglePrivacyScreen(wrapper, viewer);
                    break;
                case DtoType.VideoCodec:
                    await SetVideoCodec(wrapper, viewer);
                    break;
                case DtoType.ChatMessage:
                    if (DtoChunker.TryComplete<ChatMessageDto>(wrapper, out var chat) && chat is not null)
                    {
                        await _chatUi.ReceiveSessionMessage(chat, viewer.Name);
                    }
                    break;
                case DtoType.ChatTyping:
                    if (DtoChunker.TryComplete<ChatSignalDto>(wrapper, out var typing))
                    {
                        _chatUi.ReceiveSessionTyping(string.IsNullOrWhiteSpace(typing.SenderName) ? viewer.Name : typing.SenderName);
                    }
                    break;
                case DtoType.ChatRead:
                    if (DtoChunker.TryComplete<ChatSignalDto>(wrapper, out var read) && !string.IsNullOrWhiteSpace(read.MessageId))
                    {
                        _chatUi.ReceiveSessionRead(read.MessageId);
                    }
                    break;
                case DtoType.WindowsSessions:
                    await GetWindowsSessions(viewer);
                    break;
                case DtoType.SetKeyStatesUp:
                    SetKeyStatesUp();
                    break;
                case DtoType.FrameReceived:
                    HandleFrameReceived(wrapper, viewer);
                    break;
                case DtoType.OpenFileTransferWindow:
                    OpenFileTransferWindow(viewer);
                    break;
                default:
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while parsing message.");
        }
    }

    private async Task TransferText(DtoWrapper wrapper)
    {
        if (!DtoChunker.TryComplete<TextTransferDto>(wrapper, out var dto))
        {
            return;
        }

        if (dto!.TypeText)
        {
            _keyboardMouseInput.SendText(dto.Text);
        }
        else
        {
            await _clipboardService.SetText(dto.Text);
        }
    }

    private void CtrlAltDel()
    {
        if (OperatingSystem.IsWindows())
        {
            // Might as well try both.
            User32.SendSAS(AsUser: false);
            User32.SendSAS(true);
        }
    }

    private async Task DownloadFile(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<FileDto>(wrapper, out var dto))
        {
            return;
        }

        await _fileTransferService.ReceiveFile(dto, viewer);
    }

    private async Task DownloadFilesRequest(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<FileListDto>(wrapper, out var dto))
        {
            return;
        }

        var paths = dto.Files.Select(x => x.Path).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        // Não segura as outras mensagens (mouse, teclado) enquanto envia.
        _ = Task.Run(() => _fileTransferService.SendFilesToViewer(paths, viewer));
        await Task.CompletedTask;
    }

    private async Task ListFolders(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<FolderListRequestDto>(wrapper, out var dto))
        {
            return;
        }

        FolderListDto listing;
        try
        {
            listing = _fileTransferService.ListFolders(dto.Path, dto.IncludeFiles);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while listing folders.");
            listing = new FolderListDto { Path = dto.Path, Error = "Não foi possível abrir esta pasta." };
        }
        await viewer.SendDto(listing, DtoType.FolderList);
    }

    private async Task GetWindowsSessions(IViewer viewer)
    {
        await viewer.SendWindowsSessions();
    }

    private void HandleFrameReceived(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<FrameReceivedDto>(wrapper, out var dto))
        {
            return;
        }
        var timestamp = DateTimeOffset.FromUnixTimeMilliseconds(dto.Timestamp);
        viewer.SetLastFrameReceived(timestamp.ToLocalTime());
    }
    private void KeyDown(DtoWrapper wrapper)
    {
        if (!DtoChunker.TryComplete<KeyDownDto>(wrapper, out var dto))
        {
            return;
        }
        
        if (dto?.Key is null)
        {
            _logger.LogWarning("Key input is empty.");
            return;
        }
        _keyboardMouseInput.SendKeyDown(dto.Key);
    }

    private async Task KeyPress(DtoWrapper wrapper)
    {
        if (!DtoChunker.TryComplete<KeyPressDto>(wrapper, out var dto))
        {
            return;
        }

        if (dto?.Key is null)
        {
            _logger.LogWarning("Key input is empty.");
            return;
        }

        _keyboardMouseInput.SendKeyDown(dto.Key);
        await Task.Delay(1);
        _keyboardMouseInput.SendKeyUp(dto.Key);
    }

    private void KeyUp(DtoWrapper wrapper)
    {
        if (!DtoChunker.TryComplete<KeyUpDto>(wrapper, out var dto))
        {
            return;
        }
        
        if (dto?.Key is null)
        {
            _logger.LogWarning("Key input is empty.");
            return;
        }
        _keyboardMouseInput.SendKeyUp(dto.Key);
    }

    private void MouseDown(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<MouseDownDto>(wrapper, out var dto))
        {
            return;
        }

        _keyboardMouseInput.SendMouseButtonAction(dto!.Button, ButtonAction.Down, dto.PercentX, dto.PercentY, viewer);
    }

    private void MouseMove(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<MouseMoveDto>(wrapper, out var dto))
        {
            return;
        }
        
        _keyboardMouseInput.SendMouseMove(dto!.PercentX, dto.PercentY, viewer);
    }

    private void MouseUp(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<MouseUpDto>(wrapper, out var dto))
        {
            return;
        }

        _keyboardMouseInput.SendMouseButtonAction(dto!.Button, ButtonAction.Up, dto.PercentX, dto.PercentY, viewer);
    }

    private void MouseWheel(DtoWrapper wrapper)
    {
        if (!DtoChunker.TryComplete<MouseWheelDto>(wrapper, out var dto))
        {
            return;
        }

        _keyboardMouseInput.SendMouseWheel(-(int)dto!.DeltaY);
    }

    private void OpenFileTransferWindow(IViewer viewer)
    {
        _fileTransferService.OpenFileTransferWindow(viewer);
    }

    private void SelectScreen(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<SelectScreenDto>(wrapper, out var dto))
        {
            return;
        }

        viewer.Capturer.SetSelectedScreen(dto!.DisplayName);
    }

    private void SetKeyStatesUp()
    {
        _keyboardMouseInput.SetKeyStatesUp();
    }

    private void Tap(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<TapDto>(wrapper, out var dto))
        {
            return;
        }

        _keyboardMouseInput.SendMouseButtonAction(0, ButtonAction.Down, dto!.PercentX, dto.PercentY, viewer);
        _keyboardMouseInput.SendMouseButtonAction(0, ButtonAction.Up, dto.PercentX, dto.PercentY, viewer);
    }

    private void ToggleAudio(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<ToggleAudioDto>(wrapper, out var dto))
        {
            return;
        }

        _audioCapturer.SetEnabled(viewer.ViewerConnectionId, dto!.ToggleOn, dto.Opus);
    }

    /// <summary>O visualizador pede JPEG ou H.264 (experimental). Sem codificador, responde que ficou no JPEG.</summary>
    private async Task SetVideoCodec(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<VideoCodecDto>(wrapper, out var dto) || dto is null)
        {
            return;
        }

        if (VideoCodecs.IsVideo(dto.Codec) && !_videoEncoders.IsSupported)
        {
            viewer.VideoCodec = VideoCodecs.Jpeg;
            await viewer.SendDto(new VideoCodecDto
            {
                Codec = VideoCodecs.Jpeg,
                Message = "Este computador não tem codificador H.264. Continuando em JPEG."
            }, DtoType.VideoCodecState);
            return;
        }

        var changed = viewer.VideoCodec != dto.Codec;
        // H.265 só se a placa de vídeo codificar; senão H.264. O ScreenCaster confirma o que abriu.
        viewer.VideoCodec = dto.Codec switch
        {
            VideoCodecs.Hevc => _videoEncoders.SupportsHevc ? VideoCodecs.Hevc : VideoCodecs.H264,
            VideoCodecs.H264 => VideoCodecs.H264,
            _ => VideoCodecs.Jpeg
        };
        viewer.KeyFrameRequested = viewer.KeyFrameRequested || dto.RequestKeyFrame || changed;
        _logger.LogInformation("Viewer {viewer} asked for {codec} (key frame: {key}).", viewer.Name, viewer.VideoCodec, dto.RequestKeyFrame);

        if (viewer.VideoCodec == VideoCodecs.Jpeg && changed)
        {
            await viewer.SendDto(new VideoCodecDto { Codec = VideoCodecs.Jpeg }, DtoType.VideoCodecState);
        }
        // Para H.264 a resposta vai do ScreenCaster, quando o codificador abrir (ou falhar).
    }

    private async Task TogglePrivacyScreen(DtoWrapper wrapper, IViewer viewer)
    {
        if (!DtoChunker.TryComplete<PrivacyScreenDto>(wrapper, out var dto) || !viewer.HasControl)
        {
            return;
        }

        var (enabled, error) = await _privacyScreen.SetEnabled(dto.Enabled);

        // Com a tela preta o usuário não vê o que acontece: o teclado e o mouse dele ficam bloqueados junto.
        if (error is null)
        {
            _keyboardMouseInput.ToggleBlockInput(enabled);
        }

        await viewer.SendDto(new PrivacyScreenDto
        {
            Enabled = enabled,
            Supported = error is null || enabled,
            Message = error
        }, DtoType.PrivacyScreenState);
    }

    private void ToggleBlockInput(DtoWrapper wrapper)
    {
        if (!DtoChunker.TryComplete<ToggleBlockInputDto>(wrapper, out var dto))
        {
            return;
        }
        _keyboardMouseInput.ToggleBlockInput(dto!.ToggleOn);
    }
}
