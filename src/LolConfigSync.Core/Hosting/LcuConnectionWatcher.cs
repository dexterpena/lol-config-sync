using LolConfigSync.Core.Lcu;

namespace LolConfigSync.Core.Hosting;

/// <summary>Serializes discovery, connection, login retries and cleanup. Only scan for installs while offline.</summary>
public sealed class LcuConnectionWatcher(
    Func<IEnumerable<string>> findInstalls, TimeProvider time, Func<string, LockfileInfo, Task<bool>> tryConnect,
    Func<Task> disconnect, Func<Task> refresh) : IDisposable
{
    public LcuConnectionWatcher(string installDir, TimeProvider time, Func<LockfileInfo, Task<bool>> tryConnect)
        : this(() => [installDir], time, (_, info) => tryConnect(info), () => Task.CompletedTask, () => Task.CompletedTask) { }

    public event Action? Disconnected;

    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private ITimer? _timer;
    private volatile string? _connectedDir;
    private LockfileInfo? _connectedInfo;
    private volatile bool _dropped;
    private string? _lastFailure;

    public bool IsConnected => _connectedDir is not null && !_dropped;

    internal Task LastPoll { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        _timer = time.CreateTimer(_ => Poll(), null, PollInterval, PollInterval);
        Poll();
    }

    // Can arrive even before tryConnect returns. Only the next connection attempt clears this flag.
    public void MarkDisconnected() => _dropped = true;

    private void Poll()
    {
        lock (_gate)
        {
            if (_timer is null || !LastPoll.IsCompleted) return;
            LastPoll = Task.Run(PollAsync);
        }
    }

    private async Task PollAsync()
    {
        try
        {
            if (_connectedDir is { } current)
            {
                if (!_dropped && ReadLockfile(current) == _connectedInfo)
                {
                    await refresh().ConfigureAwait(false);
                    _lastFailure = null;
                    return;
                }

                _connectedDir = null;
                _connectedInfo = null;
                await disconnect().ConfigureAwait(false);
                Disconnected?.Invoke();
            }

            foreach (var dir in findInstalls())
            {
                if (ReadLockfile(dir) is not { } info) continue;
                _dropped = false;
                if (!await tryConnect(dir, info).ConfigureAwait(false)) continue;
                _connectedInfo = info;
                _connectedDir = dir;
                _lastFailure = null;
                return;
            }
        }
        catch (Exception e)
        {
            // A transient process, file or API error must not stop discovery or flood the log.
            var reason = e is LcuException api ? $"HTTP {api.StatusCode} for {api.Path}" : e.GetType().Name;
            ReportFailure($"League detection failed ({reason}). Retrying.");
        }
    }

    private LockfileInfo? ReadLockfile(string dir)
    {
        try
        {
            using var stream = new FileStream(Path.Combine(dir, "lockfile"), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            if (LockfileInfo.TryParse(reader.ReadToEnd(), out var info)) return info;
            ReportFailure($"Incomplete League lockfile in {dir}. Retrying.");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ReportFailure($"Cannot read League lockfile in {dir} ({e.GetType().Name}). Retrying.");
        }
        return null;
    }

    internal void ReportFailure(string message)
    {
        if (message == _lastFailure) return;
        FileLog.Error(message);
        _lastFailure = message;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
