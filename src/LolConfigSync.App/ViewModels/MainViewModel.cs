using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LolConfigSync.App.Platform;
using LolConfigSync.Core.Hosting;
using LolConfigSync.Core.Model;
using LolConfigSync.Core.Presentation;
using LolConfigSync.Core.Storage;
using LolConfigSync.Core.Sync;
using LolConfigSync.Core.Updates;

namespace LolConfigSync.App.ViewModels;

public sealed class SectionToggleViewModel(SyncSection section, string title, string description, bool enabled, Action<SyncSection, bool> onChanged)
    : ObservableObject
{
    private bool _enabled = enabled;

    public SyncSection Section { get; } = section;
    public string Title { get; } = title;
    public string Description { get; } = description;

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (Set(ref _enabled, value)) onChanged(Section, value);
        }
    }
}

/// <summary>A button in the status card's action row.</summary>
public sealed record ActionViewModel(string Text, ICommand Command, string ToolTip);

public sealed class MainViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly AppDataStore _store;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _clock;
    private AppSettings _settings;
    private StatusView _view;
    private string _mainSetupInfo = "";
    private bool _startWithWindows;

    public MainViewModel(AppHost host, AppDataStore store, Dispatcher dispatcher, IAppShell shell)
    {
        _host = host;
        _store = store;
        _dispatcher = dispatcher;
        _settings = store.LoadSettings();
        _startWithWindows = _settings.StartWithWindows;
        _view = StatusText.Describe(host.Engine.Status, store.LoadMainSetup() is not null, DateTimeOffset.Now);

        AccountSections =
        [
            Toggle(SyncSection.Hotkeys, "Hotkeys", "Global and champion-specific casts, items, attack move, WASD, camera, pings, emotes, shop, replay and Practice Tool shortcuts."),
            Toggle(SyncSection.Interface, "Interface", "HUD, minimap and shop layout, chat, health bars, damage text, color filters and replay overlays."),
            Toggle(SyncSection.Game, "Game", "Mouse speed, cursor size, camera movement, targeting, attack move and spell range indicators."),
            Toggle(SyncSection.Sound, "Sound", "Volume and mute for music, effects, pings, announcer and voices. Includes party voice input and activation."),
        ];
        ExtraSections =
        [
            Toggle(SyncSection.RunePages, "Rune pages", "Page names, primary and secondary rune paths, individual runes and stat shards. Respects reserved slots."),
            Toggle(SyncSection.ItemSets, "Item sets", "Set names, item blocks, item order, champion and map assignments, and preferred inventory slots."),
            Toggle(SyncSection.ClientSettings, "Client settings", "Client size, performance, audio, mic, chat alerts, friends list, collection filters, champion select and party preferences."),
            Toggle(SyncSection.Video, "Graphics", "Resolution, window mode, FPS cap, V-Sync, anti-aliasing and character, environment, effect and shadow quality."),
        ];

        Action<Exception> onError = e => shell.ShowError(e);
        SyncNowCommand = new RelayCommand(() => _host.Engine.PushMainSetupAsync(CancellationToken.None), () => HasAccount && HasMainSetup, onError);
        MakeMainCommand = new RelayCommand(ConfirmMakeMainAsync, () => HasAccount && !IsMainAccount
            && _host.Engine.Status.State != SyncState.WaitingForSettings, onError);
        UpdateMainCommand = new RelayCommand(ReviewAndUpdateMainAsync, () => HasAccount && HasMainSetup && !IsMainAccount, onError);
        UndoMainUpdateCommand = new RelayCommand(UndoMainUpdateAsync, () => _undoFromPuuid is not null, onError);
        _undoTimer = new DispatcherTimer(UndoWindow, DispatcherPriority.Normal, (_, _) => HideUndo(), dispatcher);
        _undoTimer.Stop();
        _rowActions = new AccountRowActions(
            MakeMain: _ => ConfirmMakeMainAsync(),
            RestoreOriginal: ConfirmRestoreOriginalAsync,
            ShowBackups: row => shell.ShowBackupsFor(row.Puuid),
            SyncToMain: () => _host.Engine.PushMainSetupAsync(CancellationToken.None),
            OnError: onError);
        EditCommand = new RelayCommand(() => { shell.ShowEditor(); ReloadSettings(); }, () => HasMainSetup);
        BackupsCommand = new RelayCommand(shell.ShowBackups);
        ChooseLeagueFolderCommand = new RelayCommand(shell.ChooseLeagueFolder);
        OpenDataFolderCommand = new RelayCommand(() => shell.OpenFolder(_store.RootDir));
        _shell = shell;
        CheckForUpdatesCommand = new RelayCommand(() => CheckForUpdatesAsync(userAsked: true), () => !IsUpdating, onError);
        AboutCommand = new RelayCommand(() => shell.ShowMessage("About LoL Config Sync",
            $"Version {CurrentVersion.ToString(3)}. Free and open source under the MIT License.\n" +
            $"Source, releases and issues: github.com/{UpdateSource.Owner}/{UpdateSource.Repo}\n\n" +
            "LoL Config Sync isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone " +
            "officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties " +
            "are trademarks or registered trademarks of Riot Games, Inc."));
        UpdateNowCommand = new RelayCommand(UpdateNowAsync, () => AvailableUpdate is not null && !IsUpdating, onError);
        NeverAskAgainCommand = new RelayCommand(DisableAutomaticUpdates, () => HasUpdate && !IsUpdating, onError);

        _host.Engine.StatusChanged += _ => _dispatcher.BeginInvoke(Refresh);
        _host.Engine.AccountsChanged += () => _dispatcher.BeginInvoke(RebuildAccounts);
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => Refresh(), dispatcher);
        _clock.Start();
        Refresh();
    }

    public IReadOnlyList<SectionToggleViewModel> AccountSections { get; }
    public IReadOnlyList<SectionToggleViewModel> ExtraSections { get; }
    public ObservableCollection<string> Warnings { get; } = [];

    public ICommand SyncNowCommand { get; }
    public ICommand MakeMainCommand { get; }
    public ICommand UpdateMainCommand { get; }
    public ICommand EditCommand { get; }
    public ICommand BackupsCommand { get; }
    private ICommand ChooseLeagueFolderCommand { get; }
    public ICommand OpenDataFolderCommand { get; }

    /// <summary>Where the main setup, settings and backups are stored.</summary>
    public string DataFolder => _store.RootDir;

    // ---- updates ----
    private readonly IAppShell _shell;
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromMinutes(5) };
    private ReleaseInfo? _availableUpdate;
    private Task<ReleaseInfo?>? _releaseLookup;
    private bool _isUpdating;
    private string _updateProgress = "";

    public ICommand CheckForUpdatesCommand { get; }
    public ICommand AboutCommand { get; }
    public ICommand UpdateNowCommand { get; }
    public ICommand NeverAskAgainCommand { get; }

    public static Version CurrentVersion { get; } =
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    public string VersionText => $"Version {CurrentVersion.ToString(3)}";

    public ReleaseInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set
        {
            if (!Set(ref _availableUpdate, value)) return;
            Raise(nameof(HasUpdate));
            Raise(nameof(UpdateHeadline));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool HasUpdate => _availableUpdate is not null;
    public string UpdateHeadline => _availableUpdate is null ? "" : $"Version {_availableUpdate.Version.ToString(3)} is available";

    public bool IsUpdating
    {
        get => _isUpdating;
        private set => Set(ref _isUpdating, value);
    }

    public string UpdateProgress
    {
        get => _updateProgress;
        private set => Set(ref _updateProgress, value);
    }

    public async Task CheckAutomaticallyAsync(bool inTray = false)
    {
        try
        {
            var settings = _store.LoadSettings();
            if (IsUpdating || !settings.CheckForUpdates) return;
            if (inTray && !UpdateChecker.IsCheckDue(settings.LastUpdateCheck, DateTimeOffset.UtcNow)) return;
            await CheckForUpdatesAsync(userAsked: false, inTray);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            or IOException or UnauthorizedAccessException)
        {
            FileLog.Error("Automatic update check failed", e);
        }
    }

    private void DisableAutomaticUpdates()
    {
        var settings = _store.LoadSettings();
        settings.CheckForUpdates = false;
        _store.SaveSettings(settings);
        _settings = settings;
        AvailableUpdate = null;
    }

    private async Task CheckForUpdatesAsync(bool userAsked, bool inTray = false)
    {
        var lookup = _releaseLookup ??= new UpdateChecker(UpdateHttp, UpdateSource.Owner, UpdateSource.Repo).GetLatestAsync(CancellationToken.None);
        ReleaseInfo? release;
        try { release = await lookup; }
        finally { if (ReferenceEquals(_releaseLookup, lookup)) _releaseLookup = null; }

        var settings = _store.LoadSettings();
        if (!userAsked && !settings.CheckForUpdates) return;
        settings.LastUpdateCheck = DateTimeOffset.UtcNow;
        _store.SaveSettings(settings);

        AvailableUpdate = release is not null && UpdateChecker.IsNewer(CurrentVersion, release.Version) ? release : null;
        if (AvailableUpdate is not null)
        {
            if (userAsked)
            {
                try { await UpdateNowAsync(); }
                finally { if (!settings.CheckForUpdates) AvailableUpdate = null; }
            }
            else if (inTray) _shell.Notify($"{UpdateHeadline}. Open LoL Config Sync to update.");
        }
        else if (userAsked)
        {
            _shell.ShowMessage("You're up to date", $"LoL Config Sync {CurrentVersion.ToString(3)} is the latest version.");
        }
    }

    private async Task UpdateNowAsync()
    {
        var release = AvailableUpdate;
        if (release is null) return;
        var notes = string.IsNullOrWhiteSpace(release.Notes) ? "" : $"\n\nWhat's new:\n{release.Notes.Trim()}";
        if (!_shell.Confirm($"Update to version {release.Version.ToString(3)}?",
                $"The app downloads the update, restarts, and keeps your setup, settings and backups.{notes}",
                "Update now", "Later"))
        {
            return;
        }

        IsUpdating = true;
        try
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Can't find the running program to update.");
            var progress = new Progress<string>(text => UpdateProgress = text);
            if (await new Updater(UpdateHttp).UpdateAsync(release, exe, progress, CancellationToken.None)) _shell.ExitForUpdate();
        }
        finally
        {
            IsUpdating = false;
            UpdateProgress = "";
        }
    }

    // ---- who's logged in ----
    private ImageSource? _accountIcon;
    private (string Puuid, int Icon)? _iconFor;
    private bool _iconLoading;
    private long _iconRequest;

    public string AccountName => _host.Engine.Status.Account?.RiotId ?? "Nobody logged in";

    public string AccountDetail => _host.Engine.Status.Account is { } a
        ? (a.SummonerLevel > 0 ? $"Level {a.SummonerLevel}" : "Logged in")
        : _host.Engine.Status.State == SyncState.WaitingForClient ? "Looking for the League client" : "Log into the League client";

    /// <summary>First letter of the Riot ID, shown until (or instead of) the profile icon.</summary>
    public string AccountInitial => _host.Engine.Status.Account?.RiotId is { Length: > 0 } id ? id[..1].ToUpperInvariant() : "?";

    public ImageSource? AccountIcon
    {
        get => _accountIcon;
        private set
        {
            if (Set(ref _accountIcon, value)) Raise(nameof(HasAccountIcon));
        }
    }

    public bool HasAccountIcon => _accountIcon is not null;

    private void RefreshAccountIcon()
    {
        var account = _host.Engine.Status.Account;
        var key = account is null || account.ProfileIconId <= 0 ? ((string, int)?)null : (account.Puuid, account.ProfileIconId);
        if (key == _iconFor)
        {
            // The first request can fail while League is still logging in; try again on the next refresh.
            if (key is { } pending && AccountIcon is null && !_iconLoading) LoadAccountIcon(pending);
            return;
        }
        _iconFor = key;
        _iconRequest++;
        _iconLoading = false;
        AccountIcon = null;
        if (key is { } current) LoadAccountIcon(current);
    }

    private async void LoadAccountIcon((string Puuid, int Icon) key)
    {
        var request = _iconRequest;
        _iconLoading = true;
        try
        {
            var image = await LoadProfileIconAsync(key.Icon);
            if (image is not null && request == _iconRequest) AccountIcon = image;
        }
        finally
        {
            if (request == _iconRequest) _iconLoading = false;
        }
    }

    private readonly Dictionary<int, ImageSource> _iconCache = [];

    /// <summary>A decoded profile icon, cached once loaded. Null while League can't serve it yet.</summary>
    private async Task<ImageSource?> LoadProfileIconAsync(int iconId)
    {
        if (iconId <= 0) return null;
        if (_iconCache.TryGetValue(iconId, out var cached)) return cached;
        try
        {
            var bytes = await _host.GetProfileIconAsync(iconId);
            if (bytes is null) return null;
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = 96;
            image.EndInit();
            image.Freeze();
            _iconCache[iconId] = image;
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FileFormatException)
        {
            FileLog.Error($"Could not decode League profile icon {iconId}", e);
            return null;
        }
    }

    // ---- the logged-in account's sync state and what to do about it ----
    private string? _statusDetail;
    private string? _detailPuuid;
    private string? _staleDetail;
    private ActionViewModel _primaryAction = null!;
    private ActionViewModel? _secondaryAction;

    private bool IsMainAccount => _host.Engine.Status.IsMain;

    public bool ShowPill => HasAccount && HasMainSetup;
    public Pill StatusPill => Pill.For(_host.Engine.Status.AccountState, IsMainAccount, HasWarnings);

    /// <summary>A one-off note from the engine, e.g. "Main setup updated from X". Cleared when another account logs in.</summary>
    public string? StatusDetail => _statusDetail;
    public bool HasStatusDetail => !string.IsNullOrEmpty(_statusDetail);

    public ActionViewModel PrimaryAction
    {
        get => _primaryAction;
        private set => Set(ref _primaryAction, value);
    }

    public ActionViewModel? SecondaryAction
    {
        get => _secondaryAction;
        private set
        {
            if (Set(ref _secondaryAction, value)) Raise(nameof(HasSecondaryAction));
        }
    }

    public bool HasSecondaryAction => _secondaryAction is not null;

    private void RefreshActions()
    {
        var status = _host.Engine.Status;
        var riotId = status.Account?.RiotId ?? "this account";
        var syncNow = new ActionViewModel("_Sync now", SyncNowCommand, "Apply your main setup to this account again");
        if (status.State == SyncState.WaitingForClient && !AppDataStore.IsSandboxed)
        {
            PrimaryAction = new ActionViewModel("_Choose League folder...", ChooseLeagueFolderCommand,
                "Choose the folder containing LeagueClient.exe if automatic detection hasn't found it");
            SecondaryAction = null;
            return;
        }
        if (status.Account is not null && !HasMainSetup)
        {
            PrimaryAction = new ActionViewModel("_Make main", MakeMainCommand, $"Use {riotId}'s settings as the setup every account gets");
            SecondaryAction = null;
            return;
        }
        if (status.Account is null || IsMainAccount)
        {
            PrimaryAction = syncNow;
            SecondaryAction = null;
            return;
        }
        switch (status.AccountState)
        {
            case AccountSyncState.Changed:
                PrimaryAction = new ActionViewModel("_Update main…", UpdateMainCommand,
                    $"Review what differs and copy {riotId}'s changes into your main setup");
                SecondaryAction = new ActionViewModel("_Revert to main", SyncNowCommand,
                    $"Put your main setup back on {riotId}, replacing its changes");
                break;
            case AccountSyncState.Synced:
                PrimaryAction = syncNow;
                SecondaryAction = null;
                break;
            default:
                PrimaryAction = new ActionViewModel("_Sync to main", SyncNowCommand, $"Apply your main setup to {riotId}");
                SecondaryAction = null;
                break;
        }
    }

    private void RefreshStatusDetail(SyncStatus status)
    {
        // The engine keeps its last note. A note that was already showing for the previous account is no longer
        // news, but one published together with the new account is. Each note is a new string, so compare references.
        var puuid = status.Account?.Puuid;
        if (puuid != _detailPuuid)
        {
            _detailPuuid = puuid;
            _staleDetail = _lastSeenDetail;
        }
        _lastSeenDetail = status.Detail;
        _statusDetail = ReferenceEquals(status.Detail, _staleDetail) ? null : status.Detail;
    }

    private string? _lastSeenDetail;

    private async Task ConfirmMakeMainAsync()
    {
        var riotId = _host.Engine.Status.Account?.RiotId ?? throw new InvalidOperationException("Log into an account first.");
        var settings = _store.LoadSettings();
        var previous = settings.MainAccountPuuid != _host.Engine.Status.Account.Puuid ? settings.MainAccountRiotId : null;
        var body = $"{riotId}'s settings become the main setup.";
        if (!string.IsNullOrEmpty(previous)) body += $" {previous} will stop syncing until you sync it.";
        if (!_shell.Confirm($"Make {riotId} your main account?", body, "Make main", "Cancel")) return;
        await _host.Engine.MakeMainAsync(CancellationToken.None);
    }

    // ---- update main from the logged-in account, with a short-lived undo ----
    private static readonly TimeSpan UndoWindow = TimeSpan.FromSeconds(10);
    private readonly DispatcherTimer _undoTimer;
    private string? _undoFromPuuid;
    private DateTimeOffset _undoMainCapturedAt;
    private string _undoText = "";

    public ICommand UndoMainUpdateCommand { get; }

    /// <summary>"Main updated from Alt#EUW · 12 settings", shown with an Undo link for a few seconds.</summary>
    public string UndoText
    {
        get => _undoText;
        private set => Set(ref _undoText, value);
    }

    public bool HasUndo => _undoFromPuuid is not null;

    private async Task ReviewAndUpdateMainAsync()
    {
        var preview = await _host.Engine.PreviewMainUpdateAsync(CancellationToken.None);
        if (preview.Items.Count == 0)
        {
            _shell.ShowMessage("Nothing to update", $"{preview.Account.RiotId} already matches your main setup.");
            return;
        }
        if (_shell.ShowReviewChanges(preview) is not { Count: > 0 } picked) return;
        var written = await _host.Engine.ApplyMainUpdateAsync(preview, picked, CancellationToken.None);
        ShowUndo(preview.Account, picked.Count, written);
    }

    private void ShowUndo(LolConfigSync.Core.League.Account from, int count, DateTimeOffset mainCapturedAt)
    {
        _undoFromPuuid = from.Puuid;
        _undoMainCapturedAt = mainCapturedAt;
        UndoText = $"Main updated from {from.RiotId} · {count} {(count == 1 ? "setting" : "settings")}";
        Raise(nameof(HasUndo));
        _undoTimer.Stop();
        _undoTimer.Start();
        CommandManager.InvalidateRequerySuggested();
    }

    private void HideUndo()
    {
        _undoTimer.Stop();
        _undoFromPuuid = null;
        Raise(nameof(HasUndo));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task UndoMainUpdateAsync()
    {
        if (_undoFromPuuid is not { } puuid) return;
        _undoTimer.Stop(); // don't let the banner vanish while the undo runs
        try
        {
            await _host.Engine.UndoMainUpdateAsync(puuid, _undoMainCapturedAt, CancellationToken.None);
        }
        catch
        {
            _undoTimer.Start(); // keep the banner, so the user can try again
            throw;
        }
        HideUndo();
    }

    private async Task ConfirmRestoreOriginalAsync(AccountRowViewModel row)
    {
        if (row.OriginalBackupPath is not { } path) return;
        if (!_shell.Confirm($"Restore {row.RiotId} to its original settings?",
                $"This replaces {row.RiotId}'s current settings. Your main setup isn't changed.",
                $"Restore {row.RiotId}", "Keep current"))
        {
            return;
        }
        await _host.Engine.RestoreBackupAsync(path, CancellationToken.None);
    }

    // ---- accounts panel ----
    private readonly AccountRowActions _rowActions;
    private (string? Puuid, string? Main, bool HasWarnings)? _accountsBuiltFor;

    public ObservableCollection<AccountRowViewModel> Accounts { get; } = [];
    public bool HasKnownAccounts => Accounts.Count > 0;

    /// <summary>The search box appears once the list is long enough to need it.</summary>
    public const int AccountSearchThreshold = 8;
    private string _accountSearch = "";
    private System.ComponentModel.ICollectionView? _accountsView;

    /// <summary>Accounts filtered by the search box. The window binds to this, not to <see cref="Accounts"/>.</summary>
    public System.ComponentModel.ICollectionView AccountsView
    {
        get
        {
            if (_accountsView is null)
            {
                _accountsView = System.Windows.Data.CollectionViewSource.GetDefaultView(Accounts);
                _accountsView.Filter = o => o is AccountRowViewModel row && row.Matches(_accountSearch);
            }
            return _accountsView;
        }
    }

    public string AccountSearch
    {
        get => _accountSearch;
        set
        {
            if (!Set(ref _accountSearch, value ?? "")) return;
            AccountsView.Refresh();
            Raise(nameof(NoAccountMatches));
        }
    }

    public bool ShowAccountSearch => Accounts.Count >= AccountSearchThreshold;
    public bool NoAccountMatches => HasKnownAccounts && !Accounts.Any(r => r.Matches(_accountSearch));
    public string AccountsHeading => HasKnownAccounts ? $"Accounts ({Accounts.Count})" : "Accounts";

    /// <summary>Main first, then the logged-in account, then most recently seen.</summary>
    private void RebuildAccounts()
    {
        var loggedIn = _host.Engine.Status.Account?.Puuid;
        var main = _store.LoadSettings().MainAccountPuuid;
        var hasWarnings = HasWarnings;
        _accountsBuiltFor = (loggedIn, main, hasWarnings);
        var originals = _store.ListBackups().Where(b => b.IsOriginal).GroupBy(b => b.Puuid)
            .ToDictionary(g => g.Key, g => g.MaxBy(b => b.CreatedAt)!.Path);

        var rows = _store.KnownAccounts()
            .Select(a => new AccountRowViewModel(a.Puuid, a.Account, a.Puuid == main, a.Puuid == loggedIn,
                originals.GetValueOrDefault(a.Puuid), _rowActions, hasWarnings: a.Puuid == loggedIn && hasWarnings))
            .OrderByDescending(r => r.IsMain)
            .ThenByDescending(r => r.IsLoggedIn)
            .ThenByDescending(r => r.LastSeen)
            .ToList();

        Accounts.Clear();
        foreach (var row in rows)
        {
            Accounts.Add(row);
            _ = LoadRowIconAsync(row);
        }
        Raise(nameof(HasKnownAccounts));
        Raise(nameof(ShowAccountSearch));
        Raise(nameof(NoAccountMatches));
        Raise(nameof(AccountsHeading));
        if (!ShowAccountSearch && _accountSearch != "") AccountSearch = "";
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task LoadRowIconAsync(AccountRowViewModel row)
    {
        var icon = await LoadProfileIconAsync(row.ProfileIconId);
        if (icon is not null) row.Icon = icon;
    }

    private void RefreshAccounts()
    {
        if (_accountsBuiltFor != (_host.Engine.Status.Account?.Puuid, _store.LoadSettings().MainAccountPuuid, HasWarnings))
        {
            RebuildAccounts();
            return;
        }
        var now = DateTimeOffset.Now;
        foreach (var row in Accounts)
        {
            row.RefreshDetail(now);
            if (!row.HasIcon) _ = LoadRowIconAsync(row);
        }
    }

    public StatusTone Tone => _view.Tone;
    public string Headline => _view.Headline;
    public string Detail => _view.Detail;
    public string MainSetupInfo => _mainSetupInfo;
    public bool HasWarnings => Warnings.Count > 0;
    public bool HasAccount => _host.Engine.Status.Account is not null;
    public bool HasMainSetup { get; private set; }

    /// <summary>Respect the Windows "show animations" setting.</summary>
    public bool AnimationsEnabled => SystemParameters.ClientAreaAnimation;

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (!Set(ref _startWithWindows, value)) return;
            _settings = _store.LoadSettings(); // don't write back a stale copy of the other settings
            _settings.StartWithWindows = value;
            _store.SaveSettings(_settings);
            if (!AppDataStore.IsSandboxed && Environment.ProcessPath is { } exe) StartupRegistration.Apply(value, exe);
        }
    }

    public void Refresh()
    {
        var status = _host.Engine.Status;
        var main = _store.LoadMainSetup();
        HasMainSetup = main is not null;
        _view = StatusText.Describe(status, HasMainSetup, DateTimeOffset.Now);
        _mainSetupInfo = main is null
            ? "No main setup yet"
            : $"Main setup from {main.CapturedFromRiotId}, updated {StatusText.Ago(DateTimeOffset.Now - main.CapturedAt)}";

        Warnings.Clear();
        foreach (var w in status.Warnings) Warnings.Add(w);

        Raise(nameof(AccountName));
        Raise(nameof(AccountDetail));
        Raise(nameof(AccountInitial));
        RefreshAccountIcon();
        Raise(nameof(Tone));
        Raise(nameof(Headline));
        Raise(nameof(Detail));
        Raise(nameof(MainSetupInfo));
        Raise(nameof(HasWarnings));
        Raise(nameof(HasAccount));
        Raise(nameof(HasMainSetup));

        RefreshStatusDetail(status);
        RefreshActions();
        RefreshAccounts();
        Raise(nameof(ShowPill));
        Raise(nameof(StatusPill));
        Raise(nameof(StatusDetail));
        Raise(nameof(HasStatusDetail));
        CommandManager.InvalidateRequerySuggested();
    }

    private void ReloadSettings()
    {
        _settings = _store.LoadSettings();
        foreach (var t in AccountSections.Concat(ExtraSections)) t.IsEnabled = _settings.IsEnabled(t.Section);
        Refresh();
    }

    private SectionToggleViewModel Toggle(SyncSection section, string title, string description) =>
        new(section, title, description, _settings.IsEnabled(section), OnSectionChanged);

    private void OnSectionChanged(SyncSection section, bool enabled)
    {
        _settings = _store.LoadSettings();
        if (enabled) _settings.EnabledSections.Add(section);
        else _settings.EnabledSections.Remove(section);
        _store.SaveSettings(_settings);
    }
}

/// <summary>What the view model needs from the app: dialogs and windows.</summary>
public interface IAppShell
{
    bool Confirm(string title, string message, string primary, string secondary);
    void ShowError(Exception e);
    void ShowEditor();
    void ShowBackups();

    /// <summary>The backups window, for one account's backups.</summary>
    void ShowBackupsFor(string puuid);

    /// <summary>Lets the user pick which differences to copy into main. Null when they cancel.</summary>
    IReadOnlyCollection<DiffItem>? ShowReviewChanges(MainUpdatePreview preview);
    void ChooseLeagueFolder();
    void OpenFolder(string path);
    void ShowMessage(string title, string message);
    void Notify(string message);

    /// <summary>Quit right away so the update can replace the program.</summary>
    void ExitForUpdate();
}
