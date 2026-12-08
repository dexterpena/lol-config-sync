# Main Account & Per-Account Sync State Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Pin a main account, stop changes made on other accounts from silently flowing into main, record a sync state for each account, and add a reviewable "Update main from this account" flow plus an Accounts panel.

**Architecture:** The Core gains an `AccountRegistry` (accounts.json) and a pure `MainDiff` (diff and apply). `SyncEngine` branches on "is this the main account?". On main, capture behaves as today. On any other account, the capture hook only recomputes drift (Synced/Changed). New engine methods cover Update-main, Make-main, Undo and Sync-to-main. In the WPF App, the main window gets a status pill and an Accounts list, plus a new `ReviewChangesWindow`.

**Tech Stack:** .NET 10, WPF (MVVM: `ObservableObject`, `RelayCommand`), xUnit, `FakeTimeProvider`, and the existing `EngineHarness`, `FakeLeagueGateway` and `FakeAccountState` fakes.

**Spec:** `docs/superpowers/specs/2026-12-07-main-account-sync-design.md`

## Global Constraints

- Never write to an account without a successful backup first (existing rule in `PushAsync`, unchanged).
- Main changes only through: an in-game change while logged into main, Update main (confirmed), Make main (confirmed), Undo, or the editor.
- `OwnSettings` accounts are never pushed automatically. Only **Sync to main** pushes them.
- An account seen for the first time gets main pushed automatically (state `NeverSynced` → `Synced`).
- Drift, diff and push all respect the `EnabledSections` toggles and `ExcludedKeys`. Keys with a per-account override never appear in the diff.
- Copy: pill labels are exactly `★ Main account`, `✓ In sync with main`, `● Differs from main`, `⊘ Not synced` and `Never synced`. The toast after Update main reads `Main updated from {RiotId} · {n} settings`. The notification when main changes reads `Main setup updated from {RiotId}`.
- Migration: if `AppSettings.MainAccountPuuid` is null and `main-setup.json` exists, set it from `CapturedFromPuuid`/`CapturedFromRiotId`.
- Use the existing theme resources in `Themes/Theme.xaml` and add no new colour literals in views. Contrast must be at least 4.5:1, the pill always shows an icon character plus a label, and rows are at least 32px tall.

## Review Focus

1. **The logged-in account changes while the Review dialog is open:** Apply must refuse ("The logged-in account changed") and leave main untouched. *Test in Task 4.*
2. **Update main applied with zero ticked items:** the button is disabled, and the engine treats an empty list as a no-op that doesn't bump `CapturedAt`. *Tests in Tasks 2 and 6.*
3. **Rune pages toggled off:** rune differences produce neither `Changed` nor a diff row. *Test in Task 3.*
4. **An existing user upgrades with a main setup captured from an account that isn't the current login:** after migration that account is main, and the logged-in secondary doesn't overwrite main on its next in-game change. *Test in Task 3.*
5. **Undo after the account switched:** Undo still restores `main-setup.prev.json`, and it doesn't push to the newly logged-in account if that account is `OwnSettings`. *Test in Task 4.*

---

### Task 1: Account registry, main-account settings and migration

**Files:**
- Create: `src/LolConfigSync.Core/Model/AccountRegistry.cs`
- Modify: `src/LolConfigSync.Core/Model/AppSettings.cs`, `src/LolConfigSync.Core/Storage/AppDataStore.cs`
- Test: `tests/LolConfigSync.Core.Tests/Storage/AccountRegistryTests.cs`

