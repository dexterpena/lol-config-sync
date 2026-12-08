using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Sync;
using LolConfigSync.Core.Tests.Fakes;
using static LolConfigSync.Core.Tests.Fakes.EngineHarness;

namespace LolConfigSync.Core.Tests.Sync;

public sealed class SyncEngineMainActionsTests : IDisposable
{
    private readonly EngineHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<FakeLeagueGateway> LoggedInAsync(Account account, FakeAccountState state)
    {
        var gw = new FakeLeagueGateway(account, state);
        await _h.Engine.OnConnectedAsync(gw, default);
        _h.Time.Advance(SyncEngine.PostPushSettle);
        return gw;
    }

    private void SetRegistryState(Account account, AccountSyncState state)
    {
        var registry = _h.Store.LoadAccounts();
        registry.Upsert(account, _h.Time.GetUtcNow());
        registry.SetState(account.Puuid, state);
        _h.Store.SaveAccounts(registry);
    }

    private AccountSyncState RegistryState(string puuid) => _h.Store.LoadAccounts().StateOf(puuid);
    private double MainScale() => _h.Store.LoadMainSetup()!.GameSettings["HUD"]!["GlobalScale"]!.GetValue<double>();
    private double MainVolume() => _h.Store.LoadMainSetup()!.GameSettings["Volume"]!["MasterVolume"]!.GetValue<double>();
    private static double Scale(FakeLeagueGateway gw) => gw.State.Game["HUD"]!["GlobalScale"]!.GetValue<double>();
    private DateTimeOffset MainCapturedAt() => _h.Store.LoadMainSetup()!.CapturedAt;
    private string MainSetupPath => Path.Combine(_h.Store.RootDir, "main-setup.json");

