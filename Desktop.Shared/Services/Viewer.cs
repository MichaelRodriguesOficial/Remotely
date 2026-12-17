using System.Collections.Concurrent;
using Remotely.Desktop.Shared.Abstractions;
using Remotely.Shared.Models;
using Microsoft.Extensions.Logging;
using Remotely.Shared.Helpers;
using Remotely.Shared.Models.Dtos;
using Remotely.Desktop.Shared.ViewModels;
using Microsoft.AspNetCore.SignalR.Client;
using Remotely.Shared.Services;
using Remotely.Desktop.Native.Windows;

namespace Remotely.Desktop.Shared.Services;

public interface IViewer : IDisposable
{
    IScreenCapturer Capturer { get; }
    double CurrentFps { get; }
    double CurrentMbps { get; }
    bool DisconnectRequested { get; set; }

    /// <summary>O mesmo técnico pediu a imagem de novo: esta transmissão para, sem desligar o som dele.</summary>
    bool Superseded { get; set; }
    bool HasControl { get; set; }
    int ImageQuality { get; }

    /// <summary>Formato da imagem pedido pelo visualizador (<see cref="VideoCodecs"/>). Padrão: JPEG.</summary>
    string VideoCodec { get; set; }

    /// <summary>O visualizador pediu um quadro-chave (começou a ver ou perdeu o fio).</summary>
    bool KeyFrameRequested { get; set; }
    bool IsResponsive { get; }
    string Name { get; set; }
    TimeSpan RoundTripLatency { get; }
    string ViewerConnectionId { get; set; }

    void AppendSentFrame(SentFrame sentFrame);
    Task ApplyAutoQuality();
    Task CalculateMetrics();
    void IncrementFpsCount();
    Task SendAudioSample(byte[] audioSample);
    Task SendClipboardText(string clipboardText);
    Task SendCursorChange(CursorInfo cursorInfo);
    Task SendDesktopStream(IAsyncEnumerable<byte[]> asyncEnumerable, Guid streamId);

    /// <summary>Conexão direta (beta): manda o quadro inteiro pelo canal direto. Falso: mande pelo servidor.</summary>
    Task<bool> TrySendFrameDirect(byte[] frame);
    Task SendFile(FileUpload fileUpload, Action<double> progressUpdateCallback, CancellationToken cancelToken);
    Task SendScreenData(string selectedDisplay, IEnumerable<string> displayNames, int screenWidth, int screenHeight);
    Task SendScreenSize(int width, int height);
    Task SendSessionMetrics(SessionMetricsDto metrics);
    Task SendWindowsSessions();
    /// <summary>Envia um DTO qualquer a este visualizador (ex.: lista de pastas, arquivo salvo).</summary>
    Task SendDto<T>(T dto, DtoType type);
    void SetLastFrameReceived(DateTimeOffset timestamp);
    Task<bool> WaitForViewer();
}

public class Viewer : IViewer
{
    public const int DefaultQuality = 80;

    private readonly IAudioCapturer _audioCapturer;
    private readonly IClipboardService _clipboardService;
    private readonly IDesktopHubConnection _desktopHubConnection;
    private readonly ConcurrentQueue<DateTimeOffset> _fpsQueue = new();
    private readonly ILogger<Viewer> _logger;
    private readonly ConcurrentQueue<SentFrame> _sentFrames = new();
    private readonly ISystemTime _systemTime;
    private bool _disconnectRequested;
    private volatile int _framesSentSinceLastReceipt;
    private DateTimeOffset _lastFrameReceived = DateTimeOffset.Now;
    private DateTimeOffset _lastFrameSent = DateTimeOffset.Now;
    private int _pingFailures;
    private readonly IRtcPeerService? _rtcPeers;


