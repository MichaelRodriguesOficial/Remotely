using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Timer = System.Timers.Timer;
namespace Monitaris.Shared.Utilities;

/// <summary>
/// Roda a ação só depois de <c>wait</c> sem novas chamadas com a mesma chave.
/// A chave é global: componentes com várias instâncias passam uma chave própria.
/// </summary>
public static class Debouncer
{
    private static readonly ConcurrentDictionary<string, Timer> _timers = new();

    public static void Debounce(TimeSpan wait, Action action, [CallerMemberName] string key = "")
    {
        Debounce(wait, () => { action(); return Task.CompletedTask; }, key);
    }

    public static void Debounce(TimeSpan wait, Func<Task> func, [CallerMemberName] string key = "")
    {
        if (_timers.TryRemove(key, out var previous))
        {
            previous.Stop();
            previous.Dispose();
        }

        var timer = new Timer(wait.TotalMilliseconds)
        {
            AutoReset = false
        };
        timer.Elapsed += (s, e) =>
        {
            if (_timers.TryRemove(new KeyValuePair<string, Timer>(key, timer)))
            {
                timer.Dispose();
            }
            _ = func();
        };
        _timers[key] = timer;
        timer.Start();
    }
}
