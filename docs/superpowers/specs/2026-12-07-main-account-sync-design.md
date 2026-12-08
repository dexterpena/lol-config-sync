# Main account, per-account sync state and "Update main" review

Date: 2026-12-07 · Status: draft for approval

## Intent

The user plays on several League accounts and wants one **main account** whose settings every other account copies. Today the app keeps a "main setup", but any in-game change on any account silently flows back into it, so the main setup drifts toward whichever account was last touched and the user can't tell which accounts actually match.

The user wants:

1. A main account that stays main until they change it.
2. Every account they log into loads the main account's settings.
3. If they change settings on a secondary account, nothing changes in main unless they choose **Update main from this account**. That flow shows exactly which settings would change.
4. Every account they've used is tracked, along with its original-settings backup, and that backup can be restored at any time. A restore overwrites that account only, never main.
5. The app clearly shows when an account's current settings aren't in sync with main.
6. The whole thing should be as easy and intuitive as possible, with polished UI and UX.

## Goals

- A persistent main account identity (`MainAccountPuuid`), which changes only by explicit user action.
- A sync state for each account, visible at a glance: **Synced**, **Changed** (differs from main), **Own settings** (restored or paused) and **Never synced**.
- An explicit, reviewable "Update main from this account" with a per-setting diff and opt-out checkboxes.
- An Accounts panel listing every known account, with actions for each.
- Restoring an original or any backup puts that account in **Own settings**. It stays there (shown as "Not synced") across logins until the user presses **Sync to main**.

## Non-goals

- Syncing between PCs, or any cloud storage.
- Changing the backup format or retention (original kept forever, plus the 10 most recent).
- Changing Porofessor rune-slot handling, per-account values (overrides) or section toggles.

## Anti-goals (failure even if it "works")

- Main silently changing because of something done on a secondary account.
- A restore being undone behind the user's back on the next login.
- A diff dialog that shows raw JSON keys instead of the friendly names the editor already uses.
- Any path that writes to an account without backing it up first. The existing safety rule stays.

## Constraints

- WPF on .NET 10. Use the existing theme (`Themes/Theme.xaml`: navy, gold accent, teal toggles) and MVVM (`ObservableObject`, `RelayCommand`).
- `SyncEngine`'s locking, cancellation and backup-before-write rules are kept unchanged.
- Existing users upgrading must keep their setup. Migration: if `MainAccountPuuid` is missing, set it to `main-setup.json`'s `CapturedFromPuuid`.

## Approaches considered

- **A. Extend the current engine (chosen).** Add the main account ID, turn auto-capture into drift detection and record a state for each account. Add a review dialog and an Accounts panel. This reuses the push, backup, diff and setting-label code.
- **B. Keep auto-capture with an off switch.** It's cheaper, but it keeps two behaviours and gives no clear "what differs" view, which goes against the request.
- **C. Rewrite the sync model.** It would cost more and add risk without benefit, since the existing safety rules are what we want.

The user picked **A**.

## Design

### Data

`settings.json` (`AppSettings`):
- `MainAccountPuuid: string?` and `MainAccountRiotId: string?`.

New `accounts.json` (`AccountRegistry`, saved through `AppDataStore`), keyed by puuid:
- `RiotId`, `ProfileIconId`, `LastSeen`
- `State`: `NeverSynced | Synced | Changed | OwnSettings`
- `LastSyncedAt`

Every login upserts its entry. Accounts that only appear in existing backup folders are also listed, built from `ListBackups()`.

### Behaviour

**Login (any account):**
- On the main account, push main as today. An in-game change on main updates main automatically, as today, because it *is* main.
- On a secondary account in `OwnSettings`, don't push. The state stays the same, and the status says "Using its own settings — Sync to main to match."
- On any other secondary account, back it up, push main and set the state to `Synced`.

**In-game changes on a secondary account:** in-game changes are no longer written into main. When the existing capture hook fires (same settle and debounce rules), the app compares the account's current values with what main would push (main plus that account's overrides, filtered by toggles and exclusions). If they differ, the state becomes `Changed`. If they match again, it returns to `Synced`. Changes to settings that have a per-account override still update that override, as today.

**Update main from this account:** available when a secondary account is logged in and idle.
1. Read the account's current settings using the existing `CaptureAsync`.
2. Build a diff against main, limited to enabled sections and non-excluded keys, and skipping keys that are per-account overrides.
3. Show the **Review changes** dialog (below). On confirm, write the ticked items into main. Main's previous version is already kept in `main-setup.prev.json`. Set this account to `Synced` and mark other `Synced` accounts as needing a push. They pick it up on their next login, which pushes anyway.

**Restore (original or any backup):** as today, then set the state to `OwnSettings`. It persists until **Sync to main**.

**Sync to main:** the existing "Sync now". It pushes main and sets the state to `Synced`.

**Make main:** this replaces "Use this account as main". It requires confirmation, which names both accounts. It captures the account into main as today, sets `MainAccountPuuid`, and marks the account `Synced`.

### UI