**Interfaces:**
- Produces:
  - `enum AccountSyncState { NeverSynced, Synced, Changed, OwnSettings }`
  - `sealed class KnownAccount { string RiotId; int ProfileIconId; DateTimeOffset LastSeen; AccountSyncState State; DateTimeOffset? LastSyncedAt; }`
  - `sealed class AccountRegistry { Dictionary<string, KnownAccount> Accounts; KnownAccount Upsert(Account a, DateTimeOffset now); AccountSyncState StateOf(string puuid) /* NeverSynced if absent */; void SetState(string puuid, AccountSyncState s, DateTimeOffset? syncedAt = null); }`
  - `AppSettings.MainAccountPuuid : string?`, `AppSettings.MainAccountRiotId : string?`
  - `AppDataStore.LoadAccounts() : AccountRegistry`, `AppDataStore.SaveAccounts(AccountRegistry)` (file `accounts.json`)
  - `AppDataStore.KnownAccounts() : IReadOnlyList<(string Puuid, KnownAccount Account)>`: the registry merged with accounts that only appear in `ListBackups()` (state `NeverSynced`, LastSeen = newest backup)
  - `AppDataStore.EnsureMainAccount() : void`: the migration rule from the Global Constraints

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Upsert_then_reload_round_trips_state()
// Upsert(Alt, t); SetState(Alt.Puuid, Changed); Save; Load → StateOf(Alt.Puuid) == Changed, RiotId == "Alt#EUW"
[Fact] public void Unknown_account_is_NeverSynced()
[Fact] public void KnownAccounts_includes_backup_only_accounts()
// SaveBackup(snapshot from "puuid-x"/"Old#NA1") with empty registry → KnownAccounts contains puuid-x, State NeverSynced
[Fact] public void EnsureMainAccount_migrates_from_main_setup()
// SeedMainSetup (captured from Main); settings without MainAccountPuuid → EnsureMainAccount → LoadSettings().MainAccountPuuid == "puuid-main"
[Fact] public void EnsureMainAccount_keeps_existing_choice()
```

- [ ] **Step 2: Run** `dotnet test --filter AccountRegistryTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement** the types and store methods above. The registry uses `WriteAtomic` and `TryRead` like the other files.
- [ ] **Step 4: Run** `dotnet test`. Expected: all pass.
- [ ] **Step 5: Commit** `feat(core): account registry and pinned main account`

### Task 2: MainDiff (build and apply)

**Files:**
- Create: `src/LolConfigSync.Core/Sync/MainDiff.cs`
- Test: `tests/LolConfigSync.Core.Tests/Sync/MainDiffTests.cs`

**Interfaces:**
- Consumes: `SettingsFilter`, `SectionMap.SectionFor`, `SettingLabels.For`, `RunePagePlanner.WithoutToolPages`, `AccountOverrides.Has`
- Produces:
  - `sealed record DiffItem(SyncSection Section, string Group, string Label, string? OldText, string? NewText, SettingKey? Key, SnapshotPart? Part)`. Exactly one of `Key` (a key/value setting) or `Part` (`Runes`, `ItemSets` or `Client`, as a summary row) is set.
  - `static IReadOnlyList<DiffItem> MainDiff.Build(SetupSnapshot main, SetupSnapshot current, AppSettings settings, AccountOverrides overrides, string puuid)`
  - `static bool MainDiff.HasDrift(...)` with the same parameters, returning `Build(...).Count > 0`
  - `static SetupSnapshot MainDiff.Apply(SetupSnapshot main, SetupSnapshot current, IEnumerable<DiffItem> picked, AppSettings settings)` returns a new snapshot. Key items copy `current`'s value. Part items copy the whole part (runes go through `WithoutToolPages`).
- Rules: only enabled sections and non-excluded keys count. Keys `overrides.Has(puuid, key)` are skipped. Rune pages are compared like `SamePages`, so move that helper to `RunePagePlanner.SamePages` as `public static` and make the engine call it. The rune summary text looks like `"Mid AP" edited, "Jungle" added, "Old" removed`, matched by name. `Group` is the section's display title (Hotkeys, Interface and so on). Value text: booleans render as `On`/`Off`, everything else uses `ToJsonString()` with the quotes trimmed.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Changed_key_appears_with_old_and_new_text()
// main HUD.GlobalScale 0.5, current 0.9 → one item, Label == SettingLabels.For(key), OldText "0.5", NewText "0.9"
[Fact] public void Disabled_section_and_excluded_key_are_ignored()
[Fact] public void Override_key_is_ignored()
[Fact] public void Runes_toggled_off_produce_no_row()
[Fact] public void Rune_change_is_one_summary_row()   // Part == Runes, NewText contains "\"AltPage\" added"
[Fact] public void Apply_copies_only_picked_items()   // two diffs, pick one → main has that one only
[Fact] public void Apply_with_nothing_picked_returns_equal_snapshot() // JsonNode.DeepEquals on settings, CapturedAt unchanged
```

- [ ] **Step 2: Run** `dotnet test --filter MainDiffTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `MainDiff`, then move `SamePages` into `RunePagePlanner`.
- [ ] **Step 4: Run** `dotnet test`. Expected: all pass.
- [ ] **Step 5: Commit** `feat(core): diff between main and an account`

### Task 3: Engine behaviour that depends on account state (login, drift, restore)