    /// <summary>Alt logged in and synced to main, then changes HUD scale and master volume.</summary>
    private async Task<FakeLeagueGateway> ChangedAltAsync()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Alt, AltState());
        gw.State.Game["HUD"]!["GlobalScale"] = 0.9;
        gw.State.Game["Volume"]!["MasterVolume"] = 0.8;
        return gw;
    }

    [Fact]
    public async Task Preview_lists_differences_for_secondary()
    {
        await ChangedAltAsync();

        var preview = await _h.Engine.PreviewMainUpdateAsync(default);

        Assert.Equal(Alt.Puuid, preview.Account.Puuid);
        var keys = preview.Items.Select(i => i.Key?.Name).ToList();
        Assert.Contains("GlobalScale", keys);
        Assert.Contains("MasterVolume", keys);
        Assert.Equal(2, preview.Items.Count);
    }

    [Fact]
    public async Task Apply_of_every_item_marks_Synced()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);

        await _h.Engine.ApplyMainUpdateAsync(preview, preview.Items, default);

        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt.Puuid));
    }

    [Fact]
    public async Task Apply_refuses_stale_preview()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        _h.Time.Advance(TimeSpan.FromMinutes(1));
        var edited = _h.Store.LoadMainSetup()!;
        await _h.Engine.SaveEditedSetupAsync(edited, _h.Store.LoadSettings(), default);
        var before = await File.ReadAllBytesAsync(MainSetupPath);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _h.Engine.ApplyMainUpdateAsync(preview, preview.Items, default));

        Assert.Equal("Main changed since you reviewed it. Review again.", ex.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(MainSetupPath));
    }

    [Fact]
    public async Task Undo_pushes_to_Synced_account_the_restored_setup_was_captured_from()
    {
        _h.SeedMainSetup(s => { s.CapturedFromPuuid = Alt.Puuid; s.CapturedFromRiotId = Alt.RiotId; });
        _h.SeedMainSetup(s => s.GameSettings["HUD"]!["GlobalScale"] = 0.6);
        var gw = await LoggedInAsync(Alt, AltState());
        Assert.Equal(0.6, Scale(gw));

        await _h.Engine.UndoMainUpdateAsync("puuid-other", MainCapturedAt(), default);

        Assert.Equal(0.5, Scale(gw));
        Assert.Contains($"Main setup updated from {Alt.RiotId}", _h.Notifications);
    }

    [Fact]
    public async Task MakeMain_with_unknown_previous_main_writes_no_nameless_entry()
    {
        _h.SetSettings(s => { s.MainAccountPuuid = "puuid-ghost"; s.MainAccountRiotId = null; });
        await ChangedAltAsync();

        await _h.Engine.MakeMainAsync(default);

        Assert.DoesNotContain("puuid-ghost", _h.Store.LoadAccounts().Accounts.Keys);
        Assert.Equal(Alt.Puuid, _h.Store.LoadSettings().MainAccountPuuid);
    }

    [Fact]
    public async Task MakeMain_names_never_seen_previous_main_from_settings()
    {
        _h.SetSettings(s => { s.MainAccountPuuid = "puuid-ghost"; s.MainAccountRiotId = "Ghost#NA1"; });
        await ChangedAltAsync();

        await _h.Engine.MakeMainAsync(default);

        var ghost = _h.Store.LoadAccounts().Accounts["puuid-ghost"];
        Assert.Equal("Ghost#NA1", ghost.RiotId);
        Assert.Equal(AccountSyncState.OwnSettings, ghost.State);
    }

    [Fact]
    public async Task Apply_writes_only_picked_items_and_leaves_unpicked_as_Changed()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        var scale = preview.Items.Single(i => i.Key?.Name == "GlobalScale");

        await _h.Engine.ApplyMainUpdateAsync(preview, [scale], default);

        Assert.Equal(0.9, MainScale());
        Assert.Equal(0.3, MainVolume());
        var main = _h.Store.LoadMainSetup()!;
        Assert.Equal(Alt.Puuid, main.CapturedFromPuuid);
        Assert.Equal(_h.Time.GetUtcNow(), main.CapturedAt);
        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt.Puuid)); // master volume still differs
        Assert.Contains($"Main setup updated from {Alt.RiotId}", _h.Notifications);
        Assert.Equal($"Main setup updated from {Alt.RiotId}", _h.Engine.Status.Detail);
    }

    [Fact]
    public async Task Apply_refuses_when_account_changed()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        var before = await File.ReadAllBytesAsync(MainSetupPath);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _h.Engine.ApplyMainUpdateAsync(preview with { Account = Main }, preview.Items, default));

        Assert.Equal("The logged-in account changed", ex.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(MainSetupPath));
    }

    [Fact]
    public async Task Apply_with_empty_pick_is_noop()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        var capturedAt = _h.Store.LoadMainSetup()!.CapturedAt;
        _h.Time.Advance(TimeSpan.FromMinutes(1));

        await _h.Engine.ApplyMainUpdateAsync(preview, [], default);

        Assert.Equal(capturedAt, _h.Store.LoadMainSetup()!.CapturedAt);
        Assert.Equal(0.5, MainScale());
    }

    [Fact]
    public async Task Preview_on_main_account_throws()
    {
        _h.SeedMainSetup();
        await LoggedInAsync(Main, MainState());

        await Assert.ThrowsAsync<InvalidOperationException>(() => _h.Engine.PreviewMainUpdateAsync(default));
    }

    [Fact]
    public async Task Preview_in_game_throws()
    {
        var gw = await ChangedAltAsync();
        gw.Phase = "InProgress";

        await Assert.ThrowsAsync<InvalidOperationException>(() => _h.Engine.PreviewMainUpdateAsync(default));
    }

    [Fact]
    public async Task MakeMain_switches_main_and_marks_previous_OwnSettings()
    {
        var gw = await ChangedAltAsync();

        await _h.Engine.MakeMainAsync(default);

        var settings = _h.Store.LoadSettings();
        Assert.Equal(Alt.Puuid, settings.MainAccountPuuid);
        Assert.Equal(Alt.RiotId, settings.MainAccountRiotId);
        Assert.Equal(AccountSyncState.OwnSettings, RegistryState(Main.Puuid));
        Assert.Equal(AccountSyncState.Synced, RegistryState(Alt.Puuid));
        Assert.True(_h.Engine.Status.IsMain);
        Assert.Equal(0.9, MainScale());
        Assert.Equal(0.9, Scale(gw));
        Assert.Contains($"Main setup updated from {Alt.RiotId}", _h.Notifications);
    }

    [Fact]
    public async Task Main_change_pushes_to_logged_in_Synced_account_and_notifies()
    {
        _h.SeedMainSetup();
        _h.SeedMainSetup(s => s.GameSettings["HUD"]!["GlobalScale"] = 0.6);
        var gw = await LoggedInAsync(Alt, AltState());
        Assert.Equal(0.6, Scale(gw));

        await _h.Engine.UndoMainUpdateAsync("puuid-other", MainCapturedAt(), default);

        Assert.Equal(0.5, Scale(gw));
        Assert.Contains(_h.Notifications, n => n.StartsWith("Main setup updated from", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Main_change_does_not_push_to_OwnSettings_account()
    {
        _h.SeedMainSetup();
        _h.SeedMainSetup(s => s.GameSettings["HUD"]!["GlobalScale"] = 0.6);
        SetRegistryState(Alt, AccountSyncState.OwnSettings);
        var gw = await LoggedInAsync(Alt, AltState());
        var backups = _h.Store.ListBackups().Count;

        await _h.Engine.UndoMainUpdateAsync("puuid-other", MainCapturedAt(), default);

        Assert.Equal(0.9, Scale(gw));
        Assert.Equal(backups, _h.Store.ListBackups().Count);
        Assert.Equal(AccountSyncState.OwnSettings, RegistryState(Alt.Puuid));
    }

    // ---- main identity is engine-owned ----

    [Fact]
    public async Task Stale_settings_save_after_MakeMain_keeps_new_main()
    {
        await ChangedAltAsync();
        var stale = _h.Store.LoadSettings(); // still names Dex as main
        Assert.Equal(Main.Puuid, stale.MainAccountPuuid);
        await _h.Engine.MakeMainAsync(default);

        stale.StartWithWindows = true;
        _h.Store.SaveSettings(stale);

        var settings = _h.Store.LoadSettings();
        Assert.Equal(Alt.Puuid, settings.MainAccountPuuid);
        Assert.Equal(Alt.RiotId, settings.MainAccountRiotId);
        Assert.True(settings.StartWithWindows);
    }

    [Fact]
    public async Task Stale_settings_save_with_no_main_does_not_clear_main()
    {
        await ChangedAltAsync();
        await _h.Engine.MakeMainAsync(default);

        _h.Store.SaveSettings(new AppSettings());

        Assert.Equal(Alt.Puuid, _h.Store.LoadSettings().MainAccountPuuid);
        Assert.Equal(Alt.RiotId, _h.Store.LoadSettings().MainAccountRiotId);
    }

    [Fact]
    public async Task Edited_setup_saved_with_stale_settings_keeps_main()
    {
        await ChangedAltAsync();
        var staleSettings = new AppSettings { MainAccountPuuid = Main.Puuid, MainAccountRiotId = Main.RiotId };
        await _h.Engine.MakeMainAsync(default);

        await _h.Engine.SaveEditedSetupAsync(_h.Store.LoadMainSetup()!, staleSettings, default);

        Assert.Equal(Alt.Puuid, _h.Store.LoadSettings().MainAccountPuuid);
    }

    // ---- restore is blocked on main ----

    [Fact]
    public async Task Restore_on_main_account_is_refused_and_changes_nothing()
    {
        _h.SeedMainSetup();
        var gw = await LoggedInAsync(Main, MainState());
        var original = _h.Store.ListBackups().Single(b => b.IsOriginal && b.Puuid == Main.Puuid);
        gw.State.Game["HUD"]!["GlobalScale"] = 0.7;
        var calls = gw.Calls.Count;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _h.Engine.RestoreBackupAsync(original.Path, default));

        Assert.Equal("This is your main account. Make another account main first to restore it.", ex.Message);
        Assert.Equal(calls, gw.Calls.Count);
        Assert.Equal(0.7, Scale(gw));
    }

    // ---- undo only undoes what Update main wrote ----

    [Fact]
    public async Task Apply_returns_CapturedAt_it_wrote()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        _h.Time.Advance(TimeSpan.FromMinutes(1));

        var written = await _h.Engine.ApplyMainUpdateAsync(preview, preview.Items, default);

        Assert.Equal(_h.Store.LoadMainSetup()!.CapturedAt, written);
        Assert.Equal(_h.Time.GetUtcNow(), written);
    }

    [Fact]
    public async Task Undo_refuses_when_main_changed_again()
    {
        await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        var written = await _h.Engine.ApplyMainUpdateAsync(preview, preview.Items, default);
        _h.Time.Advance(TimeSpan.FromMinutes(1));
        await _h.Engine.SaveEditedSetupAsync(_h.Store.LoadMainSetup()!, _h.Store.LoadSettings(), default);
        var before = await File.ReadAllBytesAsync(MainSetupPath);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _h.Engine.UndoMainUpdateAsync(Alt.Puuid, written, default));

        Assert.Equal("Main changed again, so it can't be undone.", ex.Message);
        Assert.Equal(before, await File.ReadAllBytesAsync(MainSetupPath));
    }

    // ---- make main waits for the game ----

    [Fact]
    public async Task MakeMain_in_game_throws_and_keeps_main()
    {
        var gw = await ChangedAltAsync();
        gw.Phase = "InProgress";
        var before = await File.ReadAllBytesAsync(MainSetupPath);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _h.Engine.MakeMainAsync(default));

        Assert.Equal("Finish your game first, then make this account main.", ex.Message);
        Assert.Equal(Main.Puuid, _h.Store.LoadSettings().MainAccountPuuid);
        Assert.Equal(before, await File.ReadAllBytesAsync(MainSetupPath));
    }

    // ---- preview before any push this session ----

    [Fact]
    public async Task Preview_before_first_push_shows_client_setting_differences()
    {
        _h.SeedMainSetup();
        SetRegistryState(Alt, AccountSyncState.OwnSettings); // not pushed to on login
        var state = AltState();
        state.Client["lol-perks"] = Obj("""{"data":{"x":2},"schemaVersion":1}""");
        await LoggedInAsync(Alt, state);

        var preview = await _h.Engine.PreviewMainUpdateAsync(default);

        Assert.Contains(preview.Items, i => i.Section == SyncSection.ClientSettings);
    }

    [Fact]
    public async Task Preview_before_first_push_hides_client_settings_in_a_newer_format()
    {
        _h.SeedMainSetup();
        SetRegistryState(Alt, AccountSyncState.OwnSettings);
        var state = AltState();
        state.Client["lol-perks"] = Obj("""{"data":{"x":2},"schemaVersion":2}""");
        await LoggedInAsync(Alt, state);

        var preview = await _h.Engine.PreviewMainUpdateAsync(default);

        Assert.DoesNotContain(preview.Items, i => i.Section == SyncSection.ClientSettings);
    }

    [Fact]
    public async Task Undo_restores_previous_main_and_marks_source_Changed()
    {
        var gw = await ChangedAltAsync();
        var preview = await _h.Engine.PreviewMainUpdateAsync(default);
        var written = await _h.Engine.ApplyMainUpdateAsync(preview, preview.Items, default);
        Assert.Equal(0.9, MainScale());

        await _h.Engine.UndoMainUpdateAsync(Alt.Puuid, written, default);

        Assert.Equal(0.5, MainScale());
        Assert.Equal(_h.Time.GetUtcNow(), _h.Store.LoadMainSetup()!.CapturedAt);
        Assert.Equal(AccountSyncState.Changed, RegistryState(Alt.Puuid));
        Assert.Equal(AccountSyncState.Changed, _h.Engine.Status.AccountState);
        Assert.Equal(0.9, Scale(gw)); // a Changed account is not pushed to
        Assert.Contains($"Main setup updated from {Main.RiotId}", _h.Notifications);
    }
}
