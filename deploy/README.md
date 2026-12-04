# Test deploys to the Steam Decks

**Step-by-step setup guide: [docs/steam-deck-setup.md](../docs/steam-deck-setup.md).**

```
new commit on main -> PC watcher builds it -> GitHub release "test-latest" -> Deck: start the game
```

The PC only reaches out to GitHub (it checks every minute). Nothing on GitHub can trigger it. No admin rights, no service, no GitHub Actions runner.

| File | What it does |
|---|---|
| `setup-pc.bat` -> `pc/setup-pc.ps1` | One-time PC setup: installs Git/.NET 8/GitHub CLI via winget, signs in to GitHub, finds the game, makes the hidden watcher task (runs at Windows sign-in), publishes the first build. Re-runnable. |
| `pc/watch.ps1` | The watcher. Keeps its own copy of the repo in `%LOCALAPPDATA%\StardewModMaster\build`, builds each new `main` commit once. Log: `%LOCALAPPDATA%\StardewModMaster\watcher.log`. |
| `pc/build-and-publish.ps1`, `pc/common.ps1` | Builds (version `x.y.z-build.N`, N = commit count), uploads the zip without a gap, keeps raw logs local, and sets a `pc-build` tick or cross on the commit. |
| `selftest.bat` -> `pc/selftest.ps1` | In-game play-tester in one go: builds Mod Master, starts Stardew with it in a separate Mods folder, loads the latest save without saving, runs every scenario, quits and prints the report ([docs/testing.md](../docs/testing.md)). `-Pack` adds every other mod from `test-latest` and checks they all load together. `-Watcher on` makes the watcher self-test each build (`pc-selftest` status on GitHub; full report stays local). |
| `mods.json`, `pc/build-others.ps1` | The pack loader: the other mods the watcher builds each minute (one build copy each, `%LOCALAPPDATA%\StardewModMaster\build-<name>`) and publishes to this repo's `test-latest` as `<name>-test.mod` (a zip). A failure in one mod is logged and skipped. The watcher restarts itself when `watch.ps1` changes. |
| `publish-test.bat` | Build whatever is in the project folder now (any branch) and send it to the Decks. |
| `deck/Install-Stardew-ModMaster.desktop` | Double-click installer for the Deck (public repo). Downloads and runs `install.sh`. Players download it from the `player-setup` release (kept current by `.github/workflows/player-setup.yml`), a plain link that needs no sign-in. |
| `deck/install.sh` | One-time Deck setup with no typing: checks GitHub access (asks for the token in a popup if the repo is private), installs or updates SMAPI, installs the launcher, and sets Stardew's Launch Options. It closes and reopens Steam to do that, and backs up `localconfig.vdf`. Re-runnable. |
| `deck/set_launch_options.py` | Edits Steam's `localconfig.vdf` to set app 413150's LaunchOptions (Steam must be closed). |
| `deck/launch.sh` | Steam launch option `~/stardew-modmaster/launch.sh %command%`. Updates itself first, then installs every newer mod zip on the release into its own Mods folder (keeps each `config.json`), then starts the game through SMAPI. Offline-safe. Log: `~/stardew-modmaster/update.log`. |
| `windows/Install-Stardew-ModMaster.bat` | Double-click setup for a friend playing on a Windows PC ([docs/player-install.md](../docs/player-install.md)). Downloads and runs `windows/install.ps1`. Also on the `player-setup` release. Stored with CRLF line endings (`.gitattributes`). |
| `windows/install.ps1` | One-time Windows player setup: finds the game, installs SMAPI if missing, installs the launcher in `%LOCALAPPDATA%\StardewModMaster-player`, installs the pack, sets Stardew's Launch Options (closes and reopens Steam). Re-runnable. |
| `windows/launch.ps1`, `windows/set-launch-options.ps1` | The Windows twins of `deck/launch.sh` and `deck/set_launch_options.py`. Launch Options `"...\launch.bat" %command%`: updates itself and every pack mod, then starts the game through SMAPI. Log: `%LOCALAPPDATA%\StardewModMaster-player\update.log`. Tested on Windows PowerShell 5.1 in CI (`tests/windows/test-player.ps1`). |

Secrets: the PC uses the GitHub CLI's sign-in. The Deck token, needed only while the repo is private, lives only in `~/stardew-modmaster/config` on each Deck.
