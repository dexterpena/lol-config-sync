using LolConfigSync.Core.League;

namespace LolConfigSync.Core.Model;

/// <summary>How an account's settings relate to the main account's.</summary>
public enum AccountSyncState
{
    /// <summary>Main has not been pushed to this account yet.</summary>
    NeverSynced,

    /// <summary>The account matches main.</summary>
    Synced,

    /// <summary>The account differs from main.</summary>
    Changed,

    /// <summary>The account deliberately keeps its own settings and is never pushed to automatically.</summary>
    OwnSettings,
}

/// <summary>An account the app has seen, with its sync state relative to main.</summary>
public sealed class KnownAccount
{
    public string RiotId { get; set; } = "";
    public int ProfileIconId { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public AccountSyncState State { get; set; } = AccountSyncState.NeverSynced;
    public DateTimeOffset? LastSyncedAt { get; set; }
}

/// <summary>Every account the app has seen, keyed by account id (puuid).</summary>
public sealed class AccountRegistry
{
    public Dictionary<string, KnownAccount> Accounts { get; set; } = [];

    /// <summary>Records that <paramref name="account"/> was seen at <paramref name="now"/>, keeping its sync state.</summary>
    public KnownAccount Upsert(Account account, DateTimeOffset now)
    {
        if (!Accounts.TryGetValue(account.Puuid, out var known))
        {
            known = new KnownAccount();
            Accounts[account.Puuid] = known;
        }
        known.RiotId = account.RiotId;
        known.ProfileIconId = account.ProfileIconId;
        known.LastSeen = now;
        return known;
    }

    public AccountSyncState StateOf(string puuid) =>
        Accounts.TryGetValue(puuid, out var known) ? known.State : AccountSyncState.NeverSynced;

    /// <summary>Sets the state of an account already in the registry; <paramref name="syncedAt"/> is kept when null.</summary>
    public void SetState(string puuid, AccountSyncState state, DateTimeOffset? syncedAt = null)
    {
        if (!Accounts.TryGetValue(puuid, out var known))
            throw new KeyNotFoundException($"Account is not in the registry: {puuid}");
        known.State = state;
        if (syncedAt is not null) known.LastSyncedAt = syncedAt;
    }
}
