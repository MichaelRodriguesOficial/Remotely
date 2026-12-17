using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using SIPSorcery.Net;

namespace Remotely.Desktop.Shared.Services;

/// <summary>
/// Conexão direta (beta): a imagem e o som vão do computador direto para o navegador do técnico
/// por um canal de dados WebRTC, sem passar pelo servidor. O navegador faz a oferta e o computador
/// responde; a negociação passa pelos hubs, que só deixam o visualizador desta sessão falar com
/// este computador. Teclado, mouse e permissões continuam passando pelo servidor.
/// Se o canal não abrir ou cair, tudo volta a passar pelo servidor.
/// </summary>
public interface IRtcPeerService
{
    Task HandleSignal(string viewerId, string kind, string payload, string iceConfig);

    /// <summary>O canal direto com este visualizador está aberto.</summary>
    bool IsOpen(string viewerId);

    /// <summary>Envia pelo canal direto, se aberto. Falso: mande pelo servidor.</summary>
    Task<bool> TrySend(string viewerId, byte[] data);

    void Close(string viewerId);
}

internal sealed class RtcPeerService : IRtcPeerService
{
    // Acima disso a rede direta não está dando conta: espera um pouco antes de mandar mais.
    private const ulong MaxBuffered = 4 * 1024 * 1024;
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(3);

    private readonly IAppState _appState;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<RtcPeerService> _logger;
    private readonly ConcurrentDictionary<string, Peer> _peers = new();

