# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).
The release workflow uses each version's section below as that release's notes on GitHub.

## [1.3.5] - 2026-12-27

- Fixed repeated “UpdateToolTip failed” and “Show notification failed” popups. If Windows loses the tray icon, LoL Config Sync tries to restore it and retries the update once. Syncing continues even if the tray is unavailable.
- Fixed an error that could appear when closing the app during a status update.

## [1.3.4] - 2026-12-23

- Fixed a problem where repeated syncs switched keys between gameplay and TFT or spectator controls. Gameplay now takes priority when shortcuts overlap.
- If abilities, items, Stop or the scoreboard lost their keys, use **Sync now** after updating to restore them from your main setup. League may leave overlapping TFT or spectator commands unbound. Assign separate keys in **Edit settings** to sync those commands.

## [1.3.3] - 2026-12-21

- Fixed a “different preference format” warning that prevented older main setups from syncing champion-select favorites. Syncing can now replace extra favorites on other accounts. Their previous favorites are saved in **Backups** before sync.

## [1.3.2] - 2026-12-19

- Open League and LoL Config Sync in either order. The app looks for the running client again after startup and reconnects after a restart, even if an old install folder is still present.
- Added **Choose League folder** while waiting for League. A missing folder no longer blocks startup.
- The app retries delayed account and settings lookups, waits for settings to load before offering to save a main setup, and recovers if the connection closes during login.

## [1.3.1] - 2026-12-11

- Stopped syncing League's internal HUD mouse click bindings (`evtOnUIMouse1`, `evntHudMoveableSelect`), which collided with Danger Ping (`[Ctrl][Button 1]`) and triggered repeated hotkey warnings. Existing main setups drop those keys automatically.
- When two hotkeys in your main setup share the same key and League unbinds one of them, the warning now names the key and both actions so you can change or exclude one in **Edit settings** instead of retrying in a loop. Unkept keys are also logged in `log.txt`.
- Syncs that finish with warnings now clearly show **Synced to … with warnings** and an amber **⚠ Synced with warnings** pill (and amber border/emblem) instead of saying **In sync with main** next to a red bar. Red is reserved for stopped syncs.
- Fixed the main status diamond emblem staying grey instead of reflecting the current sync state.

## [1.3.0] - 2026-12-11

- Syncs more of your client: **color filters** and other game settings the League client hides from other apps, **voice chat** settings (including mic sensitivity and activation), the **client window size**, **client music**, the **chat filter** and **close client during game**. Settings tied to this PC, like your chosen microphone, are left alone.
- Fixed the repeated "League didn't keep some Hotkeys settings" warning after a sync. League reports an unbound hotkey two ways and the app now treats them as the same.
- Added Practice Tool and replay shortcuts, champion-specific hotkey inheritance, client mixer levels, low-spec options, noise suppression, friend-list preferences and collection filters. Each sync category now describes the settings it covers.
- An existing main setup picks up the new settings the next time you log into your main account.

## [1.2.1] - 2026-12-07

- The main window is now landscape: your account and the **Accounts** list on the left, **What syncs** and the app's tools on the right. You can resize it.
- The **Accounts** list scrolls on its own, so the window stays the same size however many accounts you have. With 8 or more accounts a search box filters the list by Riot ID.
- Each account row shows when it last synced or was seen under its Riot ID.
- New fonts: Cinzel for headings and Inter for everything else. Both ship with the app.

## [1.2.0] - 2026-12-07

- Pick a **main account**. It stays main until you choose **Make main** on another account. Existing setups keep their current account as main.
- Changes you make in-game on any other account no longer flow into your main setup. The account shows **Differs from main** instead, and main stays as it is.
- **Update main…** shows exactly which settings would change in main, with a checkbox for each, before anything is saved. A 10 second **Undo** puts the previous main setup back.
- New **Accounts** list in the main window with every account you've used and its state: **Main account**, **In sync with main**, **Differs from main**, **Not synced** or **Never synced**. Each account has a **⋯** menu with **Sync to main**, **Make main**, **Restore original…** and **Backups…**.
- Restoring a backup or an account's original settings only affects that account. It then shows **Not synced** and keeps those settings across logins until you press **Sync to main**.
- **Backups…** on an account opens only that account's backups.
- The **What syncs** toggles now decide everything: what is applied, what counts as **Differs from main**, and what appears in **Update main…**.
- Sandbox mode can run next to the installed app.
- New data file `accounts.json` remembers each account's state.

## [1.1.0] - 2026-11-29

- Opening the app or reopening it from the tray checks for an update. Choose **Never ask again** in the update notice to switch to manual checks.
- A brand-new account now receives your saved client preferences (champ select, general, notifications, runes). 1.0.2 wrongly skipped them as a "different format". Only preferences that would downgrade an account are skipped.
- If League rejects one client preference category, edits to the other categories still sync back to the shared setup. A successful retry also resumes syncing edits to the affected category.

## [1.0.2] - 2026-11-27

- League detection prefers the running client and recognizes custom installation folders. Leftover folders from old installs are ignored.
- Sync skips client preferences the account already has. If a preference differs and the account uses a different format, the app explains why it skipped that preference.
- The profile picture retries if League wasn't ready the first time it was requested.

## [1.0.1] - 2026-11-26

- Switching League accounts cancels the previous account's sync and discards its queued settings changes.
- When a backup read fails, the app fills in that part of the original backup on the next successful read, before changing those settings.
- Restoring a backup uses all available rune page slots and restores saved tool pages and empty item sets. If an older backup's empty list is ambiguous, the app keeps the current list and explains why.
- Quickly changing a hotkey and changing it back now saves the final value for both shared and per-account settings.

## [1.0.0] - 2026-11-26

First release.

- Keeps one main setup and applies it to whichever account logs into the League client, after backing that account up.
- Syncs hotkeys, interface, game and camera settings, sound, rune pages, item sets, client preferences and graphics, with a toggle per group.
- Saves changes made in-game or in the client back into the main setup, so the next account gets them.
- Editor for every setting, with per-setting "don't sync" and per-account values.
- Backups filed under each account's Riot ID, including the account's original settings, which are never deleted.
- Always leaves one rune page slot free for Porofessor and never syncs Porofessor's pages.
- Shows who is logged in (Riot ID, level, profile icon).
- Installer or portable zip. Data lives next to the app.
- Checks GitHub for updates and updates itself.
