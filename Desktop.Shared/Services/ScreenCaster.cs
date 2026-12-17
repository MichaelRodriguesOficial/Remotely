using SkiaSharp;
using Remotely.Desktop.Shared.Abstractions;
using Remotely.Desktop.Shared.Enums;
using Remotely.Shared.Models;
using Microsoft.Extensions.Logging;
using Remotely.Shared.Helpers;
using Remotely.Shared.Models.Dtos;
using Remotely.Shared.Services;
using Microsoft.IO;
using Bitbound.SimpleMessenger;
using Remotely.Desktop.Shared.Messages;
using Remotely.Shared.Utilities;

namespace Remotely.Desktop.Shared.Services;

public interface IScreenCaster : IDisposable
{
    Task BeginScreenCasting(ScreenCastRequest screenCastRequest);
}

internal class ScreenCaster : IScreenCaster
{
    private readonly IAppState _appState;
    private readonly ICursorIconWatcher _cursorIconWatcher;
    private readonly IImageHelper _imageHelper;
    private readonly IKeyboardMouseInput _keyboardMouseInput;
    private readonly IPrivacyScreen _privacyScreen;
    private readonly ILogger<ScreenCaster> _logger;
    private readonly CancellationTokenSource _metricsCts = new();
    private readonly RecyclableMemoryStreamManager _recycleStreams = new();
    private readonly ISessionIndicator _sessionIndicator;
    private readonly IShutdownService _shutdownService;
    private readonly ISystemTime _systemTime;
    private readonly IViewerFactory _viewerFactory;
    private readonly IVideoEncoderFactory _videoEncoders;
    private readonly IDisposable[] _messengerRegistrations;
    private bool _isWindowsSessionEnding;

    public ScreenCaster(
        IAppState appState,
        IViewerFactory viewerFactory,
        ICursorIconWatcher cursorIconWatcher,
        ISessionIndicator sessionIndicator,
        IShutdownService shutdownService,
        IImageHelper imageHelper,
        ISystemTime systemTime,
        IMessenger messenger,
        IKeyboardMouseInput keyboardMouseInput,
        IPrivacyScreen privacyScreen,
        ILogger<ScreenCaster> logger,
        IVideoEncoderFactory? videoEncoders = null)
    {
        _videoEncoders = videoEncoders ?? new UnsupportedVideoEncoderFactory();
        _keyboardMouseInput = keyboardMouseInput;
        _privacyScreen = privacyScreen;
        _appState = appState;
        _cursorIconWatcher = cursorIconWatcher;
        _sessionIndicator = sessionIndicator;
        _shutdownService = shutdownService;
        _imageHelper = imageHelper;
        _systemTime = systemTime;
        _viewerFactory = viewerFactory;
        _logger = logger;

        _messengerRegistrations =
        [
            messenger.Register<WindowsSessionSwitchedMessage>(this, HandleWindowsSessionSwitchedMessage),
            messenger.Register<WindowsSessionEndingMessage>(this, HandleWindowsSessionEndingMessage)
        ];
    }

    public async Task BeginScreenCasting(ScreenCastRequest screenCastRequest)
    {
        // O técnico fechou a janela antes de o usuário aceitar: não abre uma sessão "fantasma".
        if (_appState.IsViewerGone(screenCastRequest.ViewerId))
        {
            _logger.LogInformation(
                "Screen cast for viewer {viewerId} skipped: the viewer already disconnected.",
                screenCastRequest.ViewerId);
            return;
        }

        await BeginScreenCastingImpl(screenCastRequest).ConfigureAwait(false);
    }

    public void Dispose()
    {
        foreach (var registration in _messengerRegistrations)
        {
            try
            {
                registration.Dispose();
            }
            catch { }
        }
        _metricsCts.Cancel();
        _metricsCts.Dispose();

        GC.SuppressFinalize(this);
    }

