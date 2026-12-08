using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Storage;
using LolConfigSync.Core.Tests.Fakes;

namespace LolConfigSync.Core.Tests.Storage;

public sealed class AccountRegistryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lcs-registry-" + Guid.NewGuid().ToString("N"));
    private AppDataStore Store => new(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Upsert_then_reload_round_trips_state()
    {
        var t = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
        var registry = Store.LoadAccounts();
        registry.Upsert(new Account("puuid-alt", "Alt#EUW", 2, 55), t);
        registry.SetState("puuid-alt", AccountSyncState.Changed, t);
        Store.SaveAccounts(registry);

        var loaded = Store.LoadAccounts();

        Assert.Equal(AccountSyncState.Changed, loaded.StateOf("puuid-alt"));
        Assert.Equal("Alt#EUW", loaded.Accounts["puuid-alt"].RiotId);
        Assert.Equal(55, loaded.Accounts["puuid-alt"].ProfileIconId);
        Assert.Equal(t, loaded.Accounts["puuid-alt"].LastSyncedAt);
    }

    [Fact]
    public void Upsert_keeps_state_and_refreshes_details()
    {
        var registry = new AccountRegistry();
        var t = DateTimeOffset.UnixEpoch;
        registry.Upsert(new Account("p", "Old#NA1", 1, 1), t);
        registry.SetState("p", AccountSyncState.OwnSettings);

        registry.Upsert(new Account("p", "New#NA1", 1, 2), t.AddHours(1));

        Assert.Equal(AccountSyncState.OwnSettings, registry.StateOf("p"));
        Assert.Equal("New#NA1", registry.Accounts["p"].RiotId);
        Assert.Equal(t.AddHours(1), registry.Accounts["p"].LastSeen);
    }

    [Fact]
    public void Unknown_account_is_NeverSynced()
    {
        Assert.Equal(AccountSyncState.NeverSynced, new AccountRegistry().StateOf("nobody"));
        Assert.Empty(Store.LoadAccounts().Accounts);
    }

    [Fact]
    public void KnownAccounts_includes_backup_only_accounts()
    {
        var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        Store.SaveBackup(new SetupSnapshot { CapturedAt = at, CapturedFromPuuid = "puuid-x", CapturedFromRiotId = "Old#NA1" });
        var registry = Store.LoadAccounts();
        registry.Upsert(new Account("puuid-alt", "Alt#EUW", 2), at);
        Store.SaveAccounts(registry);

        var known = Store.KnownAccounts();

        var x = Assert.Single(known, k => k.Puuid == "puuid-x").Account;
        Assert.Equal(AccountSyncState.NeverSynced, x.State);
        Assert.Equal("Old#NA1", x.RiotId);
        Assert.Equal(at, x.LastSeen);
        Assert.Contains(known, k => k.Puuid == "puuid-alt");
    }

    [Fact]
    public void KnownAccounts_prefers_registry_over_backups()
    {
        var at = DateTimeOffset.UnixEpoch;
        Store.SaveBackup(new SetupSnapshot { CapturedAt = at, CapturedFromPuuid = "p", CapturedFromRiotId = "P#NA1" });
        var registry = Store.LoadAccounts();
        registry.Upsert(new Account("p", "P#NA1", 1), at);
        registry.SetState("p", AccountSyncState.Synced, at);
        Store.SaveAccounts(registry);

        var only = Assert.Single(Store.KnownAccounts());

        Assert.Equal(AccountSyncState.Synced, only.Account.State);
    }

    [Fact]
    public void EnsureMainAccount_migrates_from_main_setup()
    {
        using var h = new EngineHarness();
        h.SeedMainSetup();
        Assert.Null(h.Store.LoadSettings().MainAccountPuuid);

        h.Store.EnsureMainAccount();

        var settings = h.Store.LoadSettings();
        Assert.Equal("puuid-main", settings.MainAccountPuuid);
        Assert.Equal("Dex#NA1", settings.MainAccountRiotId);
    }

    [Fact]
    public void EnsureMainAccount_keeps_existing_choice()
    {
        using var h = new EngineHarness();
        h.SeedMainSetup();
        h.SetSettings(s =>
        {
            s.MainAccountPuuid = "puuid-alt";
            s.MainAccountRiotId = "Alt#EUW";
        });

        h.Store.EnsureMainAccount();

        Assert.Equal("puuid-alt", h.Store.LoadSettings().MainAccountPuuid);
        Assert.Equal("Alt#EUW", h.Store.LoadSettings().MainAccountRiotId);
    }

    [Fact]
    public void EnsureMainAccount_without_main_setup_leaves_main_unset()
    {
        Store.EnsureMainAccount();

        Assert.Null(Store.LoadSettings().MainAccountPuuid);
    }
}