**Files:**
- Modify: `src/LolConfigSync.Core/Sync/SyncEngine.cs`, `src/LolConfigSync.Core/Sync/SyncStatus.cs`
- Modify tests: `tests/LolConfigSync.Core.Tests/Sync/SyncEngineCaptureTests.cs`. Existing tests that expect changes on Alt to land in main must log in as `Main` instead (`new FakeLeagueGateway(Main, MainState())`), because capture into main now only happens on main.
- Create test: `tests/LolConfigSync.Core.Tests/Sync/SyncEngineAccountStateTests.cs`

**Interfaces:**
- Consumes: Task 1 and Task 2 APIs
- Produces:
  - `SyncStatus` gains `AccountSyncState AccountState` and `bool IsMain` (defaults `NeverSynced`, `false`)
  - `event Action? SyncEngine.AccountsChanged`, raised whenever the registry is saved
- Behaviour:
  - `HandleLoginAsync`: `store.EnsureMainAccount()` and `registry.Upsert`. The first-run prompt still applies when there's no main setup, and adopting sets `MainAccountPuuid`. If the account is main, push as today (state `Synced`). If its state is `OwnSettings`, don't push and set status `Synced` with `AccountState = OwnSettings`. Otherwise push, and on success set state `Synced` with `LastSyncedAt = now`.
  - Capture path: if `_account.Puuid == MainAccountPuuid`, keep today's `FlushAsync` behaviour. Otherwise `FlushAsync` writes per-account override changes as today but **doesn't write main**. Instead it builds a `current` snapshot (main cloned, with pending values merged and runes, item sets and client settings re-read as today) and sets state `Changed` or `Synced` from `MainDiff.HasDrift`. If a read fails, the state stays as it is.
  - `RestoreBackupAsync`: after success, set state `OwnSettings`.
  - `PushMainSetupAsync` ("Sync to main"): pushes even when the state is `OwnSettings`, then sets `Synced`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Secondary_change_does_not_touch_main_and_marks_Changed()
// SeedMainSetup; log in Alt; settle; HUD 0.9 event; flush → main scale still 0.5; registry Alt == Changed; Status.AccountState == Changed
[Fact] public async Task Reverting_secondary_change_returns_to_Synced()
[Fact] public async Task Main_account_change_updates_main()
[Fact] public async Task OwnSettings_account_is_not_pushed_on_login()
// registry Alt=OwnSettings; log in Alt → gw.GameSettings unchanged (still Alt's 0.9), no new backup file
[Fact] public async Task Sync_now_pushes_OwnSettings_account_and_marks_Synced()
[Fact] public async Task Restore_marks_account_OwnSettings()
[Fact] public async Task First_login_of_new_account_pushes_and_marks_Synced()
[Fact] public async Task Rune_difference_with_runes_toggled_off_stays_Synced()
[Fact] public async Task Upgraded_user_main_is_migrated_and_secondary_cannot_overwrite_it()
// Review Focus 4: SeedMainSetup (from Main), no MainAccountPuuid; log in Alt; change → main unchanged; settings.MainAccountPuuid == Main.Puuid
```

- [ ] **Step 2: Run** `dotnet test --filter SyncEngineAccountStateTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the behaviour above in `SyncEngine`, and retarget the existing capture tests.
- [ ] **Step 4: Run** `dotnet test`. Expected: all pass, including the existing push and safety suites.
- [ ] **Step 5: Commit** `feat(core): per-account sync state; secondaries no longer write main`

### Task 4: Engine actions: Update main, Make main, Undo, and propagating changes to main

**Files:**
- Modify: `src/LolConfigSync.Core/Sync/SyncEngine.cs`
- Test: `tests/LolConfigSync.Core.Tests/Sync/SyncEngineMainActionsTests.cs`