    private async Task BeginScreenCastingImpl(ScreenCastRequest screenCastRequest)
    {
        using var viewer = _viewerFactory.CreateViewer(screenCastRequest.RequesterName, screenCastRequest.ViewerId);

        try
        {
            viewer.Name = screenCastRequest.RequesterName;
            viewer.ViewerConnectionId = screenCastRequest.ViewerId;

            var screenBounds = viewer.Capturer.CurrentScreenBounds;

            _logger.LogInformation(
                "Starting screen cast.  Requester: {viewerName}. " +
                "Viewer ID: {viewerViewerConnectionID}.  App Mode: {mode}",
                viewer.Name,
                viewer.ViewerConnectionId,
                _appState.Mode);

            // O mesmo técnico pediu a imagem de novo (reconexão depois de trocar de sessão): a transmissão
            // anterior para. Antes ela continuava codificando para ninguém.
            _appState.Viewers.AddOrUpdate(viewer.ViewerConnectionId, viewer, (id, previous) =>
            {
                if (!ReferenceEquals(previous, viewer))
                {
                    previous.Superseded = true;
                    previous.DisconnectRequested = true;
                }
                return viewer;
            });

            if (_appState.Mode == AppMode.Attended)
            {
                _appState.InvokeViewerAdded(viewer);
            }

            if (_appState.Mode == AppMode.Unattended && screenCastRequest.NotifyUser)
            {
                _sessionIndicator.Show();
            }

            await viewer.SendScreenData(
                viewer.Capturer.SelectedScreen,
                viewer.Capturer.GetDisplayNames(),
                screenBounds.Width,
                screenBounds.Height);

            await viewer.SendCursorChange(_cursorIconWatcher.GetCurrentCursor());

            await viewer.SendWindowsSessions();

            viewer.Capturer.ScreenChanged += async (sender, bounds) =>
            {
                await viewer.SendScreenSize(bounds.Width, bounds.Height);
            };

            _ = Task.Run(() => LogMetrics(viewer, _metricsCts.Token));
            using var sessionEndSignal = new SemaphoreSlim(0, 1);
            await viewer.SendDesktopStream(GetDesktopStream(viewer, sessionEndSignal), screenCastRequest.StreamId);
            if (!await sessionEndSignal.WaitAsync(TimeSpan.FromHours(8)))
            {
                _logger.LogWarning("Timed out while waiting for session to end.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while starting screen casting.");
        }
        finally
        {
            _logger.LogInformation(
                "Ended desktop stream.  " +
                "Requester: {viewerName}. " +
                "Viewer ID: {viewerConnectionID}. " +
                "Viewer Responsive: {isResponsive}.  " +
                "Viewer Disconnected Requested: {viewerDisconnectRequested}. " +
                "Windows Session Ending: {windowsSessionEnding}",
                viewer.Name,
                viewer.ViewerConnectionId,
                viewer.IsResponsive,
                viewer.DisconnectRequested,
                _isWindowsSessionEnding);

            // Só tira da lista se ainda for esta (uma transmissão nova do mesmo técnico pode ter entrado no lugar).
            _appState.Viewers.TryRemove(new KeyValuePair<string, IViewer>(viewer.ViewerConnectionId, viewer));
            Disposer.TryDisposeAll(viewer);

            // Sem ninguém conectado, o teclado e o mouse do usuário nunca podem ficar bloqueados
            // (ex.: o técnico fechou o navegador com o bloqueio ligado).
            if (_appState.Viewers.IsEmpty)
            {
                try
                {
                    _keyboardMouseInput.ToggleBlockInput(false);
                    // Nem a tela preta: o usuário volta a ver a própria tela.
                    _ = _privacyScreen.SetEnabled(false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error while releasing blocked input after the last viewer left.");
                }
            }

            // Close if no one is viewing.
            if (_appState.Viewers.IsEmpty && _appState.Mode == AppMode.Unattended)
            {
                _logger.LogInformation("No more viewers.  Calling shutdown service.");
                await _shutdownService.Shutdown();
            }
        }
    }

    /// <summary>Codificador H.264 do visualizador (criado sob demanda, refeito quando a tela muda de tamanho).</summary>
    private sealed class VideoState : IDisposable
    {
        public IVideoEncoder? Encoder;

        public void Reset()
        {
            Encoder?.Dispose();
            Encoder = null;
        }

        public void Dispose() => Reset();
    }

    private async IAsyncEnumerable<byte[]> GetDesktopStream(IViewer viewer, SemaphoreSlim sessionEndedSignal)
    {
        await Task.Yield();

        using var video = new VideoState();
        try
        {
            while (!viewer.DisconnectRequested && viewer.IsResponsive && !_isWindowsSessionEnding)
            {
                viewer.IncrementFpsCount();

                await viewer.ApplyAutoQuality();

                if (!await viewer.WaitForViewer())
                {
                    _logger.LogWarning(
                        "Viewer is behind on frames and did not catch up in time.");
                }

                var result = viewer.Capturer.GetNextFrame();

                if (!result.IsSuccess)
                {
                    await Task.Yield();
                    continue;
                }

                if (VideoCodecs.IsVideo(viewer.VideoCodec))
                {
                    var videoFrame = await EncodeVideoFrame(viewer, result.Value, video);
                    if (videoFrame is null)
                    {
                        await Task.Yield();
                        continue;
                    }
                    if (await viewer.TrySendFrameDirect(videoFrame))
                    {
                        continue;
                    }
                    foreach (var chunk in videoFrame.Chunk(50_000))
                    {
                        yield return chunk;
                    }
                    continue;
                }

                if (video.Encoder is not null)
                {
                    // Voltou para JPEG: libera o codificador e manda a tela inteira.
                    video.Reset();
                    viewer.Capturer.CaptureFullscreen = true;
                }

                var diffArea = viewer.Capturer.GetFrameDiffArea();

                if (diffArea.IsEmpty)
                {
                    await Task.Yield();
                    continue;
                }

                viewer.Capturer.CaptureFullscreen = false;

                using var croppedFrame = _imageHelper.CropBitmap(result.Value, diffArea);

                var encodedImageBytes = _imageHelper.EncodeBitmap(croppedFrame, SKEncodedImageFormat.Jpeg, viewer.ImageQuality);

                if (encodedImageBytes.Length == 0)
                {
                    continue;
                }

                viewer.AppendSentFrame(new SentFrame(encodedImageBytes.Length, _systemTime.Now));

                using var frameStream = _recycleStreams.GetStream();
                using var writer = new BinaryWriter(frameStream);
                writer.Write(encodedImageBytes.Length);
                writer.Write(diffArea.Left);
                writer.Write(diffArea.Top);
                writer.Write(diffArea.Width);
                writer.Write(diffArea.Height);
                writer.Write(DateTimeOffset.Now.ToUnixTimeMilliseconds());
                writer.Write(encodedImageBytes);

                frameStream.Seek(0, SeekOrigin.Begin);
                var jpegFrame = frameStream.ToArray();

                if (await viewer.TrySendFrameDirect(jpegFrame))
                {
                    continue;
                }

                foreach (var chunk in jpegFrame.Chunk(50_000))
                {
                    yield return chunk;
                }
            }
        }
        finally
        {
            sessionEndedSignal.Release();
        }

    }

    /// <summary>
    /// Quadro H.264 pronto para enviar (cabeçalho + dados), ou null quando não há o que mandar.
    /// Qualquer erro volta o visualizador para JPEG, com o motivo.
    /// </summary>
    /// <summary>Quadros por segundo pedidos ao codificador (a tela manda no máximo o que o monitor atualiza).</summary>
    private const int VideoFrameRate = 60;

    private async Task<byte[]?> EncodeVideoFrame(IViewer viewer, SKBitmap frame, VideoState video)
    {
        var diffArea = viewer.Capturer.GetFrameDiffArea();
        var forceKey = viewer.KeyFrameRequested;
        if (diffArea.IsEmpty && !forceKey && video.Encoder is not null)
        {
            return null;
        }
        viewer.Capturer.CaptureFullscreen = false;

        byte[] packet;
        bool isKeyFrame;
        try
        {
            var (width, height) = VideoFrames.EvenSize(frame.Width, frame.Height);
            var wantHevc = viewer.VideoCodec == VideoCodecs.Hevc;
            if (video.Encoder is null || video.Encoder.Width != width || video.Encoder.Height != height ||
                (video.Encoder.Codec == VideoCodecs.Hevc) != wantHevc)
            {
                video.Reset();
                var bitrate = VideoFrames.Bitrate(width, height, viewer.ImageQuality);
                string? error = null;
                if (wantHevc && _videoEncoders.SupportsHevc)
                {
                    // H.265 precisa de bem menos banda para a mesma imagem.
                    video.Encoder = _videoEncoders.CreateHevc(width, height, bitrate * 6 / 10, VideoFrameRate, out error);
                    if (video.Encoder is null)
                    {
                        _logger.LogWarning("H.265 unavailable ({error}). Trying H.264.", error);
                    }
                }
                if (video.Encoder is null)
                {
                    video.Encoder = _videoEncoders.Create(width, height, bitrate, VideoFrameRate, out error);
                }
                if (video.Encoder is null)
                {
                    await FallBackToJpeg(viewer, video, error ?? "Não foi possível abrir o codificador de vídeo.");
                    return null;
                }
                // O visualizador decodifica o que realmente saiu (pode ter pedido H.265 e recebido H.264).
                viewer.VideoCodec = video.Encoder.Codec;
                forceKey = true;
                _logger.LogInformation("{codec} encoder {name} started at {width}x{height}.", video.Encoder.Codec, video.Encoder.Name, width, height);
                await viewer.SendDto(new VideoCodecDto { Codec = video.Encoder.Codec, Encoder = video.Encoder.Name }, DtoType.VideoCodecState);
            }

            packet = video.Encoder.Encode(frame, forceKey, out isKeyFrame);
        }
        catch (Exception ex) when (video.Encoder?.Codec == VideoCodecs.Hevc)
        {
            // H.265 falhou no meio: segue em H.264 em vez de voltar direto ao JPEG.
            _logger.LogError(ex, "H.265 encoding failed. Switching to H.264.");
            video.Reset();
            viewer.VideoCodec = VideoCodecs.H264;
            viewer.KeyFrameRequested = true;
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Video encoding failed. Falling back to JPEG.");
            await FallBackToJpeg(viewer, video, "O codificador de vídeo falhou (" + ex.Message + "). Continuando em JPEG.");
            return null;
        }

        if (isKeyFrame)
        {
            viewer.KeyFrameRequested = false;
        }
        if (packet.Length == 0)
        {
            return null;
        }

        viewer.AppendSentFrame(new SentFrame(packet.Length, _systemTime.Now));

        using var frameStream = _recycleStreams.GetStream();
        using var writer = new BinaryWriter(frameStream);
        writer.Write(packet.Length);
        writer.Write(VideoFrames.H264Marker);
        writer.Write(isKeyFrame ? 1f : 0f);
        writer.Write((float)video.Encoder!.Width);
        writer.Write((float)video.Encoder.Height);
        writer.Write(DateTimeOffset.Now.ToUnixTimeMilliseconds());
        writer.Write(packet);
        return frameStream.ToArray();
    }

    private async Task FallBackToJpeg(IViewer viewer, VideoState video, string reason)
    {
        video.Reset();
        viewer.VideoCodec = VideoCodecs.Jpeg;
        viewer.KeyFrameRequested = false;
        viewer.Capturer.CaptureFullscreen = true;
        await viewer.SendDto(new VideoCodecDto { Codec = VideoCodecs.Jpeg, Message = reason }, DtoType.VideoCodecState);
    }

    private Task HandleWindowsSessionEndingMessage(object subscriber, WindowsSessionEndingMessage arg)
    {
        _logger.LogInformation("Windows session ending.  Stopping screen cast.");
        _isWindowsSessionEnding = true;
        return Task.CompletedTask;
    }

    private Task HandleWindowsSessionSwitchedMessage(object subscriber, WindowsSessionSwitchedMessage arg)
    {
        _logger.LogInformation("Windows session switched.  Stopping screen cast.");
        _isWindowsSessionEnding = true;
        return Task.CompletedTask;
    }

    private async Task LogMetrics(IViewer viewer, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            await viewer.CalculateMetrics();

            var metrics = new SessionMetricsDto(
                Math.Round(viewer.CurrentMbps, 2),
                viewer.CurrentFps,
                viewer.RoundTripLatency.TotalMilliseconds,
                viewer.Capturer.IsGpuAccelerated);

            _logger.LogDebug(
                "Current Mbps: {currentMbps}.  " +
                "Current FPS: {currentFps}.  " +
                "Roundtrip Latency: {roundTripLatency}ms.  " +
                "Image Quality: {imageQuality}",
                metrics.Mbps,
                metrics.Fps,
                metrics.RoundTripLatency,
                viewer.ImageQuality);


            await viewer.SendSessionMetrics(metrics);
        }
    }
}
