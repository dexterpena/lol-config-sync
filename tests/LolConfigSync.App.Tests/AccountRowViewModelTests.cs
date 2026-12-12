using LolConfigSync.App.ViewModels;
using LolConfigSync.Core.Model;

namespace LolConfigSync.App.Tests;

public class PillTests
{
    [Theory]
    [InlineData(AccountSyncState.Synced, "✓ In sync with main", "PillSynced")]
    [InlineData(AccountSyncState.Changed, "● Differs from main", "PillChanged")]
    [InlineData(AccountSyncState.OwnSettings, "⊘ Not synced", "PillNotSynced")]
    [InlineData(AccountSyncState.NeverSynced, "○ Never synced", "PillNotSynced")]
    public void Secondary_accounts_show_their_state(AccountSyncState state, string text, string style)
    {
        Assert.Equal(new Pill(text, style), Pill.For(state, isMain: false));
    }

    [Fact]
    public void Synced_secondary_with_warnings_shows_warning_pill()
    {
        Assert.Equal(new Pill("⚠ Synced with warnings", "PillChanged"), Pill.For(AccountSyncState.Synced, isMain: false, hasWarnings: true));
    }

    [Theory]
    [InlineData(AccountSyncState.Synced)]
    [InlineData(AccountSyncState.OwnSettings)]
    public void Main_account_always_shows_main(AccountSyncState state)
    {
        Assert.Equal(new Pill("★ Main account", "PillMain"), Pill.For(state, isMain: true));
        Assert.Equal(new Pill("★ Main account", "PillMain"), Pill.For(state, isMain: true, hasWarnings: true));
    }
}

public class AccountRowViewModelTests
{
    private readonly List<string> _calls = [];

    private AccountRowViewModel Row(AccountSyncState state = AccountSyncState.Synced, bool isMain = false, bool loggedIn = true,
        string? original = "orig.json", string riotId = "Alt#EUW", DateTimeOffset lastSeen = default, DateTimeOffset? syncedAt = null) =>
        new("puuid-1",
            new KnownAccount { RiotId = riotId, State = state, LastSeen = lastSeen, LastSyncedAt = syncedAt },
            isMain, loggedIn, original,
            new AccountRowActions(
                MakeMain: r => { _calls.Add("make " + r.Puuid); return Task.CompletedTask; },
                RestoreOriginal: r => { _calls.Add("restore " + r.Puuid); return Task.CompletedTask; },
                ShowBackups: r => _calls.Add("backups " + r.Puuid),
                SyncToMain: () => { _calls.Add("sync"); return Task.CompletedTask; },
                OnError: e => _calls.Add("error " + e.Message)));

    [Fact]
    public void Logged_in_secondary_can_do_everything()
    {
        var row = Row();
        Assert.True(row.MakeMainCommand.CanExecute(null));
        Assert.True(row.RestoreOriginalCommand.CanExecute(null));
        Assert.True(row.SyncToMainCommand.CanExecute(null));
        Assert.True(row.BackupsCommand.CanExecute(null));
    }

    [Fact]
    public void Logged_out_rows_only_offer_backups_and_say_why()
    {
        var row = Row(loggedIn: false);
        Assert.False(row.MakeMainCommand.CanExecute(null));
        Assert.False(row.RestoreOriginalCommand.CanExecute(null));
        Assert.False(row.SyncToMainCommand.CanExecute(null));
        Assert.True(row.BackupsCommand.CanExecute(null));
        Assert.Equal("Log into Alt#EUW to restore", row.RestoreOriginalToolTip);
        Assert.Equal("Log into Alt#EUW to make it your main account", row.MakeMainToolTip);
        Assert.Equal("Log into Alt#EUW to sync it", row.SyncToMainToolTip);
    }

    [Fact]
    public void Main_row_cannot_be_made_main_restored_or_synced()
    {
        var row = Row(isMain: true);
        Assert.False(row.MakeMainCommand.CanExecute(null));
        Assert.False(row.RestoreOriginalCommand.CanExecute(null));
        Assert.False(row.SyncToMainCommand.CanExecute(null));
        Assert.Equal("★ Main account", row.PillText);
        Assert.Equal("Alt#EUW is already your main account", row.MakeMainToolTip);
    }

    [Fact]
    public void Restore_needs_an_original_backup()
    {
        var row = Row(original: null);
        Assert.False(row.RestoreOriginalCommand.CanExecute(null));
        Assert.Equal("There's no backup of Alt#EUW from before its first sync", row.RestoreOriginalToolTip);
    }

    [Fact]
    public void Commands_pass_the_row_to_their_actions()
    {
        var row = Row();
        row.MakeMainCommand.Execute(null);
        row.RestoreOriginalCommand.Execute(null);
        row.BackupsCommand.Execute(null);
        row.SyncToMainCommand.Execute(null);
        Assert.Equal(["make puuid-1", "restore puuid-1", "backups puuid-1", "sync"], _calls);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData("alt", true)]
    [InlineData(" EUW ", true)]
    [InlineData("#euw", true)]
    [InlineData("smurf", false)]
    public void Search_matches_any_part_of_the_riot_id_ignoring_case(string? query, bool expected)
    {
        Assert.Equal(expected, Row().Matches(query));
    }

    [Fact]
    public void Empty_riot_id_reads_as_unknown_account()
    {
        var row = Row(riotId: "");
        Assert.Equal("Unknown account", row.RiotId);
        Assert.Equal("U", row.Initial);
        Assert.Equal("More actions for Unknown account", row.MoreActionsName);
    }

    [Fact]
    public void Detail_shows_last_sync_for_synced_secondaries()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var row = Row(syncedAt: now.AddHours(-2));
        row.RefreshDetail(now);
        Assert.StartsWith("Synced ", row.Detail);
    }

    [Fact]
    public void Detail_shows_last_seen_for_logged_out_accounts_and_nothing_when_logged_in()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var away = Row(state: AccountSyncState.Changed, loggedIn: false, lastSeen: now.AddDays(-1));
        away.RefreshDetail(now);
        Assert.StartsWith("Seen ", away.Detail);

        var here = Row(state: AccountSyncState.Changed, lastSeen: now.AddDays(-1));
        here.RefreshDetail(now);
        Assert.Equal("", here.Detail);
    }

    [Fact]
    public void Main_row_never_shows_a_synced_time()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var row = Row(isMain: true, syncedAt: now.AddHours(-1));
        row.RefreshDetail(now);
        Assert.DoesNotContain("Synced", row.Detail);
    }
}
