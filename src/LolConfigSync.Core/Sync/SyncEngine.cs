using System.Text.Json;
using System.Text.Json.Nodes;
using LolConfigSync.Core.Editing;
using LolConfigSync.Core.Files;
using LolConfigSync.Core.Hosting;
using LolConfigSync.Core.Lcu;
using LolConfigSync.Core.League;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Storage;

namespace LolConfigSync.Core.Sync;

/// <summary>What "Update main from this account" would take: the account as read now and how it differs from main.</summary>
/// <param name="MainCapturedAt">Main's CapturedAt when previewed; Apply refuses if main has changed since.</param>
public sealed record MainUpdatePreview(Account Account, SetupSnapshot Current, IReadOnlyList<DiffItem> Items, DateTimeOffset MainCapturedAt);

/// <summary>
/// Pushes the main setup to whichever account logs in and captures the user's changes back.
/// All state changes are serialized behind one lock; call it from any thread.
/// </summary>
/// <remarks>
/// Safety rules: nothing is captured from an account until our push to it has landed and settled,
/// and only for the sections that push actually wrote and League kept. Account changes and
/// disconnects cancel in-flight work so stale results never apply to the wrong account.
/// </remarks>
public sealed class SyncEngine(IVideoSettingsFile video, AppDataStore store, TimeProvider time) : IDisposable
{
    public static readonly IReadOnlySet<string> IdlePhases = new HashSet<string> { "None", "Lobby" };
    public static readonly TimeSpan CaptureDebounce = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan PostPushSettle = TimeSpan.FromSeconds(5);
    private static readonly IReadOnlySet<string> InGamePhases = new HashSet<string> { "InProgress", "Reconnect" };
    public const string MainRestoreBlocked = "This is your main account. Make another account main first to restore it.";
    private static readonly SyncSection[] AllSections = Enum.GetValues<SyncSection>();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private ILeagueGateway? _gateway;
    private volatile LeagueLoginSession? _session;
    private CancellationToken _accountToken;
    private Account? _account;
    private bool _pushPending;
    private bool _promptPending;
    private string _phase = "None";
    private SyncStatus _status = SyncStatus.Initial;
    private AccountSyncState _accountState;
    private bool _isMain;
    private string? _detail;

    // Capture is allowed only for the account we last pushed to, after the settle window,
    // and only for sections that push wrote successfully.
    private string? _pushedPuuid;
    private DateTimeOffset _pushCompletedAt;
    private readonly HashSet<SyncSection> _pushedSections = [];
    private IReadOnlyCollection<string> _capturableClientCategories = [];
    private int? _runeCapacityShortfall;

    private readonly Dictionary<SettingKey, JsonNode?> _pendingValues = [];
    private readonly Dictionary<SettingKey, JsonNode?> _pendingOwn = [];
    private readonly HashSet<string> _pendingClient = [];
    private bool _pendingFullRead;
    private bool _pendingRunes;
    private bool _pendingItemSets;
    private ITimer? _flushTimer;

    public SyncStatus Status => _status;
    public event Action<SyncStatus>? StatusChanged;

    /// <summary>Raised whenever the account registry is saved.</summary>
    public event Action? AccountsChanged;

    /// <summary>A short message worth showing the user (e.g. a tray toast).</summary>
    public event Action<string>? Notify;

    /// <summary>
    /// Asked on first run (only while out of a game): should this account's settings become the main setup?
    /// The token is cancelled if the account changes or the client disconnects while the question is open.
    /// </summary>
    public Func<Account, CancellationToken, Task<bool>>? FirstRunPrompt { get; set; }

    /// <summary>The most recent debounced capture flush (for tests).</summary>
    internal Task PendingFlush { get; private set; } = Task.CompletedTask;

    /// <summary>The most recent first-run prompt (for tests).</summary>
    internal Task PendingPrompt { get; private set; } = Task.CompletedTask;

    // ================= connection lifecycle =================

    public Task OnConnectedAsync(ILeagueGateway gateway, CancellationToken ct) =>
        OnConnectedAsync(gateway, new LeagueLoginSession(), ct);

