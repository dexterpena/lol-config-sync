using LolConfigSync.Core.Hosting;
using LolConfigSync.Core.Lcu;
using Microsoft.Extensions.Time.Testing;

namespace LolConfigSync.Core.Tests.Hosting;

public sealed class LcuConnectionWatcherTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lcs-watch-").FullName;
    private readonly FakeTimeProvider _time = new();
    private readonly List<LockfileInfo> _attempts = [];
    private readonly Queue<bool> _results = new();
    private int _disconnects;
    private readonly LcuConnectionWatcher _watcher;

    private readonly List<string> _dirs = [];
    private int _refreshes;

    public LcuConnectionWatcherTests()
    {
        _dirs.Add(_dir);
        _watcher = new LcuConnectionWatcher(() => _dirs, _time, (_, info) =>
        {
            _attempts.Add(info);
            return Task.FromResult(_results.Count == 0 || _results.Dequeue());
        }, () => { _disconnects++; return Task.CompletedTask; }, () => { _refreshes++; return Task.CompletedTask; });
    }

    public void Dispose()
    {
        _watcher.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private void WriteLockfile(int port) =>
        File.WriteAllText(Path.Combine(_dir, "lockfile"), $"LeagueClient:100:{port}:pw:https");

    private async Task TickAsync()
    {
        _time.Advance(TimeSpan.FromSeconds(2));
        await _watcher.LastPoll;
    }

    [Fact]
    public async Task Close_during_initial_sync_does_not_leave_a_dead_connection_marked_connected()
    {
        WriteLockfile(5000);
        var completion = new TaskCompletionSource<bool>();
        var started = new TaskCompletionSource();
        var attempts = 0;
        using var watcher = new LcuConnectionWatcher(_dir, _time, _ =>
        {
            attempts++;
            started.TrySetResult();
            return completion.Task;
        });

        watcher.Start();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        watcher.MarkDisconnected();
        completion.SetResult(true);
        await watcher.LastPoll;
        Assert.False(watcher.IsConnected);

        _time.Advance(LcuConnectionWatcher.PollInterval);
        await watcher.LastPoll;
        Assert.True(watcher.IsConnected);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task Partial_lockfile_is_retried_after_client_finishes_writing()
    {
        File.WriteAllText(Path.Combine(_dir, "lockfile"), "LeagueClient:100:5000:pw:");
        _watcher.Start();
        await _watcher.LastPoll;
        Assert.Empty(_attempts);
        WriteLockfile(5000);
        await TickAsync();
        Assert.True(_watcher.IsConnected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Detects_custom_install_in_either_start_order(bool leagueFirst)
    {
        _dirs.Clear();
        WriteLockfile(5000);
        if (leagueFirst) _dirs.Add(_dir);
        _watcher.Start();
        await _watcher.LastPoll;
        Assert.Equal(leagueFirst, _watcher.IsConnected);
        if (!leagueFirst) _dirs.Add(_dir);
        await TickAsync();
        await TickAsync();
        Assert.Equal(5000, Assert.Single(_attempts).Port);
        Assert.True(_refreshes >= 1);
    }

    [Fact]
    public async Task Stale_install_does_not_hide_a_second_live_install()
    {
        WriteLockfile(5000);
        var active = Directory.CreateDirectory(Path.Combine(_dir, "live")).FullName;
        File.WriteAllText(Path.Combine(active, "lockfile"), "LeagueClient:101:6000:pw:https");
        _dirs.Add(active);
        _results.Enqueue(false);
        _watcher.Start();
        await _watcher.LastPoll;
        await TickAsync();
        Assert.Equal([5000, 6000], _attempts.Select(a => a.Port));
        Assert.True(_watcher.IsConnected);
        Assert.Equal(1, _refreshes);
    }

    [Fact]
    public async Task Connects_when_lockfile_appears()
    {
        _watcher.Start();
        await TickAsync();
        Assert.Empty(_attempts);

        WriteLockfile(5000);
        await TickAsync();
        await TickAsync();

        Assert.Equal(5000, Assert.Single(_attempts).Port);
        Assert.True(_watcher.IsConnected);
    }

    [Fact]
    public async Task Stale_lockfile_retries()
    {
        WriteLockfile(5000);
        _results.Enqueue(false);
        _results.Enqueue(true);

        _watcher.Start();
        await _watcher.LastPoll;
        Assert.False(_watcher.IsConnected);

        await TickAsync();
        await TickAsync();

        Assert.Equal(2, _attempts.Count);
        Assert.True(_watcher.IsConnected);
    }

    [Fact]
    public async Task Disconnects_when_lockfile_removed()
    {
        WriteLockfile(5000);
        _watcher.Start();
        await _watcher.LastPoll;

        File.Delete(Path.Combine(_dir, "lockfile"));
        await TickAsync();

        Assert.False(_watcher.IsConnected);
        Assert.Equal(1, _disconnects);
    }

    [Fact]
    public async Task Reconnects_when_lockfile_changes()
    {
        WriteLockfile(5000);
        _watcher.Start();
        await _watcher.LastPoll;

        WriteLockfile(6000);
        await TickAsync();

        Assert.Equal([5000, 6000], _attempts.Select(a => a.Port));
        Assert.Equal(1, _disconnects);
        Assert.True(_watcher.IsConnected);
    }

    [Fact]
    public async Task External_disconnect_allows_reconnect_to_same_lockfile()
    {
        WriteLockfile(5000);
        _watcher.Start();
        await _watcher.LastPoll;

        _watcher.MarkDisconnected();
        await TickAsync();

        Assert.Equal(2, _attempts.Count);
        Assert.True(_watcher.IsConnected);
    }
}