    public Viewer(
        string requesterName,
        string viewerHubConnectionId,
        IDesktopHubConnection desktopHubConnection,
        IScreenCapturer screenCapturer,
        IClipboardService clipboardService,
        IAudioCapturer audioCapturer,
        ISystemTime systemTime,
        ILogger<Viewer> logger,
        IRtcPeerService? rtcPeers = null)
    {
        _rtcPeers = rtcPeers;
        Name = requesterName;
        ViewerConnectionId = viewerHubConnectionId;
        Capturer = screenCapturer;
        _desktopHubConnection = desktopHubConnection;
        _clipboardService = clipboardService;
        _audioCapturer = audioCapturer;
        _systemTime = systemTime;
        _logger = logger;

        _clipboardService.ClipboardTextChanged += ClipboardService_ClipboardTextChanged;
        _clipboardService.ClipboardFilesChanged += ClipboardService_ClipboardFilesChanged;
        _audioCapturer.AudioSampleReady += AudioCapturer_AudioSampleReady;
    }

    public IScreenCapturer Capturer { get; }
    public double CurrentFps { get; private set; }
    public double CurrentMbps { get; private set; }
    public bool DisconnectRequested
    {
        get => _disconnectRequested;
        set
        {
            _disconnectRequested = value;
        }
    }
    public bool HasControl { get; set; } = true;
    public bool Superseded { get; set; }
    public int ImageQuality { get; private set; } = DefaultQuality;
    public string VideoCodec { get; set; } = VideoCodecs.Jpeg;
    public bool KeyFrameRequested { get; set; }
    public bool IsResponsive { get; private set; } = true;
    public string Name { get; set; } = string.Empty;
    public TimeSpan RoundTripLatency { get; private set; }

    public string ViewerConnectionId { get; set; } = string.Empty;
    public void AppendSentFrame(SentFrame sentFrame)
    {
        Interlocked.Increment(ref _framesSentSinceLastReceipt);
        _lastFrameSent = sentFrame.Timestamp;
        _sentFrames.Enqueue(sentFrame);
    }

    public Task ApplyAutoQuality()
    {
        if (ImageQuality < DefaultQuality)
        {
            ImageQuality = Math.Min(DefaultQuality, ImageQuality + 2);
        }
        return Task.CompletedTask;
    }

    public async Task CalculateMetrics()
    {
        if (_desktopHubConnection.Connection is null)
        {
            return;
        }

        CalculateMbps();
        CalculateFps();
        await CalculateLatency();
    }

    private int _disposed;

