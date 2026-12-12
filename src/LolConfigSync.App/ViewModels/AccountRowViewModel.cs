using System.Windows.Input;
using System.Windows.Media;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Presentation;
using LolConfigSync.Core.Sync;

namespace LolConfigSync.App.ViewModels;

/// <summary>The label and theme style of an account's sync-state pill. Colour is never the only signal: each has a glyph and words.</summary>
public sealed record Pill(string Text, string StyleKey)
{
    public static Pill For(AccountSyncState state, bool isMain, bool hasWarnings = false) => isMain
        ? new("★ Main account", "PillMain")
        : state switch
        {
            AccountSyncState.Synced when hasWarnings => new("⚠ Synced with warnings", "PillChanged"),
            AccountSyncState.Synced => new("✓ In sync with main", "PillSynced"),
            AccountSyncState.Changed => new("● Differs from main", "PillChanged"),
            AccountSyncState.NeverSynced => new("○ Never synced", "PillNotSynced"),
            _ => new("⊘ Not synced", "PillNotSynced"),
        };
}

/// <summary>What one account row's actions do. Each takes the row it was invoked from.</summary>
public sealed record AccountRowActions(
    Func<AccountRowViewModel, Task> MakeMain,
    Func<AccountRowViewModel, Task> RestoreOriginal,
    Action<AccountRowViewModel> ShowBackups,
    Func<Task> SyncToMain,
    Action<Exception> OnError);

/// <summary>One account in the Accounts panel: who it is, how it relates to main, and its ⋯ menu.</summary>
public sealed class AccountRowViewModel : ObservableObject
{
    private readonly KnownAccount _account;
    private ImageSource? _icon;
    private string _detail = "";

    public AccountRowViewModel(string puuid, KnownAccount account, bool isMain, bool isLoggedIn, string? originalBackupPath,
        AccountRowActions actions, bool hasWarnings = false)
    {
        _account = account;
        Puuid = puuid;
        RiotId = string.IsNullOrEmpty(account.RiotId) ? "Unknown account" : account.RiotId;
        IsMain = isMain;
        IsLoggedIn = isLoggedIn;
        OriginalBackupPath = originalBackupPath;
        var pill = Pill.For(account.State, isMain, hasWarnings);
        PillText = pill.Text;
        PillStyleKey = pill.StyleKey;

        MakeMainCommand = new RelayCommand(() => actions.MakeMain(this), () => IsLoggedIn && !IsMain, actions.OnError);
        RestoreOriginalCommand = new RelayCommand(() => actions.RestoreOriginal(this), () => !IsMain && IsLoggedIn && OriginalBackupPath is not null,
            actions.OnError);
        BackupsCommand = new RelayCommand(() => actions.ShowBackups(this));
        SyncToMainCommand = new RelayCommand(actions.SyncToMain, () => IsLoggedIn && !IsMain, actions.OnError);
        RefreshDetail(DateTimeOffset.Now);
    }

    public string Puuid { get; }
    public string RiotId { get; }
    public bool IsMain { get; }
    public bool IsLoggedIn { get; }
    public string? OriginalBackupPath { get; }
    public string PillText { get; }
    public string PillStyleKey { get; }
    public DateTimeOffset LastSeen => _account.LastSeen;

    /// <summary>First letter of the Riot ID, shown until (or instead of) the profile icon.</summary>
    public string Initial => RiotId[..1].ToUpperInvariant();
    public int ProfileIconId => _account.ProfileIconId;

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (Set(ref _icon, value)) Raise(nameof(HasIcon));
        }
    }

    public bool HasIcon => _icon is not null;

    /// <summary>When it last synced or was last seen, e.g. "Synced 2 hours ago".</summary>
    public string Detail
    {
        get => _detail;
        private set => Set(ref _detail, value);
    }

    public string MoreActionsName => $"More actions for {RiotId}";

    public ICommand MakeMainCommand { get; }
    public ICommand RestoreOriginalCommand { get; }
    public ICommand BackupsCommand { get; }
    public ICommand SyncToMainCommand { get; }

    public string MakeMainToolTip => IsMain ? $"{RiotId} is already your main account"
        : IsLoggedIn ? $"Use {RiotId}'s settings as the main setup"
        : $"Log into {RiotId} to make it your main account";

    public string RestoreOriginalToolTip => IsMain ? SyncEngine.MainRestoreBlocked
        : !IsLoggedIn ? $"Log into {RiotId} to restore"
        : OriginalBackupPath is null ? $"There's no backup of {RiotId} from before its first sync"
        : $"Put back {RiotId}'s settings from before its first sync";

    public string BackupsToolTip => $"See and restore {RiotId}'s backups";

    public string SyncToMainToolTip => IsMain ? $"{RiotId} is the main account"
        : IsLoggedIn ? $"Apply your main setup to {RiotId}"
        : $"Log into {RiotId} to sync it";

    /// <summary>Whether the Accounts search box should show this row: blank matches all, otherwise any part of the Riot ID, ignoring case.</summary>
    public bool Matches(string? query) =>
        string.IsNullOrWhiteSpace(query) || RiotId.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    public void RefreshDetail(DateTimeOffset now) =>
        Detail = _account.State == AccountSyncState.Synced && _account.LastSyncedAt is { } synced && !IsMain
            ? $"Synced {StatusText.Ago(now - synced)}"
            : IsLoggedIn || _account.LastSeen == default ? "" : $"Seen {StatusText.Ago(now - _account.LastSeen)}";
}
