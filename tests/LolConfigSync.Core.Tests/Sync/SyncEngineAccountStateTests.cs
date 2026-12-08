using System.Text.Json.Nodes;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Sync;
using LolConfigSync.Core.Tests.Fakes;
using static LolConfigSync.Core.Tests.Fakes.EngineHarness;

namespace LolConfigSync.Core.Tests.Sync;

public sealed class SyncEngineAccountStateTests : IDisposable
{
    private const string GameUri = "/lol-game-settings/v1/game-settings";
    private readonly EngineHarness _h = new();

    public SyncEngineAccountStateTests()
    {
        _h.Engine.AccountsChanged += () => AccountsChangedCount++;
    }

    private int AccountsChangedCount { get; set; }

    public void Dispose() => _h.Dispose();

    private async Task<FakeLeagueGateway> LoggedInAsync(Account account, FakeAccountState state)
    {
        var gw = new FakeLeagueGateway(account, state);
        await _h.Engine.OnConnectedAsync(gw, default);
        _h.Time.Advance(SyncEngine.PostPushSettle);
        return gw;
    }

    /// <summary>Changes HUD scale on the account (in League and as an LCU event) and waits for the flush.</summary>
    private async Task ChangeScaleAsync(FakeLeagueGateway gw, double scale)
    {
        gw.State.Game["HUD"]!["GlobalScale"] = scale;
        await _h.Engine.HandleLcuEventAsync(Event(GameUri, new JsonObject { ["HUD"] = new JsonObject { ["GlobalScale"] = scale } }), default);
        _h.Time.Advance(SyncEngine.CaptureDebounce);
        await _h.Engine.PendingFlush;
    }

    private void SetRegistryState(Account account, AccountSyncState state)
    {
        var registry = _h.Store.LoadAccounts();
        registry.Upsert(account, _h.Time.GetUtcNow());
        registry.SetState(account.Puuid, state);
        _h.Store.SaveAccounts(registry);
    }

    private AccountSyncState RegistryState(Account account) => _h.Store.LoadAccounts().StateOf(account.Puuid);
    private double MainScale() => _h.Store.LoadMainSetup()!.GameSettings["HUD"]!["GlobalScale"]!.GetValue<double>();

