# LoL Config Sync

**Every League of Legends account, same settings.** If you switch accounts a lot, LoL Config Sync keeps your hotkeys, interface, camera, sound, rune pages and more identical on all of them, automatically.

[![CI](https://github.com/dexterpena/lol-config-sync/actions/workflows/ci.yml/badge.svg)](https://github.com/dexterpena/lol-config-sync/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/dexterpena/lol-config-sync)](https://github.com/dexterpena/lol-config-sync/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

![Main window](docs/images/main-window.png)

## Why

Riot stores your settings online, per account. Log into a different account and you get that account's keybinds, HUD scale and camera, not yours. Making `PersistedSettings.json` read-only, the usual workaround, stops League from saving anything at all.

LoL Config Sync works with the client instead of against it. You pick one **main account**. Its settings are your **main setup**, and the app applies that setup to whichever account you log into, so every account matches.

## Features

- **Automatic sync:** log into any account and your setup is applied once you're out of a game. A notification confirms it.
- **A main account you control:** the main account stays main until you change it. Changes you make on your main account are saved to the main setup, so your other accounts get them too.
- **Other accounts don't change main:** if you change a setting on another account, main stays as it is. The account shows **Differs from main**, and you decide whether to use **Update main…**, which lists exactly what would change before anything is saved. You get a short **Undo** afterwards.
- **See every account at a glance:** the Accounts list shows each account you've used and whether it's the main account, in sync, differs, not synced or not synced yet.
- **Everything that matters:** hotkeys, interface, game and camera settings, sound, rune pages, item sets, client preferences (window size, music, chat filter, champ select, party, notifications), voice chat, color filters and graphics.
- **You choose what syncs:** a toggle per group, plus "don't sync" on any single setting.
- **Per-account values:** give one account its own value for any setting (say, different keybinds on a smurf). It's applied on top of the main setup.
- **Porofessor-friendly:** one rune page slot always stays free for Porofessor, and its pages never spread to your other accounts.
- **Backups first:** before changing an account, the app backs it up under its Riot ID. Each account's original settings are kept forever, and you can restore with one click. Restoring never touches main.
- **Shows who's logged in:** Riot ID, level and profile icon.
- **Updates itself** from GitHub releases.
- **Installer or portable:** the data lives next to the app.

## Download

Get the latest version from **[Releases](https://github.com/dexterpena/lol-config-sync/releases/latest)**. Neither download needs .NET installed.

| Download | What it does |
|----------|--------------|
| `LolConfigSync-Setup-x.y.z.exe` (recommended) | Installs for your Windows user (no admin prompt) to `%LOCALAPPDATA%\Programs\LoL Config Sync`, adds a Start menu shortcut, and appears in Installed apps for uninstalling. |
| `LolConfigSync-x.y.z-portable.zip` | Extract it anywhere (a games folder, a USB stick). Run `LolConfigSync.exe` inside the `LoL Config Sync` folder. Its data stays in that folder. |

Windows may show a SmartScreen warning the first time because the app isn't code-signed. Choose **More info**, then **Run anyway**.

## How to use it

1. Open LoL Config Sync and League of Legends in either order. Log into the account whose settings you like best.
2. When asked, choose **Use as main**. That account becomes your main account, and its settings become your main setup.
3. That's it. Log into your other accounts and they get the same setup. The app lives in the tray. Closing the window keeps it running, and you quit from the tray icon.

### Main account and sync states

The **Accounts** list on the left of the main window shows every account you've used: main first, then the one you're logged into, then the rest by most recently used. It scrolls on its own, and with 8 or more accounts a search box filters it by Riot ID. Each account has a label:

| Label | What it means |
|-------|---------------|
| ★ Main account | This account's settings are the main setup. Changes you make on it are saved to main. |
| ✓ In sync with main | The account has your main setup. |
| ● Differs from main | You changed something on this account. Main wasn't touched. The next time you log into it, your main setup is applied again, so use **Update main…** first to keep those changes. The account's own values stay in its backups. |
| ⊘ Not synced | The account keeps its own settings, for example after you restored a backup. It stays that way until you choose **Sync to main**. |
| ○ Never synced | The app has seen this account but hasn't applied your main setup to it yet. Your main setup is applied the first time you log into it. |

Only **Not synced** accounts are skipped when you log in. Every other account gets your main setup.

Each account has a **⋯** menu with **Sync to main**, **Make main**, **Restore original…** and **Backups…**. Actions that need the account logged in are greyed out until you log into it.

- **Update main…** shows when you're logged into a different account that differs from main. It opens a list of exactly which settings would change in main, each with a checkbox. Untick anything you don't want, then confirm. For about 10 seconds afterwards you can press **Undo**.

  <img src="docs/images/review-changes.png" alt="Review changes dialog" width="520">

- **Revert to main** puts your main setup back on the account, discarding what you changed there.
- **Make main** switches your main account to the one you're logged into, after asking you to confirm. The old main account becomes **Not synced**.
- The **What syncs** toggles apply everywhere. A group that's switched off isn't synced, doesn't count toward **Differs from main** and doesn't appear in **Update main…**.

### What syncs

Use the toggles in the main window to choose:

| Toggle | Covers |
|--------|--------|
| Hotkeys | Primary and secondary bindings for abilities, summoner spells, trinkets and items, including normal, quick, indicator and self-cast. Also covers movement and attack commands, WASD, camera and ally selection, pings, push-to-talk, emotes, shop, scoreboard, replay and TFT shortcuts. Practice Tool bindings cover gold, levels, cooldowns, teleport, dummies, jungle spawns, timers and game speed. Champion overrides can inherit a global binding or keep a separate value. |
| Interface | HUD, minimap, chat, shop, death recap and Practice Tool panel scale. Includes minimap position, timers and opacity, health bars and names, combat text, chat channels and timestamps, cooldown display, replay overlays, color palette, brightness, contrast, gamma and color level. |
| Game | Mouse speed, cursor size and locator, camera offset, zoom, screen shake and respawn behavior, automatic attacks, attack-move targeting, champion-only targeting, spell range clamping and turret range indicators. |
| Sound | In-game master, music, ambience, effects, announcer, pings, notifications and voice levels and mutes. Also covers saved voice input mode, sensitivity, volume, auto-join, mute on connect and voice indicators. |
| Rune pages | Names, primary and secondary paths, selected runes and stat shards from editable pages. Pages fit into the target account's available slots after the configured reservation for tools such as Porofessor. |
| Item sets | Custom sets returned by League's item-set service, including titles, item blocks and order, items and counts, champion and map assignments, and preferred inventory slots when present. |
| Client settings | Window size, low-spec mode, motion effects, ability previews and closing the client during a game. Client audio includes master, music and effects levels, ambience, champion-select music and pick/ban voices. Voice controls include party/team auto-join, push-to-talk keys, mic level, automatic sensitivity and noise suppression. Also includes chat filtering and alerts, friend grouping and sorting, collection sort and filters, content language, notifications, champion favorites and spell choices, party roles and quick-play loadouts. |
| Graphics | Game resolution and window mode, frame-rate cap, V-Sync, anti-aliasing, shadows, character models, environments and effects. These values are stored on this PC. |

Gameplay hotkeys take priority. If either key for a TFT or spectator command overlaps a gameplay key, the app skips that command. League may clear its binding when the gameplay key is restored. Choose a separate key for that command in **Edit settings** to sync it.

League stores microphone device selection and replay/highlight folder locations on the installation. Account identity, contacts, conversation history and block lists belong to each account. Practice Tool commands such as resetting cooldowns and spawning dummies last for the current match.

See the [field-by-field list from the client and Practice Tool](docs/settings-coverage.md).

### Editing settings

**Edit setup** shows every setting with friendly names, grouped like the in-game Settings menu.

- Change any value, or untick **Sync** to let a setting stay different on each account.
- Switch **Editing** to a specific account to give it **its own values**. They're applied on top of the main setup whenever you log into that account. Changing one of those settings in-game on that account updates that account's value, not the main setup.
- Edit the main setup directly here whenever you like. In-game changes on a secondary account don't flow into it. Use **Update main…** for that.

| Main setup | One account's own values |
|---|---|
| ![Editor](docs/images/editor.png) | ![Per-account editor](docs/images/editor-per-account.png) |

### Backups

Before the app changes anything on an account, it saves that account's current settings in `data\backups\<Riot ID>\`. If the backup can't be saved, nothing is changed. Each account keeps its **original settings** (from before its first sync) forever, plus its 10 most recent backups. Restore one from **Backups** while logged into that account. Pick **Backups…** from an account's **⋯** menu to see only that account's backups.

Restoring replaces that account's settings only. Your main setup stays the same, and the account shows **Not synced** and keeps the restored settings until you press **Sync to main**. You can't restore the main account, because its changes are saved to main. Make another account main first.

<img src="docs/images/backups.png" alt="Backups window" width="420">

### Porofessor

One rune page slot on every account is always left empty so Porofessor can create its page in champ select. Pages named `Porofessor: …` (anything starting with `Porofessor` or `Poro`) are never synced. If one is in the free slot when a sync needs to rewrite your pages, it's cleared, and Porofessor makes a new one next champ select. Both are adjustable in `settings.json` (`ReservedRunePageSlots`, `ToolRunePagePrefixes`).

### Updates

Opening the app, including from the tray, checks for a new version. When one is available, choose **Update now** to review the release notes and install it. Choose **Never ask again** to switch to manual updates. You can always use **Check for updates** at the bottom of the window. Updating keeps your setup, settings and backups.

## Where your data lives

In a `data` folder next to `LolConfigSync.exe`, so moving or copying the app folder takes your setup with it. If the app is somewhere Windows won't let it write (like `Program Files`), it uses `%APPDATA%\LolConfigSync` instead. **Open data folder** at the bottom of the main window takes you there.

| File | What it is |
|------|------------|
| `main-setup.json` | Your main setup (previous version in `main-setup.prev.json`) |
| `settings.json` | Toggles, "don't sync" settings, which account is main, Porofessor options, update preference |
| `accounts.json` | Every account the app has seen, and whether it's in sync, differs or not synced |
| `account-settings.json` | Per-account values |
| `backups\<Riot ID>\` | Backups (`original.json` is never deleted) |
| `log.txt` | Log, useful when reporting a bug |

## FAQ

**Why does the app say "Waiting for League" when the client is open?**

Make sure League of Legends itself is open and signed in. The Riot launcher alone does not load your League settings. The app checks again every two seconds. If it still cannot connect, click **Choose League folder** and select the folder containing `LeagueClient.exe`. You can do this without restarting either app. If that does not help, use **Open data folder** and check `log.txt` for connection errors. Never share League's `lockfile`, which contains a local password.

**Can I get banned for this?**
The app uses the League client's local interface and configuration files. It also reads the default hotkey table from your installed patch. That said, this is an unofficial tool, so use it at your own risk.

**I made `PersistedSettings.json` read-only before. Do I need to undo that?**
No. The app turns the read-only flag off (keeping a copy) so League can save your settings again.

**Does it work if I play on more than one PC?**
Each PC keeps its own main setup. Copy the `data` folder to share it.

**How do I uninstall?**
Use Windows' Installed apps. It asks whether to keep your saved setup. For the portable version, quit from the tray (untick **Start with Windows** first), then delete the folder.

## Building from source

Requires Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet test                                                   # unit tests
dotnet run --project src/LolConfigSync.App                    # run the app
powershell -ExecutionPolicy Bypass -File build\package.ps1    # installer + portable zip in .\dist (needs Inno Setup 6)
```

- [CONTRIBUTING.md](CONTRIBUTING.md): development setup, including **sandbox mode** for working on the UI without touching your League settings.
- [docs/architecture.md](docs/architecture.md): how it works inside.
- [docs/releasing.md](docs/releasing.md): how releases and updates are published.

## License

[MIT](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

LoL Config Sync isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games, and all associated properties are trademarks or registered trademarks of Riot Games, Inc.
