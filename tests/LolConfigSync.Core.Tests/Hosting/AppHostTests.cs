using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using LolConfigSync.Core.Hosting;
using LolConfigSync.Core.Lcu;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Storage;
using LolConfigSync.Core.Sync;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace LolConfigSync.Core.Tests.Hosting;

/// <summary>Real loopback TLS and WebSocket, isolated from installed clients and user settings.</summary>
public sealed class AppHostTests
{
    [Fact]
    public async Task Sandbox_never_starts_discovery()
    {
        var time = new FakeTimeProvider();
        var searches = 0;
        await using var host = new AppHost(new AppDataStore(Path.GetTempPath()), null, time, false,
            _ => { searches++; return []; });
        await host.StartAsync();
        time.Advance(LcuConnectionWatcher.PollInterval);
        await host.LastPoll;
        Assert.Equal(0, searches);
        Assert.Equal(SyncState.WaitingForClient, host.Engine.Status.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Finds_account_without_events_and_reconnects_after_restart(bool leagueFirst)
    {
        var time = new FakeTimeProvider();
        var root = Directory.CreateTempSubdirectory("lcs-host-");
        try
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
            // Windows TLS needs a key backed by a key container.
            using var certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
            await using var server = builder.Build();
            int ready = leagueFirst ? 1 : 0;
            int subscriptions = 0;
            var resubscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.UseWebSockets();
            server.MapGet("/", async context =>
            {
                using var socket = await context.WebSockets.AcceptWebSocketAsync("wamp");
                var buffer = new byte[128];
                var frame = await socket.ReceiveAsync(buffer, context.RequestAborted);
                if (Encoding.UTF8.GetString(buffer, 0, frame.Count) == WampMessage.SubscribeAll
                    && Interlocked.Increment(ref subscriptions) == 2) resubscribed.TrySetResult();
                try { await socket.ReceiveAsync(buffer, context.RequestAborted); }
                catch (WebSocketException) { }
            });
            server.MapGet(LeagueGateway.CurrentSummoner, () => Volatile.Read(ref ready) == 0
                ? Results.StatusCode(503)
                : Results.Json(new { puuid = "p", gameName = "Test", tagLine = "NA1", summonerId = 1 }));
            server.MapGet(LeagueGateway.GameflowPhase, () => Results.Json("Lobby"));
            server.MapGet(LeagueGateway.GameSettingsReady, () => Results.Json(true));
            await server.StartAsync();

            var dir = root.CreateSubdirectory("custom").FullName;
            var path = Path.Combine(dir, "lockfile");
            void StartClient() => File.WriteAllText(path, $"LeagueClient:1:{new Uri(server.Urls.Single()).Port}:test:https");
            if (leagueFirst) StartClient();
            await using var host = new AppHost(new AppDataStore(root.FullName), null, time, true, _ => [dir]);
            int prompts = 0;
            host.Engine.FirstRunPrompt = (_, _) => { prompts++; return Task.FromResult(false); };
            async Task Tick()
            {
                time.Advance(LcuConnectionWatcher.PollInterval);
                await host.LastPoll.WaitAsync(TimeSpan.FromSeconds(10));
            }

            await host.StartAsync();
            await host.LastPoll.WaitAsync(TimeSpan.FromSeconds(10));
            if (!leagueFirst)
            {
                Assert.Equal(SyncState.WaitingForClient, host.Engine.Status.State);
                StartClient();
                await Tick();
                Assert.Equal(SyncState.Connected, host.Engine.Status.State);
                Assert.Null(host.Engine.Status.Account);
                Volatile.Write(ref ready, 1);
                await Tick();
            }
            Assert.Equal("Test#NA1", host.Engine.Status.Account?.RiotId);
            Assert.Equal(dir, host.InstallDir);
            await Tick();
            Assert.Equal(1, prompts);
            File.Delete(path);
            await Tick();
            Assert.Equal(SyncState.WaitingForClient, host.Engine.Status.State);
            StartClient();
            await Tick();
            Assert.Equal("Test#NA1", host.Engine.Status.Account?.RiotId);
            Assert.Equal(2, prompts);
            await resubscribed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
