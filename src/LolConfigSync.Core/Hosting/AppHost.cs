using System.Threading.Channels;
using LolConfigSync.Core.Files;
using LolConfigSync.Core.Lcu;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Storage;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.Core.Hosting;

/// <summary>Wires the lockfile watcher, LCU connection and event stream to the <see cref="SyncEngine"/>.</summary>
public sealed class AppHost : IAsyncDisposable
{
    private static readonly string[] RelevantPrefixes =
    [
        LeagueGateway.CurrentSummoner,
        LeagueGateway.GameflowPhase,
        "/lol-game-settings/",
        LeagueGateway.RunePages,
        LeagueGateway.ItemSetsPrefix,
        LeagueGateway.ClientSettingsPrefix,
        LeagueGateway.LocalSettingsPrefix,
        LeagueGateway.ChatSettings,
    ];

    private readonly AppDataStore _store;
    private readonly LcuConnectionWatcher _watcher;
    private sealed record ReceivedEvent(LcuEvent Event, LeagueLoginSession Session, CancellationToken Login);
    private readonly Channel<ReceivedEvent> _events = Channel.CreateUnbounded<ReceivedEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private LcuHttpClient? _http;
    private LeagueGateway? _gateway;
    private LcuEventStream? _stream;
    private Task? _eventLoop;
    private string? _readOnlyChecked;
    private volatile string? _preferredDir;

    private readonly bool _connect;

    /// <param name="connect">False for a sandboxed run: never connect to the League client or touch its files.</param>
    public AppHost(AppDataStore store, string? installDir, TimeProvider time, bool connect = true)
        : this(store, installDir, time, connect, LeagueInstallLocator.FindInstalls) { }

    internal AppHost(AppDataStore store, string? installDir, TimeProvider time, bool connect,
        Func<string?, IEnumerable<string>> findInstalls)
    {
        _store = store;
        _connect = connect;
        _preferredDir = installDir;
        var video = new GameCfgVideoFile(() => Path.Combine(
            InstallDir ?? throw new InvalidOperationException("League is disconnected."), "Config", "game.cfg"));
        Engine = new SyncEngine(video, store, time);
        _watcher = new LcuConnectionWatcher(() => findInstalls(_preferredDir), time,
            TryConnectAsync, CloseConnectionAsync, () => Engine.RetryPendingLoginAsync(_cts.Token));
    }

    internal Task LastPoll => _watcher.LastPoll;
    public SyncEngine Engine { get; }
    public string? InstallDir { get; private set; }

    public void PreferInstall(string dir) => _preferredDir = dir;

    public Task StartAsync()
    {
        FileLog.Info(_connect ? "Starting League client detection" : "Starting in sandbox mode");
        _eventLoop = Task.Run(() => PumpEventsAsync(_cts.Token));
        if (_connect) _watcher.Start();
        return Task.CompletedTask;
    }

    private async Task<bool> TryConnectAsync(string dir, LockfileInfo lockfile)
    {
        if (_cts.IsCancellationRequested) return false;
        // The authenticated socket can be ready before the gameflow and summoner plugins.
        var stream = new LcuEventStream(lockfile);
        var session = new LeagueLoginSession();
        stream.Received += e =>
        {
            if (IsRelevant(e.Uri)) _events.Writer.TryWrite(new(e, session, session.Observe(e)));
        };
        stream.Closed += () =>
        {
            session.Close();
            _watcher.MarkDisconnected();
        };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await stream.ConnectAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is System.Net.WebSockets.WebSocketException or HttpRequestException
            or OperationCanceledException or IOException)
        {
            session.Close();
            await stream.DisposeAsync().ConfigureAwait(false);
            if (!_cts.IsCancellationRequested)
                _watcher.ReportFailure($"Cannot connect to League in {dir} on port {lockfile.Port} ({e.GetType().Name}). Retrying.");
            return false;
        }

        _stream = stream;
        InstallDir = dir;
        _http = new LcuHttpClient(lockfile);
        _gateway = new LeagueGateway(_http, Path.Combine(dir, "Config"));
        FileLog.Info($"Connected to League in {dir} on port {lockfile.Port}");
        FixReadOnlySettingsOnce(dir);
        try
        {
            await Engine.OnConnectedAsync(_gateway, session, _cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
        catch (Exception e)
        {
            FileLog.Error("Initial sync failed", e);
        }
        return true;
    }

    private async Task CloseConnectionAsync()
    {
        if (_stream is null) return;
        await Engine.OnDisconnectedAsync().ConfigureAwait(false);
        await _stream.DisposeAsync().ConfigureAwait(false);
        _stream = null;
        _gateway = null;
        _http?.Dispose();
        _http = null;
        InstallDir = null;
        FileLog.Info("League client connection closed");
    }

    /// <summary>The logged-in account's profile icon from the client, or null when not connected or unavailable.</summary>
    public async Task<byte[]?> GetProfileIconAsync(int iconId)
    {
        var gateway = _gateway;
        if (gateway is null) return null;
        try
        {
            return await gateway.GetProfileIconAsync(iconId, _cts.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ObjectDisposedException)
        {
            return null;
        }
    }

    private async Task PumpEventsAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var e in _events.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await Engine.HandleObservedEventAsync(e.Event, e.Session, e.Login, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    FileLog.Error($"Handling {e.Event.Uri} failed", ex);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Undo the common "make PersistedSettings.json read-only" workaround, keeping a copy.</summary>
    private void FixReadOnlySettingsOnce(string dir)
    {
        if (_readOnlyChecked == dir) return;
        _readOnlyChecked = dir;
        var path = Path.Combine(dir, "Config", "PersistedSettings.json");
        try
        {
            if (!File.Exists(path) || !new FileInfo(path).IsReadOnly) return;
            Directory.CreateDirectory(_store.RootDir);
            File.Copy(path, Path.Combine(_store.RootDir, "PersistedSettings.readonly-backup.json"), overwrite: true);
            GameCfgFile.ClearReadOnly(path);
            FileLog.Info("Cleared read-only flag on PersistedSettings.json (copy saved)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            FileLog.Error("Could not clear read-only flag on PersistedSettings.json", e);
        }
    }

    private static bool IsRelevant(string uri) =>
        RelevantPrefixes.Any(p => uri.StartsWith(p, StringComparison.Ordinal));

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        _watcher.Dispose();
        await _watcher.LastPoll.ConfigureAwait(false);
        _events.Writer.TryComplete();
        if (_eventLoop is not null) await _eventLoop.ConfigureAwait(false);
        await CloseConnectionAsync().ConfigureAwait(false);
        Engine.Dispose();
        _cts.Dispose();
    }
}