**Interfaces:**
- Consumes: Tasks 1–3
- Produces:
  - `Task<MainUpdatePreview> PreviewMainUpdateAsync(CancellationToken ct)` and `sealed record MainUpdatePreview(Account Account, SetupSnapshot Current, IReadOnlyList<DiffItem> Items)`. This throws `InvalidOperationException` if no account is logged in, the account is main, or it isn't idle.
  - `Task ApplyMainUpdateAsync(MainUpdatePreview preview, IReadOnlyCollection<DiffItem> picked, CancellationToken ct)`. This throws `InvalidOperationException("The logged-in account changed")` if `_account.Puuid != preview.Account.Puuid`. An empty `picked` is a no-op. On apply, save `MainDiff.Apply(...)` with `CapturedAt = now` and `CapturedFrom = account`, set this account `Synced`, then call `OnMainChanged(account.RiotId)`.
  - `Task MakeMainAsync(CancellationToken ct)`: replaces `AdoptCurrentAccountAsMainAsync`, keeping it as an `[Obsolete]` forwarder only if the App still calls it after Task 5 (otherwise remove it). It sets `MainAccountPuuid` and `RiotId`, makes the previous main `OwnSettings` and the new main `Synced`, then calls `OnMainChanged`.
  - `Task UndoMainUpdateAsync(string undoneFromPuuid, CancellationToken ct)`: saves `store.LoadPreviousMainSetup()` as main (`CapturedAt = now`), sets `undoneFromPuuid` to `Changed`, then calls `OnMainChanged`.
  - `private void OnMainChanged(string fromRiotId)`: raises `Notify("Main setup updated from {fromRiotId}")` and sets status detail. If the logged-in account isn't main, isn't the account the change came from, and its state is `Synced`, it sets `_pushPending = true` and calls `TryPushAsync`. Also call it from the main-account capture flush when main changed.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Preview_lists_differences_for_secondary()
[Fact] public async Task Apply_writes_only_picked_items_and_marks_Synced()
[Fact] public async Task Apply_refuses_when_account_changed()           // Review Focus 1: main file bytes unchanged
[Fact] public async Task Apply_with_empty_pick_is_noop()                // Review Focus 2: CapturedAt unchanged
[Fact] public async Task Preview_on_main_account_throws()
[Fact] public async Task MakeMain_switches_main_and_marks_previous_OwnSettings()
[Fact] public async Task Main_change_pushes_to_logged_in_Synced_account_and_notifies()
// SeedMainSetup twice (so main-setup.prev.json exists, with a different HUD scale); log in Alt (Synced);
// UndoMainUpdateAsync("puuid-other") → gw.Game HUD scale == prev value; Notifications contains "Main setup updated from"
[Fact] public async Task Main_change_does_not_push_to_OwnSettings_account()   // Review Focus 5
[Fact] public async Task Undo_restores_previous_main_and_marks_source_Changed()
```

- [ ] **Step 2: Run** `dotnet test --filter SyncEngineMainActionsTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the methods above, all under `LockedAsync`.
- [ ] **Step 4: Run** `dotnet test`. Expected: all pass.
- [ ] **Step 5: Commit** `feat(core): update main from account, make main, undo`

### Task 5: Main window: status pill, action row and Accounts panel