**Main window.** Keep the current header and status card and the "What syncs" toggles. Replace the two status buttons with a contextual action row, and add an **Accounts** section above "What syncs".

The status card shows the current account's state as a coloured pill with an icon and a label. Colour is never used alone.
- Main: gold "★ Main account"
- Synced: teal "✓ In sync with main"
- Changed: amber "● Differs from main", with primary action **Update main…** and secondary **Revert to main**
- Own settings: slate "⊘ Not synced", with primary **Sync to main**

```
┌ Accounts ─────────────────────────────────────────────┐
│ [icon] Dexter#NA1     ★ Main                   ⋯      │
│ [icon] Smurf#NA1      ✓ In sync · 2h ago       ⋯      │
│ [icon] Alt#EUW        ● Differs from main      ⋯      │
│ [icon] Old#NA1        ⊘ Not synced            ⋯      │
└───────────────────────────────────────────────────────┘
⋯ menu: Make main · Restore original… · Backups… · (Sync to main when logged in)
```

The current account's row is highlighted with "Logged in". Actions that need the account to be logged in are disabled for other rows, with a tooltip such as "Log into Alt#EUW to restore".

**Review changes dialog** ("Update main from Alt#EUW"):

```
Update main from Alt#EUW
12 settings will change in your main setup.

▾ Hotkeys (5)                                    [✓]
   [✓] Ability 1 (Q)          Q        →  A
   [✓] Quick cast all         Off      →  On
▾ Interface (2)                                  [✓]
   [✓] HUD scale              0.75     →  0.90
▾ Rune pages                                     [✓]
   [✓] 3 pages changed: "Mid AP" edited, "Jungle" added

        [Cancel]                [Update main (12)]
```

- Rows are grouped like the editor, using `SettingLabels`. Old values are muted and struck through, and new values are gold.
- Group checkboxes are tri-state. The primary button's count updates live and is disabled at 0.
- Rune pages, item sets and client settings get one row per group with a summary (added, removed or edited by name), not a key-level diff.
- After it's applied, show "Main updated from Alt#EUW · 12 settings" with an **Undo** link for about 10 seconds. Undo restores `main-setup.prev.json`. This follows the guideline to prefer undo over a nag for reversible actions.

**Restore original** confirmation names the account: "Restore Alt#EUW to its original settings? This replaces Alt#EUW's current settings. Your main setup isn't changed." The buttons are **Restore Alt#EUW** and **Keep current**.

UX rules: keyboard navigable, visible focus, 4.5:1 contrast on the navy background, minimum 32px row height for a desktop pointer, and the existing tray toast after each action.

## Decided by the user

- After a restore, the account keeps its own settings across logins until **Sync to main** (option 1).
- Approach A.

## Builder's calls (marked as proposals)

- The file name `accounts.json` and the four state names.
- Changes made in-game on main still update main automatically.
- Undo is a toast, not history. Deeper history stays as the backups.
- A summary row for rune pages, item sets and client settings rather than a diff for each field.
- Migration of `MainAccountPuuid` from `main-setup.json`.

## Resolved after review

- **Fresh install:** keep today's first-run prompt, "Use this account as main?". Choosing yes sets `MainAccountPuuid`. Until a main account exists, no account is pushed. This is existing behaviour, so it's already settled.
- **When main changes (user):** this covers Update main, an in-game change on main, Undo and Make main. The user is told with a tray toast and a line in the status card: "Main setup updated from X". If the logged-in account is `Synced`, the new main is pushed to it right away, as soon as it's out of a game. Other `Synced` accounts get it automatically on their next login. Accounts in `OwnSettings` aren't touched. They stay "Not synced" until the user presses **Sync to main**.
- **Scope follows the toggles (user):** drift detection, the Update-main diff and pushes only cover the categories switched on in "What syncs". Turning on only Hotkeys means only hotkeys sync and only hotkeys count toward "Differs from main". Rune pages stay an optional toggle like any other category. Turning them off also removes them from drift.
- **On main itself (user):** an in-game change while logged into main updates main automatically.
- **After Make main (user):** the new main is `Synced`. The previous main becomes `OwnSettings`, labelled "Not synced", and syncs again only when the user explicitly presses **Sync to main** on it.
- **Label (builder's call):** the `OwnSettings` label is "⊘ Not synced". It's used for both restored accounts and the former main.
- **After Undo** (builder's call): no state rollback. Restoring `main-setup.prev.json` changes main's `CapturedAt`, so the rule above marks other accounts as due for an update. The account that Undo was about is set to `Changed`, because it still holds the values that were just taken back out of main.

## Testing

Unit tests in `LolConfigSync.Core.Tests` using the existing `EngineHarness` and fakes:
- A secondary account's in-game change no longer alters main and sets `Changed`. Reverting sets `Synced`.
- A change on main still updates main.
- An `OwnSettings` account isn't pushed on login. Sync to main pushes it and sets `Synced`.
- The Update-main diff respects toggles, exclusions and overrides, and applies only ticked items.
- Make main switches `MainAccountPuuid`. Migration fills it from an existing main setup.
- Registry persistence and the backup-folder fallback.
