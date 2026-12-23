using Monitaris.Server.Models;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Monitaris.Server.Services;

public interface IDesktopStreamCache
{

    StreamSignaler GetOrAdd(Guid streamId, Func<Guid, StreamSignaler> createFactory);

    bool TryRemove(Guid streamId, [NotNullWhen(true)] out StreamSignaler? signaler);
    Task<Result<StreamSignaler>> WaitForStreamSession(Guid streamId, string viewerConnectionId, TimeSpan timeout);
}

public class DesktopStreamCache : IDesktopStreamCache
{
    private static readonly ConcurrentDictionary<Guid, StreamSignaler> _streamingSessions = new();
    private readonly ILogger<DesktopStreamCache> _logger;

    public DesktopStreamCache(ILogger<DesktopStreamCache> logger)
    {
        _logger = logger;
    }

    public StreamSignaler GetOrAdd(Guid streamId, Func<Guid, StreamSignaler> createFactory)
    {
        return _streamingSessions.GetOrAdd(streamId, createFactory);
    }

    public bool TryRemove(Guid streamId, [NotNullWhen(true)] out StreamSignaler? signaler)
    {
        return _streamingSessions.TryRemove(streamId, out signaler);
    }

    public async Task<Result<StreamSignaler>> WaitForStreamSession(Guid streamId, string viewerConnectionId, TimeSpan timeout)
    {
        var session = _streamingSessions.GetOrAdd(streamId, key => new StreamSignaler(streamId));
        session.ViewerConnectionId = viewerConnectionId;

        var waitResult = await session.ReadySignal.WaitAsync(timeout);

        if (!waitResult)
        {
            _logger.LogError("Timed out while waiting for session.");
            return Result.Fail<StreamSignaler>("Timed out while waiting for session.");
        }

        return Result.Ok(session);
    }
}