**Files:**
- Create: `src/LolConfigSync.App/ViewModels/AccountRowViewModel.cs`
- Modify: `src/LolConfigSync.App/ViewModels/MainViewModel.cs`, `src/LolConfigSync.App/MainWindow.xaml`, `src/LolConfigSync.App/Themes/Theme.xaml` (pill styles: `PillMain` gold, `PillSynced` teal, `PillChanged` amber, `PillNotSynced` slate, built from existing brushes or new brush resources defined only in Theme.xaml), `src/LolConfigSync.App/Converters.cs` (if a state→style converter is needed), and `IAppShell` (add `ShowReviewChanges(MainUpdatePreview)`, `ShowBackupsFor(string puuid)` and `Confirm(title, body, yesText, noText)` if it doesn't already exist with labelled buttons)
- Test: manual run in sandbox mode (see CONTRIBUTING.md), plus `dotnet build`

**Interfaces:**
- Consumes: `SyncStatus.AccountState/IsMain`, `SyncEngine.AccountsChanged`, `AppDataStore.KnownAccounts()`, Task 4 methods
- Produces:
  - `AccountRowViewModel { string RiotId; ImageSource? Icon; string PillText; string PillStyleKey; string Detail /* "2h ago" via StatusText.Ago */; bool IsMain; bool IsLoggedIn; ICommand MakeMainCommand, RestoreOriginalCommand, BackupsCommand, SyncToMainCommand; }`. Commands that need a login are disabled when `!IsLoggedIn`, with the tooltip `Log into {RiotId} to …`.
  - `MainViewModel.Accounts : ObservableCollection<AccountRowViewModel>`, rebuilt on `AccountsChanged` via the dispatcher. Order: main first, then logged-in, then by LastSeen descending.
  - `MainViewModel.PrimaryAction`/`SecondaryAction` (text plus command) chosen by state: Changed → `Update main…` / `Revert to main`, OwnSettings → `Sync to main`, Synced or main → `Sync now` only. `Revert to main` = `PushMainSetupAsync`.
- Layout: the pill sits under the account name in the status card, followed by the action row. The Accounts section goes above "What syncs" and is an `ItemsControl` of rows: a 32px icon or initial, the Riot ID, the pill, a "Logged in" tag and a `⋯` button that opens a ContextMenu. Make main confirmation: title `Make {RiotId} your main account?`, body `{RiotId}'s settings become the main setup. {PrevRiotId} will stop syncing until you sync it.`, buttons `Make main` / `Cancel`. Restore original confirmation uses the spec's copy, with the buttons `Restore {RiotId}` / `Keep current`.

- [ ] **Step 1: Implement** the view models and XAML above.
- [ ] **Step 2: Run** `dotnet build`. Expected: 0 errors, 0 new warnings.
- [ ] **Step 3: Manual check** in a sandbox run (`$env:LOLCONFIGSYNC_DATA_DIR=...; dotnet run --project src/LolConfigSync.App`) with a hand-made `accounts.json` containing four accounts in each state. Every pill shows its icon and label, keyboard Tab reaches each `⋯`, and disabled items show tooltips. Take a screenshot.
- [ ] **Step 4: Commit** `feat(app): account sync status and accounts panel`

### Task 6: Review changes dialog and Undo toast

**Files:**
- Create: `src/LolConfigSync.App/ReviewChangesWindow.xaml(.cs)`, `src/LolConfigSync.App/ViewModels/ReviewChangesViewModel.cs`
- Modify: `src/LolConfigSync.App/App.xaml.cs` or the shell implementation (`ShowReviewChanges`), `MainViewModel` (Update main command and the undo banner), `MainWindow.xaml` (banner)
- Test: `dotnet build` and a manual sandbox check

**Interfaces:**
- Consumes: `MainUpdatePreview`, `DiffItem`, `ApplyMainUpdateAsync`, `UndoMainUpdateAsync`
- Produces:
  - `ReviewChangesViewModel { string Title /* "Update main from {RiotId}" */; string Subtitle /* "{n} settings will change in your main setup." */; IReadOnlyList<DiffGroupViewModel> Groups; int PickedCount; ICommand ApplyCommand /* disabled when PickedCount == 0, text "Update main ({PickedCount})" */; ICommand CancelCommand; }`
  - `DiffGroupViewModel { string Name; bool? IsChecked /* tri-state, setting it sets all children */; IReadOnlyList<DiffRowViewModel> Rows; }` and `DiffRowViewModel { DiffItem Item; bool IsChecked; }`
  - After apply, `MainViewModel` shows a banner `Main updated from {RiotId} · {n} settings` with an `Undo` link for 10 seconds (a `DispatcherTimer`). Undo calls `UndoMainUpdateAsync(preview.Account.Puuid)`.
- Visuals: old value muted with strikethrough, an arrow, then the new value in the gold accent brush. Groups are expanders, open by default. Esc cancels and Enter applies. If preview fails (not idle, for example), show the exception message via `shell.ShowMessage`.

- [ ] **Step 1: Implement** the dialog and banner above.
- [ ] **Step 2: Run** `dotnet build`. Expected: 0 errors.
- [ ] **Step 3: Manual check** (sandbox): untick everything and the button disables at 0. A group checkbox goes indeterminate when one child is unticked. Undo appears and disappears after 10 seconds.
- [ ] **Step 4: Commit** `feat(app): review changes before updating main`

### Task 7: Backups window state, docs and changelog

**Files:**
- Modify: `src/LolConfigSync.App/ViewModels/BackupsViewModel.cs` (restore message: `Restored {RiotId} to {When}. It now shows as Not synced and keeps these settings until you press Sync to main.`, plus an optional filter to one account for `ShowBackupsFor`), `README.md` (How to use, Features and the data file table gain `accounts.json`; describe Main / Differs / Not synced and Update main), `CHANGELOG.md` (an Unreleased entry), `docs/architecture.md` (capture vs drift)
- Test: `dotnet test` and `dotnet build`

- [ ] **Step 1: Implement** the changes above.
- [ ] **Step 2: Run** `dotnet test` and `dotnet build`. Expected: all green.
- [ ] **Step 3: Commit** `docs: main account, sync states and Update main`