    public RtcPeerService(IAppState appState, IServiceProvider serviceProvider, ILogger<RtcPeerService> logger)
    {
        _appState = appState;
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    private HubConnection? Hub =>
        (_serviceProvider.GetService(typeof(IDesktopHubConnection)) as IDesktopHubConnection)?.Connection;

    public bool IsOpen(string viewerId) =>
        _peers.TryGetValue(viewerId, out var peer) && peer.Channel is { readyState: RTCDataChannelState.open };

    public async Task HandleSignal(string viewerId, string kind, string payload, string iceConfig)
    {
        try
        {
            // Só visualizadores já aceitos nesta sessão.
            if (!_appState.Viewers.ContainsKey(viewerId))
            {
                return;
            }

            if (kind == "offer")
            {
                await AnswerOffer(viewerId, payload, iceConfig);
            }
            else if (kind == "candidate" && _peers.TryGetValue(viewerId, out var peer))
            {
                var candidate = ParseCandidate(payload);
                if (candidate is not null)
                {
                    peer.Connection.addIceCandidate(candidate);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Direct connection (beta) signal failed for viewer {viewerId}.", viewerId);
            Close(viewerId);
        }
    }

    public async Task<bool> TrySend(string viewerId, byte[] data)
    {
        if (!_peers.TryGetValue(viewerId, out var peer) ||
            peer.Channel is not { readyState: RTCDataChannelState.open } channel)
        {
            return false;
        }

        try
        {
            var waitUntil = DateTimeOffset.UtcNow + MaxWait;
            while (channel.bufferedAmount > MaxBuffered)
            {
                if (DateTimeOffset.UtcNow > waitUntil || channel.readyState != RTCDataChannelState.open)
                {
                    _logger.LogWarning("Direct connection (beta) is not keeping up. Falling back to the server.");
                    Close(viewerId);
                    return false;
                }
                await Task.Delay(10);
            }
            channel.send(data);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Direct connection (beta) send failed. Falling back to the server.");
            Close(viewerId);
            return false;
        }
    }

    public void Close(string viewerId)
    {
        if (_peers.TryRemove(viewerId, out var peer))
        {
            peer.Dispose();
            // A imagem volta pelo servidor: começa de um quadro-chave.
            if (_appState.Viewers.TryGetValue(viewerId, out var viewer))
            {
                viewer.KeyFrameRequested = true;
                viewer.Capturer.CaptureFullscreen = true;
            }
        }
    }

    private async Task AnswerOffer(string viewerId, string payload, string iceConfig)
    {
        Close(viewerId);

        var hub = Hub;
        if (hub is null || string.IsNullOrWhiteSpace(iceConfig))
        {
            return;
        }

        var configuration = BuildConfiguration(iceConfig);
        if (configuration is null)
        {
            return;
        }

        using var doc = JsonDocument.Parse(payload);
        var sdp = doc.RootElement.TryGetProperty("sdp", out var sdpProp) ? sdpProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(sdp))
        {
            return;
        }

        var pc = new RTCPeerConnection(configuration);
        var peer = new Peer(pc);
        _peers[viewerId] = peer;

        pc.onicecandidate += candidate =>
        {
            if (candidate is null || Hub is not { } signal)
            {
                return;
            }
            var json = new System.Text.Json.Nodes.JsonObject
            {
                ["candidate"] = "candidate:" + candidate.ToString(),
                ["sdpMid"] = candidate.sdpMid ?? candidate.sdpMLineIndex.ToString(),
                ["sdpMLineIndex"] = candidate.sdpMLineIndex
            }.ToJsonString();
            _ = signal.SendAsync("SendRtcSignalToViewer", viewerId, "candidate", json);
        };

        pc.ondatachannel += channel =>
        {
            peer.Channel = channel;
            channel.onopen += () =>
            {
                _logger.LogInformation("Direct connection (beta) open for viewer {viewerId}.", viewerId);
                if (_appState.Viewers.TryGetValue(viewerId, out var viewer))
                {
                    viewer.KeyFrameRequested = true;
                    viewer.Capturer.CaptureFullscreen = true;
                }
            };
            channel.onclose += () => Close(viewerId);
            if (channel.readyState == RTCDataChannelState.open &&
                _appState.Viewers.TryGetValue(viewerId, out var openViewer))
            {
                openViewer.KeyFrameRequested = true;
                openViewer.Capturer.CaptureFullscreen = true;
            }
        };

        pc.onconnectionstatechange += state =>
        {
            if (state is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed or RTCPeerConnectionState.disconnected)
            {
                if (_peers.TryGetValue(viewerId, out var current) && ReferenceEquals(current, peer))
                {
                    Close(viewerId);
                }
            }
        };

        var result = pc.setRemoteDescription(new RTCSessionDescriptionInit
        {
            type = RTCSdpType.offer,
            sdp = sdp
        });
        if (result != SetDescriptionResultEnum.OK)
        {
            _logger.LogWarning("Direct connection (beta): offer rejected ({result}).", result);
            Close(viewerId);
            return;
        }

        var answer = pc.createAnswer();
        await pc.setLocalDescription(answer);

        var answerJson = new System.Text.Json.Nodes.JsonObject
        {
            ["type"] = "answer",
            ["sdp"] = answer.sdp
        }.ToJsonString();
        await hub.SendAsync("SendRtcSignalToViewer", viewerId, "answer", answerJson);
    }

    private static RTCConfiguration? BuildConfiguration(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("Enabled", out var enabled) || !enabled.GetBoolean())
        {
            return null;
        }

        var servers = new List<RTCIceServer>();
        if (root.TryGetProperty("IceServers", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                var username = item.TryGetProperty("Username", out var u) ? u.GetString() : null;
                var credential = item.TryGetProperty("Credential", out var c) ? c.GetString() : null;
                if (!item.TryGetProperty("Urls", out var urls) || urls.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                foreach (var url in urls.EnumerateArray())
                {
                    var value = url.GetString();
                    // Aqui só STUN e TURN por UDP; TCP e TLS ficam para o navegador.
                    if (string.IsNullOrWhiteSpace(value) ||
                        value.StartsWith("turns:", StringComparison.OrdinalIgnoreCase) ||
                        (value.Contains("?transport=", StringComparison.OrdinalIgnoreCase) &&
                         !value.EndsWith("?transport=udp", StringComparison.OrdinalIgnoreCase)) ||
                        !STUNUri.TryParse(value, out _))
                    {
                        continue;
                    }
                    servers.Add(new RTCIceServer
                    {
                        urls = value,
                        username = username,
                        credential = credential,
                        credentialType = RTCIceCredentialType.password
                    });
                }
            }
        }

        return new RTCConfiguration
        {
            iceServers = servers,
            X_GatherTimeoutMs = 5000
        };
    }

    private static RTCIceCandidateInit? ParseCandidate(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var candidate = root.TryGetProperty("candidate", out var c) ? c.GetString() : null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            // Fim dos candidatos do navegador.
            return null;
        }
        return new RTCIceCandidateInit
        {
            candidate = candidate,
            sdpMid = root.TryGetProperty("sdpMid", out var mid) && mid.ValueKind == JsonValueKind.String ? mid.GetString() : "0",
            sdpMLineIndex = root.TryGetProperty("sdpMLineIndex", out var idx) && idx.ValueKind == JsonValueKind.Number ? idx.GetUInt16() : (ushort)0,
            usernameFragment = root.TryGetProperty("usernameFragment", out var uf) && uf.ValueKind == JsonValueKind.String ? uf.GetString() : null
        };
    }

    private sealed class Peer(RTCPeerConnection connection) : IDisposable
    {
        public RTCPeerConnection Connection { get; } = connection;
        public RTCDataChannel? Channel { get; set; }

        public void Dispose()
        {
            try
            {
                Channel?.close();
            }
            catch
            {
                // Já fechado.
            }
            try
            {
                Connection.close();
            }
            catch
            {
                // Já fechado.
            }
        }
    }
}