    internal async Task OnConnectedAsync(ILeagueGateway gateway, LeagueLoginSession session, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ResetConnection();
            _session = session;
            _gateway = gateway;
            SetStatus(SyncState.Connected, null, warnings: []);
            var login = session.Token;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, login);
            var account = await gateway.GetCurrentAccountAsync(linked.Token).ConfigureAwait(false);
            if (account is not null) await HandleLoginAsync(account, login, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Recover when REST was not ready at connect time or a startup event never arrived.</summary>
    internal Task RetryPendingLoginAsync(CancellationToken ct)
    {
        var session = _session;
        if (session is null) return Task.CompletedTask;
        var login = session.Token;
        return LockedAsync(async token =>
        {
            if (session != _session || _gateway is null) return;
            if (_account is null)
            {
                var account = await _gateway.GetCurrentAccountAsync(token).ConfigureAwait(false);
                if (account is null) session.ConfirmLoggedOut(login);
                else await HandleLoginAsync(account, login, token).ConfigureAwait(false);
            }
            else if (_promptPending || _pushPending)
            {
                // A missed logout must not turn a pending sync into a write to another account.
                if ((await _gateway.GetCurrentAccountAsync(token).ConfigureAwait(false))?.Puuid != _account.Puuid) return;
                await ResumePendingAsync(token).ConfigureAwait(false);
            }
        }, ct, login);
    }

    public async Task OnDisconnectedAsync()
    {
        var session = _session;
        session?.Close();
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(session, _session)) return;
            ResetConnection();
            SetStatus(SyncState.WaitingForClient, null, warnings: []);
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task HandleLcuEventAsync(LcuEvent e, CancellationToken ct)
    {
        var session = _session;
        return session is null ? Task.CompletedTask : HandleObservedEventAsync(e, session, session.Observe(e), ct);
    }

    internal Task HandleObservedEventAsync(LcuEvent e, LeagueLoginSession session, CancellationToken login,
        CancellationToken ct) => LockedAsync(async token =>
    {
        if (!ReferenceEquals(session, _session) || _gateway is null) return;
        switch (e.Uri)
        {
            case LeagueGateway.CurrentSummoner:
                await OnSummonerEventAsync(e, login, token).ConfigureAwait(false);
                break;
            case LeagueGateway.GameflowPhase:
                await OnPhaseEventAsync(e, token).ConfigureAwait(false);
                break;
            case LeagueGateway.GameSettingsReady:
                if (e.Data?.GetValueKind() == JsonValueKind.True) await ResumePendingAsync(token).ConfigureAwait(false);
                break;
            case LeagueGateway.GameSettings:
                QueueValues(SettingsKind.Game, e.Data);
                QueueFullRead();
                break;
            case LeagueGateway.InputSettings:
                QueueValues(SettingsKind.Input, e.Data);
                QueueFullRead();
                break;
            case LeagueGateway.RunePages:
                QueueFlag(SyncSection.RunePages, () => _pendingRunes = true);
                break;
            case var uri when uri.StartsWith(LeagueGateway.ItemSetsPrefix, StringComparison.Ordinal):
                QueueFlag(SyncSection.ItemSets, () => _pendingItemSets = true);
                break;
            case LeagueGateway.ChatSettings:
                if (_capturableClientCategories.Contains(SectionMap.SocialCategory))
                    QueueFlag(SyncSection.ClientSettings, () => _pendingClient.Add(SectionMap.SocialCategory));
                break;
            case var uri when uri.StartsWith(LeagueGateway.ClientSettingsPrefix, StringComparison.Ordinal)
                              || uri.StartsWith(LeagueGateway.LocalSettingsPrefix, StringComparison.Ordinal):
                var category = uri.StartsWith(LeagueGateway.LocalSettingsPrefix, StringComparison.Ordinal)
                    ? SectionMap.LocalPrefix + uri[LeagueGateway.LocalSettingsPrefix.Length..]
                    : uri[LeagueGateway.ClientSettingsPrefix.Length..];
                if (_capturableClientCategories.Contains(category))
                {
                    QueueFlag(SyncSection.ClientSettings, () => _pendingClient.Add(category));
                }
                break;
        }
    }, ct, login, accountBound: e.Uri != LeagueGateway.CurrentSummoner);

    // ================= user actions =================

    /// <summary>
    /// "Sync now": push the main setup to the current account (waits until out of a game), even one that
    /// keeps its own settings.
    /// </summary>
    public Task PushMainSetupAsync(CancellationToken ct) => LockedAsync(async token =>
    {
        if (_gateway is null || _account is null) return;
        _pushPending = true;
        await TryPushAsync(token).ConfigureAwait(false);
    }, ct);

    /// <summary>
    /// "Make main": replaces the main setup with the current account's settings and makes it the main account.
    /// The previous main account keeps its own settings until "Sync to main".
    /// </summary>
    public Task MakeMainAsync(CancellationToken ct) => LockedAsync(async token =>
    {
        if (_gateway is null || _account is null) throw new InvalidOperationException("Log into an account first.");
        _phase = await _gateway.GetGameflowPhaseAsync(token).ConfigureAwait(false);
        if (!IdlePhases.Contains(_phase)) throw new InvalidOperationException("Finish your game first, then make this account main.");
        if (!await _gateway.IsGameSettingsReadyAsync(token).ConfigureAwait(false))
            throw new InvalidOperationException("League is still loading your settings. Try again in a moment.");
        var account = _account;
        var settings = store.LoadSettings();
        var previousPuuid = settings.MainAccountPuuid;
        var previousRiotId = settings.MainAccountRiotId;
        ClearPending();
        if (!await AdoptAsync(_gateway, account, token, notify: false).ConfigureAwait(false)) return;
        if (!string.IsNullOrEmpty(previousPuuid) && previousPuuid != account.Puuid)
        {
            // A previous main never seen here is only added when its Riot ID is known, so no nameless entry is written.
            var registry = store.LoadAccounts();
            if (!registry.Accounts.ContainsKey(previousPuuid) && !string.IsNullOrEmpty(previousRiotId))
                registry.Accounts[previousPuuid] = new KnownAccount { RiotId = previousRiotId };
            if (registry.Accounts.ContainsKey(previousPuuid))
            {
                registry.SetState(previousPuuid, AccountSyncState.OwnSettings);
                SaveAccounts(registry);
            }
        }
        await OnMainChangedAsync(account.RiotId, account.Puuid, token).ConfigureAwait(false);
    }, ct);

    /// <summary>
    /// Compares the logged-in account (not main, out of a game) with main, for "Update main from this account".
    /// </summary>
    public async Task<MainUpdatePreview> PreviewMainUpdateAsync(CancellationToken ct)
    {
        MainUpdatePreview? result = null;
        await LockedAsync(async token =>
        {
            if (_gateway is null || _account is null) throw new InvalidOperationException("Log into an account first.");
            if (IsMainAccount(_account)) throw new InvalidOperationException("This is already the main account.");
            _phase = await _gateway.GetGameflowPhaseAsync(token).ConfigureAwait(false);
            if (!IdlePhases.Contains(_phase)) throw new InvalidOperationException("Finish your game first.");
            var main = store.LoadMainSetup() ?? throw new InvalidOperationException("There is no main setup yet.");

            var account = _account;
            var (current, _) = await ReadComparableAsync(_gateway, account, main, _pendingValues, token).ConfigureAwait(false);
            if (current is null) throw new InvalidOperationException("Couldn't read this account's settings. Try again in a moment.");
            var items = MainDiff.Build(main, current, store.LoadSettings(), store.LoadOverrides(), account.Puuid);
            result = new MainUpdatePreview(account, current, items, main.CapturedAt);
        }, ct).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("The logged-in account changed");
    }

    /// <summary>
    /// Copies the picked differences from the previewed account into main and marks that account Synced.
    /// Returns main's CapturedAt after the update (pass it to <see cref="UndoMainUpdateAsync"/>).
    /// </summary>
    public async Task<DateTimeOffset> ApplyMainUpdateAsync(MainUpdatePreview preview, IReadOnlyCollection<DiffItem> picked, CancellationToken ct)
    {
        DateTimeOffset? written = null;
        await LockedAsync(async token =>
        {
            if (_account?.Puuid != preview.Account.Puuid) throw new InvalidOperationException("The logged-in account changed");
            if (picked.Count == 0)
            {
                written = preview.MainCapturedAt;
                return;
            }
            var main = store.LoadMainSetup() ?? throw new InvalidOperationException("There is no main setup yet.");
            if (main.CapturedAt != preview.MainCapturedAt)
                throw new InvalidOperationException("Main changed since you reviewed it. Review again.");
            var account = _account;
            var settings = store.LoadSettings();

            var updated = MainDiff.Apply(main, preview.Current, picked, settings);
            updated.CapturedAt = time.GetUtcNow();
            updated.CapturedFromPuuid = account.Puuid;
            updated.CapturedFromRiotId = account.RiotId;
            token.ThrowIfCancellationRequested();
            store.SaveMainSetup(updated);
            written = updated.CapturedAt;
            // Differences left unpicked keep the account Changed.
            var state = MainDiff.HasDrift(updated, preview.Current, settings, store.LoadOverrides(), account.Puuid)
                ? AccountSyncState.Changed
                : AccountSyncState.Synced;
            SetAccountState(account, state, time.GetUtcNow());
            await OnMainChangedAsync(account.RiotId, account.Puuid, token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
        return written ?? throw new InvalidOperationException("The logged-in account changed");
    }

    /// <summary>
    /// Undoes the last main update: the previous main setup becomes main again, and the account it came from is
    /// marked Changed (it still holds the values just taken back out of main). Refuses when main's CapturedAt is no
    /// longer <paramref name="expectedMainCapturedAt"/> (what the update wrote), i.e. main changed again since.
    /// </summary>
    public Task UndoMainUpdateAsync(string undoneFromPuuid, DateTimeOffset expectedMainCapturedAt, CancellationToken ct) => LockedAsync(async token =>
    {
        if (store.LoadMainSetup()?.CapturedAt != expectedMainCapturedAt)
            throw new InvalidOperationException("Main changed again, so it can't be undone.");
        var previous = store.LoadPreviousMainSetup() ?? throw new InvalidOperationException("There is nothing to undo.");
        previous.CapturedAt = time.GetUtcNow();
        store.SaveMainSetup(previous);

        var registry = store.LoadAccounts();
        if (registry.Accounts.ContainsKey(undoneFromPuuid))
        {
            registry.SetState(undoneFromPuuid, AccountSyncState.Changed);
            SaveAccounts(registry);
            if (undoneFromPuuid == _account?.Puuid) _accountState = AccountSyncState.Changed;
        }
        await OnMainChangedAsync(previous.CapturedFromRiotId, undoneFromPuuid, token).ConfigureAwait(false);
    }, ct, accountBound: false);

    /// <summary>
    /// Pushes a backup back to its own account, unfiltered, and marks the account as keeping its own settings.
    /// Capturing is then paused for that account until "Sync now", so the restored values don't leak into the main setup.
    /// </summary>
    public async Task<SyncStatus> RestoreBackupAsync(string backupPath, CancellationToken ct)
    {
        SyncStatus? result = null;
        await LockedAsync(async token =>
        {
            if (_gateway is null || _account is null) throw new InvalidOperationException("Log into the account first.");
            var backup = store.LoadBackup(backupPath);
            if (backup.CapturedFromPuuid != _account.Puuid)
            {
                throw new InvalidOperationException($"This backup belongs to {backup.CapturedFromRiotId}. Log into that account to restore it.");
            }
            // Main's own changes are captured into main, so a restore there would be undone on the next login.
            if (IsMainAccount(_account)) throw new InvalidOperationException(MainRestoreBlocked);
            _phase = await _gateway.GetGameflowPhaseAsync(token).ConfigureAwait(false);
            if (!IdlePhases.Contains(_phase)) throw new InvalidOperationException("Finish your game first, then restore.");

            ClearPending();
            _pushPending = false;
            await PushAsync(_gateway, _account, backup, new AppSettings(), token, restoring: true).ConfigureAwait(false);
            _pushedPuuid = null;
            result = _status;
        }, ct).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("The account changed during restore.");
    }

    /// <summary>
    /// Saves the user's edits (and per-account values, when given) and pushes them right away when an account
    /// is logged in and idle.
    /// </summary>
    public Task SaveEditedSetupAsync(SetupSnapshot edited, AppSettings settings, CancellationToken ct,
        AccountOverrides? overrides = null) => LockedAsync(async token =>
    {
        if (overrides is not null) store.SaveOverrides(overrides);
        store.SaveSettings(settings);
        edited.CapturedAt = time.GetUtcNow();
        store.SaveMainSetup(edited);
        if (_gateway is null || _account is null || KeepsOwnSettings) return;
        ClearPending();
        _pushPending = true;
        await TryPushAsync(token).ConfigureAwait(false);
    }, ct);

    /// <summary>Saves per-account settings and applies them right away if their account is logged in and idle.</summary>
    public Task SaveAccountOverridesAsync(AccountOverrides overrides, CancellationToken ct) => LockedAsync(async token =>
    {
        store.SaveOverrides(overrides);
        if (_gateway is null || _account is null || KeepsOwnSettings || store.LoadMainSetup() is null) return;
        ClearPending();
        _pushPending = true;
        await TryPushAsync(token).ConfigureAwait(false);
    }, ct);

    public void Dispose()
    {
        _flushTimer?.Dispose();
        _session?.Close();
        _lock.Dispose();
    }

    // ================= login / phase =================

    private async Task OnSummonerEventAsync(LcuEvent e, CancellationToken login, CancellationToken ct)
    {
        var puuid = LeagueLoginSession.SummonerPuuid(e);
        if (!string.IsNullOrEmpty(puuid) && puuid == _account?.Puuid && login == _accountToken)
        {
            // Same account: just refresh what we show (name, icon, level) without re-syncing.
            if (LeagueGateway.ToAccount(e.Data) is { } updated && updated != _account)
            {
                _account = updated;
                SetStatus(_status.State, updated);
            }
            return;
        }

        // Forget the old account first, so nothing can be captured into it while we look up the new one.
        ResetAccount();
        SetStatus(SyncState.Connected, null, warnings: []);
        if (string.IsNullOrEmpty(puuid)) return;

        var account = await _gateway!.GetCurrentAccountAsync(ct).ConfigureAwait(false);
        if (account is not null) await HandleLoginAsync(account, login, ct).ConfigureAwait(false);
    }

    private async Task OnPhaseEventAsync(LcuEvent e, CancellationToken ct)
    {
        if (e.Data?.GetValueKind() != JsonValueKind.String) return;
        var previous = _phase;
        _phase = e.Data.GetValue<string>();

        // Graphics are only written to game.cfg by the game itself, so check them when a game ends.
        if (InGamePhases.Contains(previous) && !InGamePhases.Contains(_phase))
        {
            QueueFullRead();
            try
            {
                QueueValues(SettingsKind.Video, video.Read());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        if (IdlePhases.Contains(_phase)) await ResumePendingAsync(ct).ConfigureAwait(false);
    }

    private async Task ResumePendingAsync(CancellationToken ct)
    {
        if (_promptPending) await TryPromptAsync(ct).ConfigureAwait(false);
        else if (_pushPending) await TryPushAsync(ct).ConfigureAwait(false);
    }

    private async Task HandleLoginAsync(Account account, CancellationToken login, CancellationToken ct)
    {
        if (!_session!.Confirm(account.Puuid, login)) return;
        ResetAccount();
        _account = account;
        _accountToken = login;

        store.EnsureMainAccount();
        var registry = store.LoadAccounts();
        registry.Upsert(account, time.GetUtcNow());
        SaveAccounts(registry);
        _accountState = registry.StateOf(account.Puuid);
        _isMain = IsMainAccount(account);
        SetStatus(SyncState.Connected, account, warnings: []);

        if (store.LoadMainSetup() is null)
        {
            _promptPending = true;
            await TryPromptAsync(ct).ConfigureAwait(false);
            return;
        }

        if (KeepsOwnSettings)
        {
            // Never pushed to automatically, and nothing is captured from it until "Sync now".
            SetStatus(SyncState.Synced, account);
            return;
        }

        _pushPending = true;
        await TryPushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Asks the first-run question once out of a game. The question runs outside the lock.</summary>
    private async Task TryPromptAsync(CancellationToken ct)
    {
        if (_gateway is null || _account is null || FirstRunPrompt is null) return;
        if (!await ReadyForSetupAsync(_gateway, ct).ConfigureAwait(false)) return;
        _promptPending = false;
        if (_status.State != SyncState.Connected) SetStatus(SyncState.Connected, _account);
        PendingPrompt = RunPromptAsync(_account, FirstRunPrompt, _accountToken);
    }

    private async Task RunPromptAsync(Account account, Func<Account, CancellationToken, Task<bool>> prompt, CancellationToken loginToken)
    {
        bool yes;
        try
        {
            yes = await prompt(account, loginToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!yes || loginToken.IsCancellationRequested) return;

        await LockedAsync(async token =>
        {
            // A game may have started or the login may have changed while the dialog was open.
            if (_gateway is null || _account?.Puuid != account.Puuid || store.LoadMainSetup() is not null) return;
            try
            {
                if (!await ReadyForSetupAsync(_gateway, token).ConfigureAwait(false))
                {
                    _promptPending = true;
                    return;
                }
                await AdoptAsync(_gateway, account, token).ConfigureAwait(false);
            }
            catch (Exception e) when (!token.IsCancellationRequested && (IsRecoverable(e) || e is OperationCanceledException))
            {
                FileLog.Error("Saving the first main setup failed", e);
                SetStatus(SyncState.Error, account, warnings: ["Couldn't save your main setup. Try Make main again."]);
            }
        }, CancellationToken.None, loginToken).ConfigureAwait(false);
    }

    /// <summary>Captures <paramref name="account"/> into main and makes it the main account; returns whether it did.</summary>
    private async Task<bool> AdoptAsync(ILeagueGateway gateway, Account account, CancellationToken ct, bool notify = true)
    {
        var (snapshot, failed, warnings) = await CaptureAsync(gateway, account, ct).ConfigureAwait(false);
        var previous = store.LoadMainSetup();
        if (previous is null && failed.Contains(SnapshotPart.Game) && failed.Contains(SnapshotPart.Input))
        {
            SetStatus(SyncState.Synced, account, warnings: [.. warnings, "Couldn't read this account's settings. Try again in a moment."]);
            return false;
        }
        if (previous is not null) snapshot.CopyPartsFrom(previous, failed);
        snapshot.RunePages = RunePagePlanner.WithoutToolPages(snapshot.RunePages, store.LoadSettings().ToolRunePagePrefixes);

        ct.ThrowIfCancellationRequested();
        if ((await gateway.GetCurrentAccountAsync(ct).ConfigureAwait(false))?.Puuid != account.Puuid)
        {
            SetStatus(SyncState.Error, account, warnings: ["The logged-in account changed. Main setup was not saved."]);
            return false;
        }
        ct.ThrowIfCancellationRequested();
        _promptPending = false;
        store.SaveMainSetup(snapshot);
        store.SetMainAccount(account.Puuid, account.RiotId);
        _isMain = true;
        SetAccountState(account, AccountSyncState.Synced, time.GetUtcNow());
        MarkPushed(account, AllSections, failed.Contains(SnapshotPart.Client) ? [] : SectionMap.ClientSettingsCategories,
            runeShortfallCapacity: null);
        SetStatus(SyncState.Synced, account, lastSync: time.GetUtcNow(), warnings: warnings);
        if (notify) Notify?.Invoke($"Main setup saved from {account.RiotId}");
        return true;
    }

    // ================= main changes =================

    /// <summary>
    /// Tells the user main changed and pushes the new main to the logged-in account when it follows main
    /// (Synced, not main, and not <paramref name="sourcePuuid"/>, the account the change came from).
    /// <paramref name="fromRiotId"/> is only used in the message.
    /// </summary>
    private async Task OnMainChangedAsync(string fromRiotId, string? sourcePuuid, CancellationToken ct)
    {
        var message = $"Main setup updated from {fromRiotId}";
        _detail = message;
        SetStatus(_status.State, _account);
        Notify?.Invoke(message);

        if (_gateway is null || _account is null || _isMain || _account.Puuid == sourcePuuid
            || _accountState != AccountSyncState.Synced) return;
        ClearPending();
        _pushPending = true;
        await TryPushAsync(ct).ConfigureAwait(false);
    }

    // ================= push =================

    private async Task<bool> ReadyForSetupAsync(ILeagueGateway gateway, CancellationToken ct)
    {
        _phase = await gateway.GetGameflowPhaseAsync(ct).ConfigureAwait(false);
        var idle = IdlePhases.Contains(_phase);
        if (idle && await gateway.IsGameSettingsReadyAsync(ct).ConfigureAwait(false)) return true;
        var state = idle ? SyncState.WaitingForSettings : SyncState.WaitingForIdle;
        if (_status.State != state) SetStatus(state, _account);
        return false;
    }

    private async Task TryPushAsync(CancellationToken ct)
    {
        var gateway = _gateway;
        if (gateway is null || _account is null) return;

        if (!await ReadyForSetupAsync(gateway, ct).ConfigureAwait(false)) return;

        var main = store.LoadMainSetup();
        if (main is null) return;
        _pushPending = false;
        await PushAsync(gateway, _account, main, store.LoadSettings(), ct, overrides: store.LoadOverrides()).ConfigureAwait(false);
    }

    /// <param name="overrides">Each account's own values, applied on top for this account (null for a restore, which is exact).</param>
    private async Task PushAsync(ILeagueGateway gateway, Account account, SetupSnapshot source, AppSettings settings, CancellationToken ct,
        bool restoring = false, AccountOverrides? overrides = null)
    {
        SetStatus(SyncState.Syncing, account);

        var (backup, unreadable, warnings) = await CaptureAsync(gateway, account, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if ((await gateway.GetCurrentAccountAsync(ct).ConfigureAwait(false))?.Puuid != account.Puuid)
        {
            SetStatus(SyncState.Error, account, warnings: ["The logged-in account changed during backup."]);
            throw new InvalidOperationException("The logged-in account changed during backup.");
        }
        ct.ThrowIfCancellationRequested();
        try
        {
            store.SaveBackup(backup, unreadable);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Never change an account we couldn't back up first.
            FileLog.Error($"Backup for {account.RiotId} failed; nothing was changed", e);
            SetStatus(SyncState.Error, account,
                warnings: [$"Couldn't save a backup of {account.RiotId}'s settings, so nothing was changed. {e.Message}"]);
            Notify?.Invoke($"Didn't sync {account.RiotId}: couldn't save a backup first");
            return;
        }
        var pushed = new HashSet<SyncSection>();

        bool Skipped(SnapshotPart part, string label)
        {
            ct.ThrowIfCancellationRequested();
            if (restoring && source.UnreadableParts is null &&
                ((part == SnapshotPart.Runes && source.RunePages.Count == 0) ||
                 (part == SnapshotPart.ItemSets && source.ItemSets.Count == 0)))
            {
                warnings.Add($"{label} skipped: this older backup did not record whether the empty list was read successfully.");
                return true;
            }
            if (restoring && source.UnreadableParts?.Contains(part) == true)
            {
                warnings.Add($"{label} skipped: the selected backup could not read them.");
                return true;
            }
            if (!unreadable.Contains(part)) return false;
            warnings.Add($"{label} skipped: couldn't back them up first.");
            return true;
        }

        // Game settings (Sound, Interface, Game) and hotkeys.
        JsonObject Effective(SettingsKind kind)
        {
            var values = source.Settings(kind);
            if (kind == SettingsKind.Input && source.HasChampionBindings && backup.HasChampionBindings)
            {
                values = (JsonObject)values.DeepClone();
                InputNormalizer.AddInherited(values, backup.InputSettings);
            }
            var filtered = SettingsFilter.Apply(values, kind, settings);
            return overrides?.ApplyTo(filtered, kind, account.Puuid) ?? filtered;
        }

        var game = Effective(SettingsKind.Game);
        SectionMap.SeparateGraphics(game);
        var input = Effective(SettingsKind.Input);
        var currentInput = (JsonObject)backup.InputSettings.DeepClone();
        if (backup.HasChampionBindings) InputNormalizer.AddInherited(currentInput, input);
        var inputChanges = SettingsDiff.Changes(input, currentInput);
        var gameOk = !Skipped(SnapshotPart.Game, "Game settings") && game.Count > 0
            && await TryAsync("Game settings", warnings, () => gateway.PatchGameSettingsAsync(game, ct)).ConfigureAwait(false);
        var inputOk = !Skipped(SnapshotPart.Input, "Hotkeys") && input.Count > 0
            && (inputChanges.Count == 0 || await TryAsync("Hotkeys", warnings,
                () => gateway.PatchInputSettingsAsync(inputChanges, ct)).ConfigureAwait(false));
        if (gameOk || (inputOk && inputChanges.Count > 0))
        {
            await TryAsync("Saving settings", warnings, () => gateway.SaveGameSettingsAsync(ct)).ConfigureAwait(false);
        }
        if (gameOk) await VerifyKeptAsync(SettingsKind.Game, game, null, () => gateway.GetGameSettingsAsync(ct), pushed, warnings).ConfigureAwait(false);
        if (inputOk) await VerifyKeptAsync(SettingsKind.Input, input, inputChanges, async () =>
        {
            var actual = await gateway.GetInputSettingsAsync(ct).ConfigureAwait(false);
            if (gateway.HasChampionBindingFiles) InputNormalizer.AddInherited(actual, input);
            return actual;
        }, pushed, warnings).ConfigureAwait(false);

        // Local graphics keys.
        if (settings.IsEnabled(SyncSection.Video) && !Skipped(SnapshotPart.Video, "Graphics")
            && await TryAsync("Graphics", warnings, () =>
            {
                var changes = SettingsDiff.Changes(Effective(SettingsKind.Video), video.Read());
                if (changes.Count > 0) video.Write(changes);
                return Task.CompletedTask;
            }).ConfigureAwait(false))
        {
            pushed.Add(SyncSection.Video);
        }

        // Rune pages.
        int? shortfallCapacity = null;
        if (settings.IsEnabled(SyncSection.RunePages) && !Skipped(SnapshotPart.Runes, "Rune pages"))
        {
            // Normal sync leaves room for tools. A restore uses the complete backed-up list.
            var sourcePages = restoring ? source.RunePages : RunePagePlanner.WithoutToolPages(source.RunePages, settings.ToolRunePagePrefixes);
            var accountPages = restoring ? backup.RunePages : RunePagePlanner.WithoutToolPages(backup.RunePages, settings.ToolRunePagePrefixes);
            if ((sourcePages.Count == 0 && !restoring) || RunePagePlanner.SamePages(accountPages, sourcePages, keepCurrentPage: restoring))
            {
                pushed.Add(SyncSection.RunePages);
            }
            else if (await TryAsync("Rune pages", warnings, async () =>
                     {
                         shortfallCapacity = await PushRunePagesAsync(gateway, sourcePages, restoring ? 0 : settings.ReservedRunePageSlots, restoring, warnings, ct)
                             .ConfigureAwait(false);
                     }).ConfigureAwait(false))
            {
                pushed.Add(SyncSection.RunePages);
            }
        }

        // Item sets.
        if (settings.IsEnabled(SyncSection.ItemSets) && !Skipped(SnapshotPart.ItemSets, "Item sets"))
        {
            if ((!restoring && source.ItemSets.Count == 0)
                || await TryAsync("Item sets", warnings, () => gateway.PutItemSetsAsync(account, source.ItemSets, ct)).ConfigureAwait(false))
            {
                pushed.Add(SyncSection.ItemSets);
            }
        }

        // Client preferences.
        var capturableClientCategories = new HashSet<string>();
        if (settings.IsEnabled(SyncSection.ClientSettings) && !Skipped(SnapshotPart.Client, "Client settings"))
        {
            // A category with no saved value can still be populated by a later client edit.
            capturableClientCategories.UnionWith(SectionMap.ClientSettingsCategories);
            foreach (var category in SectionMap.ClientSettingsCategories)
            {
                if (source.ClientSettings[category] is not JsonObject value) continue;
                // An older capture can contain a version-zero placeholder for untouched controls.
                // Leave it available for main's refresh without sending an empty preference.
                if (!restoring && value["data"] is null) continue;
                if (backup.ClientSettings[category] is JsonObject current)
                {
                    if (JsonNode.DeepEquals(value, current)) continue;
                    // A normal PATCH only needs to apply the saved keys. Newer clients can
                    // already have all of them plus extra per-account fields.
                    if (!restoring && value["data"] is JsonObject desired && current["data"] is JsonObject existing &&
                        desired.All(pair => existing.TryGetPropertyValue(pair.Key, out var v) && JsonNode.DeepEquals(pair.Value, v)))
                        continue;
                    // League rejects a write that would downgrade an account's preference format. A newer saved
                    // format (e.g. onto a brand-new account still at version 0) is fine and gets upgraded.
                    if (SchemaVersion(current) > SchemaVersion(value))
                    {
                        warnings.Add($"Skipped {category}: this account uses a different preference format.");
                        capturableClientCategories.Remove(category);
                        continue;
                    }
                }
                var applied = await TryAsync($"Client settings ({category})", warnings,
                    () => gateway.PatchClientSettingAsync(category, (JsonObject)value.DeepClone(), ct)).ConfigureAwait(false);
                if (!applied) capturableClientCategories.Remove(category);
            }
            pushed.Add(SyncSection.ClientSettings);
        }

        ct.ThrowIfCancellationRequested(); // the client went away mid-push: don't report success
        MarkPushed(account, pushed, capturableClientCategories, shortfallCapacity);
        if (!restoring && IsMainAccount(account)) await RefreshMainFromAccountAsync(gateway, account, backup, warnings, ct).ConfigureAwait(false);
        if (restoring) SetAccountState(account, AccountSyncState.OwnSettings);
        else SetAccountState(account, AccountSyncState.Synced, time.GetUtcNow());
        SetStatus(SyncState.Synced, account, lastSync: time.GetUtcNow(), warnings: warnings);
        foreach (var w in warnings) FileLog.Info($"Sync to {account.RiotId}: {w}");

        var message = restoring ? $"Restored backup to {account.RiotId}" : $"Synced your setup to {account.RiotId}";
        Notify?.Invoke(warnings.Count == 0
            ? message
            : $"{message} ({warnings.Count} warning{(warnings.Count == 1 ? "" : "s")})");
    }

    private static int SchemaVersion(JsonObject setting) =>
        setting["schemaVersion"]?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? setting["schemaVersion"]!.GetValue<int>() : 0;

    /// <summary>
    /// Reads settings back after a push. Sections League didn't keep are excluded from capture,
    /// so the account's own values can't leak into the main setup.
    /// </summary>
    private static async Task VerifyKeptAsync(SettingsKind kind, JsonObject pushedValues, JsonObject? patchedChanges,
        Func<Task<JsonObject>> read, HashSet<SyncSection> pushed, List<string> warnings)
    {
        var sections = pushedValues.Select(kv => SectionMap.SectionFor(kind, kv.Key)).ToHashSet();
        JsonObject actual;
        try
        {
            actual = await read().ConfigureAwait(false);
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            return; // can't verify: leave capture off for these sections
        }

        var notKept = SettingsDiff.Changes(pushedValues, actual);
        var failedSections = notKept.Select(kv => SectionMap.SectionFor(kind, kv.Key)).ToHashSet();
        pushed.UnionWith(sections.Except(failedSections));
        if (failedSections.Count == 0) return;

        foreach (var (section, node) in notKept)
        {
            if (node is not JsonObject values) continue;
            var actualSection = actual[section] as JsonObject;
            foreach (var (name, expected) in values)
            {
                var got = actualSection?[name];
                FileLog.Info($"Sync verify: League didn't keep {kind} {section}.{name} (wanted {expected?.ToJsonString() ?? "null"}, got {got?.ToJsonString() ?? "null"})");
            }
        }

        if (kind == SettingsKind.Input && patchedChanges is not null)
        {
            var (conflicts, hasUnexplained) = FindHotkeyConflicts(notKept, actual, patchedChanges);
            foreach (var (chord, first, second) in conflicts)
            {
                warnings.Add($"League can't bind {chord} to both {SettingLabels.For(first)} and {SettingLabels.For(second)}. Change or exclude one in Edit settings.");
            }
            if (!hasUnexplained) return;
        }

        warnings.Add($"League didn't keep some {string.Join(", ", failedSections)} settings on this account. Press Sync now to try again.");
    }

    /// <summary>
    /// Identifies unkept hotkeys that League unbound because another patched hotkey kept the same key chord.
    /// </summary>
    private static (List<(string Chord, SettingKey First, SettingKey Second)> Conflicts, bool HasUnexplained)
        FindHotkeyConflicts(JsonObject notKept, JsonObject actual, JsonObject patchedChanges)
    {
        var seen = new HashSet<(string NormalizedChord, SettingKey First, SettingKey Second)>();
        var conflicts = new List<(string Chord, SettingKey First, SettingKey Second)>();
        var hasUnexplained = false;

        foreach (var (section, node) in notKept)
        {
            if (node is not JsonObject values) continue;
            var actualSection = actual[section] as JsonObject;
            foreach (var (name, expectedNode) in values)
            {
                var expectedChords = HotkeyChords(expectedNode);
                var actualChords = HotkeyChords(actualSection?[name]);
                var actualNorms = actualChords.Select(c => c.Normalized).ToHashSet(StringComparer.Ordinal);
                var expectedNorms = expectedChords.Select(c => c.Normalized).ToHashSet(StringComparer.Ordinal);
                var dropped = expectedChords.Where(c => !actualNorms.Contains(c.Normalized)).ToList();
                var addedUnexpected = actualChords.Any(c => !expectedNorms.Contains(c.Normalized));

                if (dropped.Count == 0 || addedUnexpected)
                {
                    hasUnexplained = true;
                    continue;
                }

                var key = new SettingKey(SettingsKind.Input, section, name);
                var keyExplained = true;
                foreach (var (raw, norm) in dropped)
                {
                    if (FindConflictingPartner(section, name, norm, actual, patchedChanges) is { } partner)
                    {
                        var (first, second) = OrderPair(key, partner);
                        if (seen.Add((norm, first, second))) conflicts.Add((raw, first, second));
                    }
                    else
                    {
                        keyExplained = false;
                    }
                }
                if (!keyExplained) hasUnexplained = true;
            }
        }
        return (conflicts, hasUnexplained);
    }

    private static SettingKey? FindConflictingPartner(string section, string name, string normalizedChord,
        JsonObject actual, JsonObject patchedChanges)
    {
        var isChamp = InputNormalizer.IsChampionSection(section);
        foreach (var (otherSection, node) in patchedChanges)
        {
            if (node is not JsonObject otherValues) continue;
            var otherIsChamp = InputNormalizer.IsChampionSection(otherSection);
            if (isChamp != otherIsChamp || (isChamp && otherSection != section)) continue;
            if (actual[otherSection] is not JsonObject actualOther) continue;

            foreach (var (otherName, _) in otherValues)
            {
                if (otherSection == section && otherName == name) continue;
                if (HotkeyChords(actualOther[otherName]).Any(c => c.Normalized == normalizedChord))
                    return new SettingKey(SettingsKind.Input, otherSection, otherName);
            }
        }
        return null;
    }

    private static (SettingKey First, SettingKey Second) OrderPair(SettingKey a, SettingKey b)
    {
        var cmp = SettingLabels.Rank(a).CompareTo(SettingLabels.Rank(b));
        if (cmp == 0) cmp = StringComparer.CurrentCultureIgnoreCase.Compare(SettingLabels.For(a), SettingLabels.For(b));
        if (cmp == 0) cmp = StringComparer.Ordinal.Compare(a.ToString(), b.ToString());
        return cmp <= 0 ? (a, b) : (b, a);
    }

    private static List<(string Raw, string Normalized)> HotkeyChords(JsonNode? node)
    {
        if (node?.GetValueKind() != JsonValueKind.String) return [];
        var result = new List<(string, string)>();
        foreach (var part in node.GetValue<string>().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, InputNormalizer.Unbound, StringComparison.OrdinalIgnoreCase)) continue;
            var normalized = string.Concat(part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
            if (normalized.Length > 0) result.Add((part, normalized));
        }
        return result;
    }

    /// <summary>
    /// Replaces the account's pages, leaving <paramref name="reservedSlots"/> empty (any tool page is cleared to free
    /// its slot; the tool recreates it in champ select). Returns the usable slot count when not all pages fit.
    /// </summary>
    private static async Task<int?> PushRunePagesAsync(ILeagueGateway gateway, JsonArray mainPages, int reservedSlots, bool restoring,
        List<string> warnings, CancellationToken ct)
    {
        var target = await gateway.GetEditableRunePagesAsync(ct).ConfigureAwait(false);
        var capacity = await gateway.GetRunePageCapacityAsync(ct).ConfigureAwait(false);
        var plan = RunePagePlanner.Plan(mainPages, target, capacity, reservedSlots, keepCurrentPage: restoring);
        if (restoring && plan.Skipped.Count > 0)
            throw new InvalidOperationException("The backup has more rune pages than this account can hold. Its current pages were kept.");
        foreach (var id in plan.DeleteIds) await gateway.DeleteRunePageAsync(id, ct).ConfigureAwait(false);
        foreach (var page in plan.Create) await gateway.CreateRunePageAsync(page, ct).ConfigureAwait(false);
        if (plan.Skipped.Count == 0) return null;
        var reason = reservedSlots > 0 ? $" ({reservedSlots} slot{(reservedSlots == 1 ? " is" : "s are")} kept free for Porofessor)" : "";
        warnings.Add($"Rune pages: no room on this account for {string.Join(", ", plan.Skipped)}{reason}");
        return plan.UsableSlots;
    }

    private void MarkPushed(Account account, IEnumerable<SyncSection> sections,
        IReadOnlyCollection<string> capturableClientCategories, int? runeShortfallCapacity)
    {
        _pushedPuuid = account.Puuid;
        _pushCompletedAt = time.GetUtcNow();
        _pushedSections.Clear();
        _pushedSections.UnionWith(sections);
        _capturableClientCategories = capturableClientCategories;
        _pendingClient.IntersectWith(capturableClientCategories);
        _runeCapacityShortfall = runeShortfallCapacity;
    }

    // ================= capture (debounced) =================

    private bool CaptureOpen =>
        _account is not null && _pushedPuuid == _account.Puuid && time.GetUtcNow() >= _pushCompletedAt + PostPushSettle;

    private void QueueValues(SettingsKind kind, JsonNode? data)
    {
        if (!CaptureOpen || data is not JsonObject values) return;
        var main = store.LoadMainSetup();
        if (main is null) return;
        var puuid = _account!.Puuid;

        var overrides = store.LoadOverrides();
        var settings = store.LoadSettings();
        var queued = false;
        foreach (var (section, node) in values)
        {
            var group = SectionMap.SectionFor(kind, section);
            if (node is not JsonObject incoming || !_pushedSections.Contains(group)) continue;
            var saved = main.Settings(kind)[section] as JsonObject;
            foreach (var (name, value) in incoming)
            {
                if (kind is SettingsKind.Game or SettingsKind.Input && !SectionMap.IsSyncableExtra(section, name)) continue;
                var key = new SettingKey(kind, section, name);
                var own = overrides.Has(puuid, key);
                if (!own && (!settings.IsEnabled(group) || settings.IsExcluded(key))) continue;
                var pending = own ? _pendingOwn : _pendingValues;
                var baseline = own ? overrides.Get(puuid, key) : saved?[name];
                if ((own || saved?.ContainsKey(name) == true) && JsonNode.DeepEquals(value, baseline))
                {
                    // Reverted before the flush; keep changes to other keys. Still flush, so an account
                    // reverted back to main is seen as in sync again.
                    pending.Remove(key);
                    queued = true;
                    continue;
                }
                pending[key] = value?.DeepClone();
                queued = true;
            }
        }
        if (queued) ScheduleFlush();
    }

    /// <summary>
    /// A save in League changed settings the change events may not describe (the client's API leaves some keys out),
    /// so the flush reads everything again.
    /// </summary>
    private void QueueFullRead()
    {
        if (!CaptureOpen) return;
        _pendingFullRead = true;
        ScheduleFlush();
    }

    private void QueueFlag(SyncSection section, Action mark)
    {
        if (!CaptureOpen || !_pushedSections.Contains(section) || !store.LoadSettings().IsEnabled(section)) return;
        mark();
        ScheduleFlush();
    }

    private void ScheduleFlush()
    {
        if (_flushTimer is null)
        {
            _flushTimer = time.CreateTimer(_ => PendingFlush = FlushAsync(), null, CaptureDebounce, Timeout.InfiniteTimeSpan);
        }
        else
        {
            _flushTimer.Change(CaptureDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void ClearPending()
    {
        _pendingValues.Clear();
        _pendingOwn.Clear();
        _pendingClient.Clear();
        _pendingFullRead = false;
        _pendingRunes = false;
        _pendingItemSets = false;
        _flushTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private Task FlushAsync() => LockedAsync(async ct =>
    {
        var gateway = _gateway;
        var account = _account;
        var main = store.LoadMainSetup();
        if (account is null || main is null || !CaptureOpen)
        {
            ClearPending();
            return;
        }

        if (IsMainAccount(account)) await FlushToMainAsync(gateway, account, main, ct).ConfigureAwait(false);
        else await CheckDriftAsync(gateway, account, main, ct).ConfigureAwait(false);
    }, CancellationToken.None);

    /// <summary>On the main account, the user's changes become the main setup.</summary>
    private async Task FlushToMainAsync(ILeagueGateway? gateway, Account account, SetupSnapshot main, CancellationToken ct)
    {
        var changed = false;
        var warnings = new List<string>();
        if (_pendingFullRead && gateway is not null)
        {
            // Older reads first: change events, applied below, can be newer.
            foreach (var (kind, label, read) in new (SettingsKind, string, Func<Task<JsonObject>>)[]
            {
                (SettingsKind.Game, "Saving game settings", () => gateway.GetGameSettingsAsync(ct)),
                (SettingsKind.Input, "Saving hotkeys", () => gateway.GetInputSettingsAsync(ct)),
            })
            {
                await TryAsync(label, warnings, async () =>
                {
                    if (MergeFullRead(main, kind, await read().ConfigureAwait(false), account)) changed = true;
                }).ConfigureAwait(false);
            }
        }
        foreach (var (key, value) in _pendingValues)
        {
            var target = main.Settings(key.Kind);
            if (target[key.Section] is not JsonObject section)
            {
                section = [];
                target[key.Section] = section;
            }
            section[key.Name] = value;
            changed = true;
        }

        var ownChanged = SavePendingOwnValues(account);

        if (gateway is not null)
        {
            if (_pendingRunes)
            {
                await TryAsync("Saving rune pages", warnings, async () =>
                {
                    var pages = RunePagePlanner.WithoutToolPages(
                        await gateway.GetEditableRunePagesAsync(ct).ConfigureAwait(false), store.LoadSettings().ToolRunePagePrefixes);
                    var merged = MergeCapturedPages(pages, main.RunePages);
                    if (!RunePagePlanner.SamePages(merged, main.RunePages)) { main.RunePages = merged; changed = true; }
                }).ConfigureAwait(false);
            }
            if (_pendingItemSets)
            {
                await TryAsync("Saving item sets", warnings, async () =>
                {
                    var sets = await gateway.GetItemSetsAsync(account, ct).ConfigureAwait(false);
                    if (!JsonNode.DeepEquals(sets, main.ItemSets)) { main.ItemSets = sets; changed = true; }
                }).ConfigureAwait(false);
            }
            foreach (var category in _pendingClient)
            {
                await TryAsync($"Saving client settings ({category})", warnings, async () =>
                {
                    var value = await gateway.GetClientSettingAsync(category, ct).ConfigureAwait(false);
                    if (value is not null && !JsonNode.DeepEquals(value, main.ClientSettings[category]))
                    {
                        main.ClientSettings[category] = value;
                        changed = true;
                    }
                }).ConfigureAwait(false);
            }
        }
        ClearPending();
        ct.ThrowIfCancellationRequested();

        if (changed)
        {
            main.CapturedAt = time.GetUtcNow();
            main.CapturedFromPuuid = account.Puuid;
            main.CapturedFromRiotId = account.RiotId;
            store.SaveMainSetup(main);
        }
        if (changed || ownChanged || warnings.Count > 0)
        {
            SetStatus(_status.State, account, lastSync: changed || ownChanged ? time.GetUtcNow() : null,
                warnings: warnings.Count > 0 ? warnings : null);
        }
        if (changed) await OnMainChangedAsync(account.RiotId, account.Puuid, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// After main's account is synced with main, adds what main doesn't have yet but the account does (settings the
    /// client's API only started returning, client preferences never saved). This is how an older main setup picks up new kinds of settings.
    /// </summary>
    private async Task RefreshMainFromAccountAsync(ILeagueGateway gateway, Account account, SetupSnapshot backup, List<string> warnings, CancellationToken ct)
    {
        if (store.LoadMainSetup() is not { } main) return;
        var changed = false;
        await TryAsync("Reading game settings", warnings, async () =>
            changed |= MergeFullRead(main, SettingsKind.Game, await gateway.GetGameSettingsAsync(ct).ConfigureAwait(false), account)).ConfigureAwait(false);
        await TryAsync("Reading hotkeys", warnings, async () =>
            changed |= MergeFullRead(main, SettingsKind.Input, await gateway.GetInputSettingsAsync(ct).ConfigureAwait(false), account)).ConfigureAwait(false);
        if (_pushedSections.Contains(SyncSection.ClientSettings) && store.LoadSettings().IsEnabled(SyncSection.ClientSettings))
        {
            foreach (var category in _capturableClientCategories)
            {
                if (backup.ClientSettings[category] is not JsonObject captured) continue;
                if (main.ClientSettings[category] is not JsonObject saved || saved["data"] is null)
                {
                    if (JsonNode.DeepEquals(captured, main.ClientSettings[category])) continue;
                    main.ClientSettings[category] = captured.DeepClone();
                    changed = true;
                    continue;
                }
                if (saved["data"] is not JsonObject existing || captured["data"] is not JsonObject fields) continue;
                foreach (var (key, value) in fields)
                {
                    if (existing.ContainsKey(key)) continue;
                    existing[key] = value?.DeepClone();
                    changed = true;
                }
            }
        }
        if (!changed) return;
        main.CapturedAt = time.GetUtcNow();
        store.SaveMainSetup(main);
    }

    /// <summary>Copies what main's account has now into <paramref name="main"/> for synced sections and keys; returns whether anything changed.</summary>
    private bool MergeFullRead(SetupSnapshot main, SettingsKind kind, JsonObject full, Account account)
    {
        var settings = store.LoadSettings();
        var overrides = store.LoadOverrides();
        var changed = false;
        if (kind == SettingsKind.Input && _gateway?.HasChampionBindingFiles == true
            && _pushedSections.Contains(SyncSection.Hotkeys) && settings.IsEnabled(SyncSection.Hotkeys))
        {
            InputNormalizer.AddInherited(full, main.InputSettings);
            changed = !main.HasChampionBindings;
            main.HasChampionBindings = true;
        }
        foreach (var (section, node) in full)
        {
            if (node is not JsonObject values) continue;
            var group = SectionMap.SectionFor(kind, section);
            if (!_pushedSections.Contains(group) || !settings.IsEnabled(group)) continue;
            var target = main.Settings(kind);
            foreach (var (name, value) in values)
            {
                var key = new SettingKey(kind, section, name);
                if (settings.IsExcluded(key) || overrides.Has(account.Puuid, key)) continue;
                if (target[section] is JsonObject saved && saved.ContainsKey(name) && JsonNode.DeepEquals(saved[name], value)) continue;
                if (target[section] is not JsonObject destination)
                {
                    destination = [];
                    target[section] = destination;
                }
                destination[name] = value?.DeepClone();
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// On any other account, main is never written. The account's own values are still saved, and the account is
    /// compared with main to mark it Changed or Synced.
    /// </summary>
    private async Task CheckDriftAsync(ILeagueGateway? gateway, Account account, SetupSnapshot main, CancellationToken ct)
    {
        var ownChanged = SavePendingOwnValues(account);
        var pendingValues = new Dictionary<SettingKey, JsonNode?>(_pendingValues);
        ClearPending();
        if (gateway is null) return;

        var (current, warnings) = await ReadComparableAsync(gateway, account, main, pendingValues, ct).ConfigureAwait(false);
        var lastSync = ownChanged ? time.GetUtcNow() : (DateTimeOffset?)null;
        if (current is null)
        {
            SetStatus(_status.State, account, lastSync: lastSync, warnings: warnings);
            return;
        }

        var state = MainDiff.HasDrift(main, current, store.LoadSettings(), store.LoadOverrides(), account.Puuid)
            ? AccountSyncState.Changed
            : AccountSyncState.Synced;
        if (state != _accountState) SetAccountState(account, state);
        SetStatus(_status.State, account, lastSync: lastSync, warnings: warnings.Count > 0 ? warnings : null);
    }

    /// <summary>
    /// Reads what the account has now, in a form comparable with <paramref name="main"/>: queued change events applied
    /// on top, pages the account had no room for and client categories the push doesn't sync taken from main.
    /// Returns a null snapshot when neither game settings nor hotkeys could be read.
    /// </summary>
    private async Task<(SetupSnapshot? Current, List<string> Warnings)> ReadComparableAsync(ILeagueGateway gateway, Account account,
        SetupSnapshot main, IReadOnlyDictionary<SettingKey, JsonNode?> pendingValues, CancellationToken ct)
    {
        // A full read is intentional: a revert, or a change from an earlier flush, only shows in what the account has now.
        var (current, unreadable, warnings) = await CaptureAsync(gateway, account, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (unreadable.Contains(SnapshotPart.Game) && unreadable.Contains(SnapshotPart.Input)) return (null, warnings);

        // Change events can be newer than what the client returns from a read.
        foreach (var (key, value) in pendingValues)
        {
            var target = current.Settings(key.Kind);
            if (target[key.Section] is not JsonObject section)
            {
                section = [];
                target[key.Section] = section;
            }
            section[key.Name] = value?.DeepClone();
        }
        current.UnreadableParts = unreadable;
        if (!unreadable.Contains(SnapshotPart.Runes))
        {
            // Pages the account had no room for are not differences.
            var prefixes = store.LoadSettings().ToolRunePagePrefixes;
            current.RunePages = MergeCapturedPages(RunePagePlanner.WithoutToolPages(current.RunePages, prefixes), main.RunePages);
        }

        if (!unreadable.Contains(SnapshotPart.Client)) IgnoreUnsyncedClientCategories(current, main);
        return (current, warnings);
    }

    /// <summary>
    /// Client categories the push doesn't sync to this account are not differences: ones main has no value for, ones
    /// skipped (e.g. a different preference format), and ones that already hold all of main's keys plus extra fields.
    /// They take main's value in <paramref name="current"/>.
    /// </summary>
    private void IgnoreUnsyncedClientCategories(SetupSnapshot current, SetupSnapshot main)
    {
        var pushedThisSession = _pushedPuuid == current.CapturedFromPuuid;
        var clientEnabled = store.LoadSettings().IsEnabled(SyncSection.ClientSettings);
        foreach (var category in SectionMap.ClientSettingsCategories)
        {
            if (main.ClientSettings[category] is not JsonObject wanted)
            {
                current.ClientSettings.Remove(category);
                continue;
            }
            var has = current.ClientSettings[category] as JsonObject;
            var covered = has?["data"] is JsonObject existing && wanted["data"] is JsonObject desired &&
                desired.All(pair => existing.TryGetPropertyValue(pair.Key, out var v) && JsonNode.DeepEquals(pair.Value, v));
            // Before the first push to this account this session, use the push's own rule: a category is synced
            // when main has a value and the account's preference format isn't newer.
            var syncable = pushedThisSession
                ? _capturableClientCategories.Contains(category)
                : clientEnabled && (has is null || SchemaVersion(has) <= SchemaVersion(wanted));
            if (!syncable || covered)
                current.ClientSettings[category] = wanted.DeepClone();
        }
    }

    /// <summary>Saves changes to the account's own values; returns whether there were any.</summary>
    private bool SavePendingOwnValues(Account account)
    {
        if (_pendingOwn.Count == 0) return false;
        var overrides = store.LoadOverrides();
        foreach (var (key, value) in _pendingOwn) overrides.Set(account.Puuid, account.RiotId, key, value);
        store.SaveOverrides(overrides);
        return true;
    }

    /// <summary>
    /// On an account that couldn't fit every main page, the account only holds the first <c>capacity</c>
    /// pages; keep the main setup's remaining pages instead of dropping them.
    /// </summary>
    private JsonArray MergeCapturedPages(JsonArray captured, JsonArray mainPages)
    {
        if (_runeCapacityShortfall is not { } capacity) return captured;
        return [.. captured.Select(p => p?.DeepClone()), .. mainPages.Skip(capacity).Select(p => p?.DeepClone())];
    }

    // ================= reading an account =================

    /// <summary>Reads everything the account has (unfiltered). Parts that fail are left empty and reported.</summary>
    private async Task<(SetupSnapshot Snapshot, HashSet<SnapshotPart> Failed, List<string> Warnings)> CaptureAsync(
        ILeagueGateway gateway, Account account, CancellationToken ct)
    {
        var warnings = new List<string>();
        var failed = new HashSet<SnapshotPart>();
        var snapshot = new SetupSnapshot
        {
            CapturedAt = time.GetUtcNow(),
            CapturedFromPuuid = account.Puuid,
            CapturedFromRiotId = account.RiotId,
        };

        async Task Read(SnapshotPart part, string label, Func<Task> action)
        {
            if (!await TryAsync(label, warnings, action).ConfigureAwait(false)) failed.Add(part);
        }

        await Read(SnapshotPart.Game, "Reading game settings", async () => snapshot.GameSettings = await gateway.GetGameSettingsAsync(ct).ConfigureAwait(false)).ConfigureAwait(false);
        await Read(SnapshotPart.Input, "Reading hotkeys", async () =>
        {
            snapshot.InputSettings = await gateway.GetInputSettingsAsync(ct).ConfigureAwait(false);
            snapshot.HasChampionBindings = gateway.HasChampionBindingFiles;
        }).ConfigureAwait(false);
        await Read(SnapshotPart.Video, "Reading graphics", () => { snapshot.VideoSettings = video.Read(); return Task.CompletedTask; }).ConfigureAwait(false);
        await Read(SnapshotPart.Runes, "Reading rune pages", async () => snapshot.RunePages = await gateway.GetEditableRunePagesAsync(ct).ConfigureAwait(false)).ConfigureAwait(false);
        await Read(SnapshotPart.ItemSets, "Reading item sets", async () => snapshot.ItemSets = await gateway.GetItemSetsAsync(account, ct).ConfigureAwait(false)).ConfigureAwait(false);
        await Read(SnapshotPart.Client, "Reading client settings", async () =>
        {
            foreach (var category in SectionMap.ClientSettingsCategories)
            {
                if (await gateway.GetClientSettingAsync(category, ct).ConfigureAwait(false) is { } value) snapshot.ClientSettings[category] = value;
            }
        }).ConfigureAwait(false);

        return (snapshot, failed, warnings);
    }

    // ================= helpers =================

    /// <summary>
    /// Runs <paramref name="body"/> under the engine lock with a token that is cancelled when the
    /// login changes or the connection drops. Stale work ends quietly.
    /// </summary>
    private async Task LockedAsync(Func<CancellationToken, Task> body, CancellationToken ct, CancellationToken? observedLogin = null, bool accountBound = true)
    {
        var login = observedLogin ?? _session?.Token ?? CancellationToken.None;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, login);
        try
        {
            await _lock.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return;
        }
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (accountBound && _account is not null && _accountToken != login) return;
            await body(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The connection (or this login) went away mid-operation; the disconnect handler resets state.
        }
        finally
        {
            _lock.Release();
        }
    }

    private void ResetAccount()
    {
        _accountToken = default;
        _account = null;
        _pushedPuuid = null;
        _pushedSections.Clear();
        _capturableClientCategories = [];
        _runeCapacityShortfall = null;
        _pushPending = false;
        _promptPending = false;
        _accountState = AccountSyncState.NeverSynced;
        _isMain = false;
        ClearPending();
    }

    private void ResetConnection()
    {
        ResetAccount();
        _session?.Close();
        _session = null;
        _gateway = null;
    }

    /// <summary>Runs one category; a recoverable failure becomes a warning instead of stopping the rest.</summary>
    private static async Task<bool> TryAsync(string label, List<string> warnings, Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
            return true;
        }
        catch (Exception e) when (IsRecoverable(e))
        {
            warnings.Add($"{label} failed: {Describe(e)}");
            return false;
        }
    }

    private static bool IsRecoverable(Exception e) =>
        e is LcuException or HttpRequestException or IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException
            || (e is TaskCanceledException tce && !tce.CancellationToken.IsCancellationRequested);

    private static string Describe(Exception e) => e switch
    {
        LcuException l => $"League client returned {l.StatusCode}",
        TaskCanceledException => "timed out",
        _ => e.Message,
    };

    private void SetStatus(SyncState state, Account? account, DateTimeOffset? lastSync = null, IReadOnlyList<string>? warnings = null)
    {
        _status = new SyncStatus(state, account, lastSync ?? _status.LastSync, warnings ?? _status.Warnings,
            account is null ? AccountSyncState.NeverSynced : _accountState, account is not null && _isMain, _detail);
        StatusChanged?.Invoke(_status);
    }

    /// <summary>The logged-in account keeps its own settings: it is never pushed to automatically.</summary>
    private bool KeepsOwnSettings => !_isMain && _accountState == AccountSyncState.OwnSettings;

    private bool IsMainAccount(Account account) => store.LoadSettings().MainAccountPuuid == account.Puuid;

    /// <summary>Records <paramref name="account"/>'s sync state; <paramref name="syncedAt"/> is kept when null.</summary>
    private void SetAccountState(Account account, AccountSyncState state, DateTimeOffset? syncedAt = null)
    {
        var registry = store.LoadAccounts();
        registry.Upsert(account, time.GetUtcNow());
        registry.SetState(account.Puuid, state, syncedAt);
        SaveAccounts(registry);
        if (account.Puuid == _account?.Puuid) _accountState = state;
    }

    private void SaveAccounts(AccountRegistry registry)
    {
        store.SaveAccounts(registry);
        AccountsChanged?.Invoke();
    }
}
