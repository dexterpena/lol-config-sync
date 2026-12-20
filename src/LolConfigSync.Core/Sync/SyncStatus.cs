using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;

namespace LolConfigSync.Core.Sync;

public enum SyncState
{
    WaitingForClient,
    Connected,
    WaitingForIdle,
    WaitingForSettings,
    Syncing,
    Synced,
    Error,
}

/// <param name="AccountState">How the logged-in account relates to the main account (NeverSynced with no account).</param>
/// <param name="IsMain">True when the logged-in account is the main account.</param>
/// <param name="Detail">The latest main-setup change worth a line in the status card, e.g. "Main setup updated from Alt#EUW".</param>
public sealed record SyncStatus(SyncState State, Account? Account, DateTimeOffset? LastSync, IReadOnlyList<string> Warnings,
    AccountSyncState AccountState = AccountSyncState.NeverSynced, bool IsMain = false, string? Detail = null)
{
    public static SyncStatus Initial { get; } = new(SyncState.WaitingForClient, null, null, []);
}