    [Fact]
    public async Task Secondary_change_does_not_touch_main_and_marks_Changed()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Alt, AltState());
        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));

        await ChangeScaleAsync(gw, 0.9);

        Assert.Equal(0.5, MainScale());
        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt));
        Assert.Equal(AccountSyncState.Changed, _h.Engine.Status.AccountState);
        Assert.False(_h.Engine.Status.IsMain);
    }

    [Fact]
    public async Task Reverting_secondary_change_returns_to_Synced()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Alt, AltState());
        await ChangeScaleAsync(gw, 0.9);
        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt));

        await ChangeScaleAsync(gw, 0.5);

        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
        Assert.Equal(AccountSyncState.Synced, _h.Engine.Status.AccountState);
    }

    [Fact]
    public async Task Main_account_change_updates_main()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Main, MainState());
        Assert.True(_h.Engine.Status.IsMain);

        await ChangeScaleAsync(gw, 0.9);

        Assert.Equal(0.9, MainScale());
        Assert.Equal(AccountSyncState.Synced, RegistryState(Main));
    }

    [Fact]
    public async Task OwnSettings_account_is_not_pushed_on_login()
    {
        _h.SeedMainSetup();
        SetRegistryState(Alt, AccountSyncState.OwnSettings);

        var gw = await LoggedInAsync(Alt, AltState());

        Assert.Equal(0.9, gw.State.Game["HUD"]!["GlobalScale"]!.GetValue<double>());
        Assert.Empty(_h.Store.ListBackups());
        Assert.Equal(SyncState.Synced, _h.Engine.Status.State);
        Assert.Equal(AccountSyncState.OwnSettings, _h.Engine.Status.AccountState);
        Assert.Equal(AccountSyncState.OwnSettings, RegistryState(Alt));

        // Nothing is captured or compared on an account that keeps its own settings.
        await ChangeScaleAsync(gw, 0.7);
        Assert.Equal(AccountSyncState.OwnSettings, RegistryState(Alt));
        Assert.Equal(0.5, MainScale());
    }

    [Fact]
    public async Task Editing_main_does_not_push_to_OwnSettings_account()
    {
        _h.SeedMainSetup();
        SetRegistryState(Alt, AccountSyncState.OwnSettings);
        var gw = await LoggedInAsync(Alt, AltState());
        var edited = _h.Store.LoadMainSetup()!;
        edited.GameSettings["HUD"]!["GlobalScale"] = 0.33;

        await _h.Engine.SaveEditedSetupAsync(edited, _h.Store.LoadSettings(), default);

        Assert.Equal(0.33, MainScale());
        Assert.Equal(0.9, gw.State.Game["HUD"]!["GlobalScale"]!.GetValue<double>());
    }

    [Fact]
    public async Task Sync_now_pushes_OwnSettings_account_and_marks_Synced()
    {
        _h.SeedMainSetup();
        SetRegistryState(Alt, AccountSyncState.OwnSettings);
        var gw = await LoggedInAsync(Alt, AltState());

        await _h.Engine.PushMainSetupAsync(default);

        Assert.Equal(0.5, gw.State.Game["HUD"]!["GlobalScale"]!.GetValue<double>());
        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
        Assert.Equal(AccountSyncState.Synced, _h.Engine.Status.AccountState);
    }

    [Fact]
    public async Task Restore_marks_account_OwnSettings()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Alt, AltState());
        var backup = _h.Store.ListBackups().Single(b => b.Puuid == Alt.Puuid && !b.IsOriginal);

        var status = await _h.Engine.RestoreBackupAsync(backup.Path, default);

        Assert.Equal(0.9, gw.State.Game["HUD"]!["GlobalScale"]!.GetValue<double>());
        Assert.Equal(AccountSyncState.OwnSettings, RegistryState(Alt));
        Assert.Equal(AccountSyncState.OwnSettings, status.AccountState);
    }

    [Fact]
    public async Task First_login_of_new_account_pushes_and_marks_Synced()
    {
        _h.SeedMainSetup();
        var changes = AccountsChangedCount;

        var gw = await LoggedInAsync(Alt, AltState());

        Assert.Equal(0.5, gw.State.Game["HUD"]!["GlobalScale"]!.GetValue<double>());
        var known = _h.Store.LoadAccounts().Accounts[Alt.Puuid];
        Assert.Equal(AccountSyncState.Synced, known.State);
        Assert.NotNull(known.LastSyncedAt);
        Assert.Equal(Alt.RiotId, known.RiotId);
        Assert.True(AccountsChangedCount > changes);
    }

    [Fact]
    public async Task Rune_difference_with_runes_toggled_off_stays_Synced()
    {
        _h.SeedMainSetup();
        _h.SetSettings(s => s.EnabledSections.Remove(SyncSection.RunePages));
        var gw = await LoggedInAsync(Alt, AltState());
        Assert.Equal(["AltPage"], gw.State.Pages.Select(p => p!["name"]!.GetValue<string>()));

        await ChangeScaleAsync(gw, 0.9);
        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt));
        await ChangeScaleAsync(gw, 0.5);

        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
    }

    [Fact]
    public async Task Unreadable_rune_pages_do_not_count_as_drift()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Alt, AltState());
        gw.FailingReads.Add("runes");
        gw.State.Pages = [Obj("""{"id":5,"name":"Other","primaryStyleId":8000,"subStyleId":8200,"selectedPerkIds":[3]}""")];

        await ChangeScaleAsync(gw, 0.9);
        await ChangeScaleAsync(gw, 0.5);

        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
    }

    [Fact]
    public async Task Pages_the_account_has_no_room_for_are_not_drift()
    {
        _h.SeedMainSetup(s => s.RunePages.Add(Obj("""{"id":2,"name":"Second","primaryStyleId":8000,"subStyleId":8200,"selectedPerkIds":[4]}""")));
        var state = AltState();
        state.Capacity = 2; // one slot is kept free for Porofessor, so one page fits
        var gw = await LoggedInAsync(Alt, state);

        await ChangeScaleAsync(gw, 0.9);
        await ChangeScaleAsync(gw, 0.5);

        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
    }

    [Fact]
    public async Task Client_categories_the_push_does_not_sync_are_not_drift()
    {
        const string party = "lol-parties-game-select";
        _h.SeedMainSetup(s => s.ClientSettings[party] = Obj("""{"data":{"seen":true},"schemaVersion":1}"""));
        var state = AltState();
        state.Client[party] = Obj("""{"data":{"seen":false},"schemaVersion":2}"""); // different format: skipped
        state.Client["lol-tft"] = Obj("""{"data":{"x":1},"schemaVersion":1}""");     // main has no value
        var gw = await LoggedInAsync(Alt, state);

        await ChangeScaleAsync(gw, 0.9);
        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt));
        await ChangeScaleAsync(gw, 0.5);

        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
    }

    [Fact]
    public async Task State_is_kept_when_neither_game_settings_nor_hotkeys_can_be_read()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Alt, AltState());
        await ChangeScaleAsync(gw, 0.9);
        gw.FailingReads.UnionWith(["game", "input"]);

        await ChangeScaleAsync(gw, 0.5);

        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt));
    }

    [Fact]
    public async Task Upgraded_user_main_is_migrated_and_secondary_cannot_overwrite_it()
    {
        _h.SeedMainSetup();
        Assert.Null(_h.Store.LoadSettings().MainAccountPuuid);

        var gw = await LoggedInAsync(Alt, AltState());
        await ChangeScaleAsync(gw, 0.9);

        Assert.Equal(0.5, MainScale());
        Assert.Equal(Main.Puuid, _h.Store.LoadSettings().MainAccountPuuid);
    }

    [Fact]
    public async Task Adopting_on_first_run_sets_main_account()
    {
        _h.Engine.FirstRunPrompt = (_, _) => Task.FromResult(true);
        await _h.Engine.OnConnectedAsync(new FakeLeagueGateway(Alt, AltState()), default);
        await _h.Engine.PendingPrompt;

        var settings = _h.Store.LoadSettings();
        Assert.Equal(Alt.Puuid, settings.MainAccountPuuid);
        Assert.Equal(Alt.RiotId, settings.MainAccountRiotId);
        Assert.True(_h.Engine.Status.IsMain);
        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt));
    }
}