    public void Dispose()
    {
        DisconnectRequested = true;
        // O hub (técnico saiu) e o fim do laço de captura chamam Dispose: só a primeira vale.
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }
        _audioCapturer.AudioSampleReady -= AudioCapturer_AudioSampleReady;
        if (!Superseded)
        {
            _audioCapturer.SetEnabled(ViewerConnectionId, false);
            _rtcPeers?.Close(ViewerConnectionId);
        }
        Disposer.TryDisposeAll(Capturer);
        GC.SuppressFinalize(this);
    }

    public void IncrementFpsCount()
    {
        _fpsQueue.Enqueue(_systemTime.Now);
    }

    public async Task SendAudioSample(byte[] audioSample)
    {
        var dto = new AudioSampleDto(audioSample);
        await TrySendToViewer(dto, DtoType.AudioSample, ViewerConnectionId);
    }

    public async Task SendClipboardText(string clipboardText)
    {
        var dto = new ClipboardTextDto(clipboardText);
        await TrySendToViewer(dto, DtoType.ClipboardText, ViewerConnectionId);
    }

    public async Task SendCursorChange(CursorInfo cursorInfo)
    {
        if (cursorInfo is null)
        {
            return;
        }

        var dto = new CursorChangeDto(cursorInfo.ImageBytes, cursorInfo.HotSpot.X, cursorInfo.HotSpot.Y, cursorInfo.CssOverride);
        await TrySendToViewer(dto, DtoType.CursorChange, ViewerConnectionId);
    }

    /// <summary>Mensagem do canal direto com um pedaço de quadro: [1][último?][dados].</summary>
    private const byte DirectFrameTag = 1;
    /// <summary>Mensagem do canal direto com um DTO inteiro: [2][DtoWrapper].</summary>
    private const byte DirectDtoTag = 2;
    private const int DirectFramePart = 60_000;

    public async Task<bool> TrySendFrameDirect(byte[] frame)
    {
        if (_rtcPeers is null || !_rtcPeers.IsOpen(ViewerConnectionId))
        {
            return false;
        }
        for (var offset = 0; offset < frame.Length; offset += DirectFramePart)
        {
            var length = Math.Min(DirectFramePart, frame.Length - offset);
            var message = new byte[length + 2];
            message[0] = DirectFrameTag;
            message[1] = offset + length >= frame.Length ? (byte)1 : (byte)0;
            Buffer.BlockCopy(frame, offset, message, 2, length);
            if (!await _rtcPeers.TrySend(ViewerConnectionId, message))
            {
                // Só o primeiro pedaço pode cair para o servidor; no meio, o quadro se perde e o
                // canal fechado pede um quadro-chave novo.
                return offset > 0;
            }
        }
        return true;
    }

    public async Task SendDesktopStream(IAsyncEnumerable<byte[]> stream, Guid streamId)
    {
        if (_desktopHubConnection.Connection is not null)
        {
            await _desktopHubConnection.Connection.SendAsync("SendDesktopStream", stream, streamId);
        }
    }

    public async Task SendFile(
        FileUpload fileUpload,
        Action<double> progressUpdateCallback,
        CancellationToken cancelToken)
    {
        try
        {
            var messageId = Guid.NewGuid().ToString();
            var fileDto = new FileDto()
            {
                EndOfFile = false,
                FileName = fileUpload.DisplayName,
                MessageId = messageId,
                StartOfFile = true,
                FileSize = new FileInfo(fileUpload.FilePath).Length
            };

            await TrySendToViewer(fileDto, DtoType.File, ViewerConnectionId);

            using var fs = File.OpenRead(fileUpload.FilePath);
            using var br = new BinaryReader(fs);
            while (fs.Position < fs.Length)
            {
                if (cancelToken.IsCancellationRequested)
                {
                    // Avisa o visualizador para descartar o que já chegou deste arquivo.
                    await TrySendToViewer(new FileDto
                    {
                        EndOfFile = true,
                        Canceled = true,
                        FileName = fileUpload.DisplayName,
                        MessageId = messageId
                    }, DtoType.File, ViewerConnectionId);
                    return;
                }

                fileDto = new FileDto()
                {
                    Buffer = br.ReadBytes(40_000),
                    FileName = fileUpload.DisplayName,
                    MessageId = messageId
                };

                await TrySendToViewer(fileDto, DtoType.File, ViewerConnectionId);

                progressUpdateCallback((double)fs.Position / fs.Length);
            }

            fileDto = new FileDto()
            {
                EndOfFile = true,
                FileName = fileUpload.DisplayName,
                MessageId = messageId,
                StartOfFile = false
            };

            await TrySendToViewer(fileDto, DtoType.File, ViewerConnectionId);

            progressUpdateCallback(1);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending file.");
        }
    }

    public async Task SendScreenData(
        string selectedDisplay,
        IEnumerable<string> displayNames,
        int screenWidth,
        int screenHeight)
    {
        var dto = new ScreenDataDto()
        {
            MachineName = Environment.MachineName,
            DisplayNames = displayNames,
            SelectedDisplay = selectedDisplay,
            ScreenWidth = screenWidth,
            ScreenHeight = screenHeight
        };
        await TrySendToViewer(dto, DtoType.ScreenData, ViewerConnectionId);
    }

    public async Task SendScreenSize(int width, int height)
    {
        var dto = new ScreenSizeDto(width, height);
        await TrySendToViewer(dto, DtoType.ScreenSize, ViewerConnectionId);
    }

    public async Task SendSessionMetrics(SessionMetricsDto metrics)
    {
        await TrySendToViewer(metrics, DtoType.SessionMetrics, ViewerConnectionId);
    }

    public Task SendDto<T>(T dto, DtoType type)
    {
        return TrySendToViewer(dto, type, ViewerConnectionId);
    }

    public async Task SendWindowsSessions()
    {
        if (OperatingSystem.IsWindows())
        {
            var dto = new WindowsSessionsDto(Win32Interop.GetSwitchableSessions());
            await TrySendToViewer(dto, DtoType.WindowsSessions, ViewerConnectionId);
        }
    }

    public void SetLastFrameReceived(DateTimeOffset timestamp)
    {
        _lastFrameReceived = timestamp;
        _framesSentSinceLastReceipt = 0;
    }

    public async Task<bool> WaitForViewer()
    {
        // Prevent publisher from overwhelming consumer bewteen receipts.
        var result = await WaitHelper.WaitForAsync(
            () => _framesSentSinceLastReceipt < 10,
            TimeSpan.FromSeconds(5));

        // Prevent viewer from getting too far behind.
        result &= await WaitHelper.WaitForAsync(
            () => _lastFrameSent - _lastFrameReceived < TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(5));

        return result;
    }

    private async void AudioCapturer_AudioSampleReady(object? sender, byte[] sample)
    {
        // A captura é uma só para todos: cada visualizador só recebe se ele mesmo ligou o áudio.
        if (DisconnectRequested || !_audioCapturer.IsEnabled(ViewerConnectionId))
        {
            return;
        }
        try
        {
            await SendAudioSample(sample);
        }
        catch
        {
            // Som é opcional: falha de envio não derruba a sessão.
        }
    }

    private void CalculateFps()
    {
        if (_fpsQueue.Count >= 2)
        {
            var sendTime = _fpsQueue.Last() - _fpsQueue.First();
            CurrentFps = _fpsQueue.Count / sendTime.TotalSeconds;
        }
        else
        {

            CurrentFps = _fpsQueue.Count;
        }
        _fpsQueue.Clear();
    }

    private async Task CalculateLatency()
    {
        var latencyResult = await _desktopHubConnection.CheckRoundtripLatency(ViewerConnectionId);
        if (latencyResult.IsSuccess)
        {
            _pingFailures = 0;
            IsResponsive = true;
            RoundTripLatency = latencyResult.Value;
        }
        else
        {
            _pingFailures++;
            if (_pingFailures > 3)
            {
                IsResponsive = false;
                _logger.LogWarning("Failed to check roundtrip latency: {reason}", latencyResult.Reason);
            }
        }
    }
    private void CalculateMbps()
    {
        if (_sentFrames.Count >= 2)
        {
            var sendTime = _sentFrames.Last().Timestamp - _sentFrames.First().Timestamp;
            var sentBits = (double)_sentFrames.Sum(x => x.FrameSize) / 1024 / 1024 * 8;
            CurrentMbps = sentBits / sendTime.TotalSeconds;
        }
        else if (_sentFrames.Count == 1)
        {
            CurrentMbps = (double)_sentFrames.First().FrameSize / 1024 / 1024 * 8;
        }
        else
        {
            CurrentMbps = 0;
        }
        _sentFrames.Clear();
    }
    private async void ClipboardService_ClipboardTextChanged(object? sender, string clipboardText)
    {
        await SendClipboardText(clipboardText);
    }

    private async void ClipboardService_ClipboardFilesChanged(object? sender, string[] paths)
    {
        try
        {
            var files = ReceivedFiles.DescribeFiles(paths);
            if (files.Count > 0)
            {
                await TrySendToViewer(new FileListDto { Files = files }, DtoType.ClipboardFiles, ViewerConnectionId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while sending the copied files list.");
        }
    }

    private async Task TrySendToViewer<T>(T dto, DtoType type, string viewerConnectionId)
    {
        try
        {
            if (!_desktopHubConnection.IsConnected)
            {
                _logger.LogWarning(
                    "Unable to send DTO type {type} because the app is disconnected from the server.", 
                    type);
                return;
            }

            var chunks = DtoChunker.ChunkDto(dto, type).ToArray();

            // Conexão direta (beta): só som e cursor (pequenos, e perder um não estraga nada).
            // O resto continua pelo servidor.
            if (_rtcPeers is not null && chunks.Length == 1 &&
                type is DtoType.AudioSample or DtoType.CursorChange &&
                _rtcPeers.IsOpen(viewerConnectionId))
            {
                var serialized = MessagePack.MessagePackSerializer.Serialize(chunks[0]);
                var message = new byte[serialized.Length + 1];
                message[0] = DirectDtoTag;
                serialized.CopyTo(message, 1);
                if (await _rtcPeers.TrySend(viewerConnectionId, message))
                {
                    return;
                }
            }

            foreach (var chunk in chunks)
            {
                await _desktopHubConnection.SendDtoToViewer(chunk, viewerConnectionId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while sending DTO type {type} to viewer connection ID {viewerId}.", 
                type,
                viewerConnectionId);
        }
    }
}
