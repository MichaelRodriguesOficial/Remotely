using Monitaris.Desktop.Shared.Enums;
using Monitaris.Desktop.Shared.Messages;
using Monitaris.Shared.Models;
using Microsoft.Extensions.Logging;
using Bitbound.SimpleMessenger;
using System.Collections.Concurrent;

namespace Monitaris.Desktop.Shared.Services;

public interface IAppState
{
    event EventHandler<ScreenCastRequest> ScreenCastRequested;

    event EventHandler<IViewer> ViewerAdded;

    event EventHandler<string> ViewerRemoved;
    string AccessKey { get; }
    Dictionary<string, string> ArgDict { get; }
    string Host { get; set; }

    /// <summary>De onde veio o servidor (agente instalado ou embutido no download).</summary>
    Monitaris.Desktop.Shared.Utilities.TrustedServerSource? ServerSource { get; set; }
    bool IsRelaunch { get; }
    AppMode Mode { get; set; }
    string OrganizationId { get; set; }
    string OrganizationName { get; }
    string PipeName { get; }
    string[] RelaunchViewers { get; }
    string RequesterName { get; }
    string SessionId { get; }
    ConcurrentDictionary<string, IViewer> Viewers { get; }

    /// <summary>
    /// Técnicos a caminho: pedido de acesso na tela do usuário ou transmissão começando. Enquanto houver,
    /// esta cópia do app não cede lugar a uma mais nova (senão o pedido some antes do usuário aceitar).
    /// </summary>
    ConcurrentDictionary<string, DateTimeOffset> PendingViewers { get; }

    void Configure(
        string host,
        AppMode mode,
        string sessionId,
        string accessKey,
        string requesterName,
        string organizationName,
        string pipeName,
        bool relaunch,
        string viewers,
        bool elevate);

    void InvokeScreenCastRequested(ScreenCastRequest viewerIdAndRequesterName);
    void InvokeViewerAdded(IViewer viewer);
    void InvokeViewerRemoved(string viewerID);

    /// <summary>O técnico desse viewer fechou a conexão (pode ter sido antes de a sessão começar).</summary>
    void MarkViewerGone(string viewerId);

    /// <summary>Disparado em <see cref="MarkViewerGone"/>: fecha o pedido de conexão daquele técnico, se estiver aberto.</summary>
    event EventHandler<string>? ViewerGone;

    /// <summary>Verdadeiro se o técnico já saiu: a transmissão não deve começar.</summary>
    bool IsViewerGone(string viewerId);
}

public class AppState : IAppState
{
    private readonly Dictionary<string, string> _argDict = new();
    private readonly ILogger<AppState> _logger;
    private string _host = string.Empty;

    private bool _isConfigured;

    public AppState(ILogger<AppState> logger)
    {
        _logger = logger;
    }

    public event EventHandler<ScreenCastRequest>? ScreenCastRequested;

    public event EventHandler<IViewer>? ViewerAdded;

    public event EventHandler<string>? ViewerRemoved;

    public string AccessKey { get; private set; } = string.Empty;

    public Dictionary<string, string> ArgDict
    {
        get
        {
            if (!_argDict.Any())
            {
                ProcessArgs();
            }
            return _argDict;
        }
    }

    public string Host
    {
        get => _host;
        set
        {
            _host = value?.Trim()?.TrimEnd('/') ?? string.Empty;
        }
    }

    public Monitaris.Desktop.Shared.Utilities.TrustedServerSource? ServerSource { get; set; }

    public bool IsRelaunch { get; private set; }
    public AppMode Mode { get; set; }
    public string OrganizationId { get; set; } = string.Empty;
    public string OrganizationName { get; private set; } = string.Empty;

    public string PipeName { get; private set; } = string.Empty;
    public string[] RelaunchViewers { get; private set; } = Array.Empty<string>();
    public string RequesterName { get; private set; } = string.Empty;
    public string SessionId { get; private set; } = string.Empty;
    public ConcurrentDictionary<string, IViewer> Viewers { get; } = new();
    public ConcurrentDictionary<string, DateTimeOffset> PendingViewers { get; } = new();
    public void Configure(
        string host,
        AppMode mode,
        string sessionId,
        string accessKey,
        string requesterName,
        string organizationName,
        string pipeName,
        bool relaunch,
        string viewers,
        bool elevate)
    {
        if (_isConfigured)
        {
            throw new InvalidOperationException("AppState has already been configured.");
        }

        _isConfigured = true;
        Host = host;
        Mode = mode;
        SessionId = sessionId;
        AccessKey = accessKey;
        RequesterName = requesterName;
        OrganizationName = organizationName;
        PipeName = pipeName;
        IsRelaunch = relaunch;
        RelaunchViewers = viewers.Split(",");
    }

    public void InvokeScreenCastRequested(ScreenCastRequest viewerIdAndRequesterName)
    {
        ScreenCastRequested?.Invoke(null, viewerIdAndRequesterName);
    }

    public void InvokeViewerAdded(IViewer viewer)
    {
        ViewerAdded?.Invoke(null, viewer);
    }

    public void InvokeViewerRemoved(string viewerID)
    {
        ViewerRemoved?.Invoke(null, viewerID);
    }

    private readonly ConcurrentDictionary<string, DateTimeOffset> _goneViewers = new();

    public event EventHandler<string>? ViewerGone;

    public void MarkViewerGone(string viewerId)
    {
        if (string.IsNullOrWhiteSpace(viewerId))
        {
            return;
        }

        var now = DateTimeOffset.Now;
        _goneViewers[viewerId] = now;
        try
        {
            ViewerGone?.Invoke(this, viewerId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while notifying that viewer {viewerId} left.", viewerId);
        }

        // IDs de conexão não se repetem; guarda só os recentes para a lista não crescer.
        foreach (var old in _goneViewers.Where(x => now - x.Value > TimeSpan.FromHours(1)).Select(x => x.Key).ToList())
        {
            _goneViewers.TryRemove(old, out _);
        }
    }

    public bool IsViewerGone(string viewerId) =>
        !string.IsNullOrWhiteSpace(viewerId) && _goneViewers.ContainsKey(viewerId);

    private void ProcessArgs()
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        var args = Environment.GetCommandLineArgs()
            .SkipWhile(x => !x.StartsWith("-"))
            .ToArray();

        for (var i = 0; i < args.Length; i += 2)
        {
            try
            {
                var key = args[i];
                if (key != null)
                {
                    if (!key.Contains('-'))
                    {
                        _logger.LogWarning("Command line arguments are invalid.  Key: {key}", key);
                        i -= 1;
                        continue;
                    }

                    key = key.Trim().TrimStart('-').TrimStart('-').ToLower();

                    _argDict.Add(key, args[i + 1].Trim());
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while processing args.");
            }

        }
    }
}
