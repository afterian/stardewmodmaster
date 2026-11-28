# Stardew Mod Master - instructions for Claude

- **What:** afterian's Stardew Valley mod pack home. (1) The pack loader in `deploy/`: a PC watcher builds every mod in `deploy/mods.json` and publishes them to this repo's `test-latest` release; Steam Decks install them on launch. (2) The Mod Master SMAPI mod (C#, .NET 6, Stardew 1.6+): small tweaks with one settings menu.
- **User:** first-time modder. Claude writes and tests the code; give the user short, exact steps for anything they must do on the PC or Steam Decks.
- **Settings:** every `ModConfig` property needs a line in `SettingsCatalog.All`; both the built-in menu (`UI/SettingsMenu.cs`) and GMCM (`Integrations/ConfigMenu.cs`) are built from it.
- **Testing:** `dotnet test tests/StardewModMaster.Tests` runs without the game. The mod itself can only be built on the PC; each commit on `main` gets a `pc-build` tick or cross from the watcher (read it with `gh api repos/afterian/stardewmodmaster/commits/<sha>/status`). In-game: `deploy\selftest.bat` (add `-Pack` for the whole pack).
- **Play tests:** every setting ships with an in-game play-test scenario (`Testing/Scenarios.cs`) and a `PlayTestCoverage` entry; see `docs/testing.md`. Debug a Deck problem with the settings menu's Debug tools (debug-report.txt) before guessing.
- **Play-test results:** with watcher self-tests on, every Mod Master build and every pack mod with a `selftest` list in `deploy/mods.json` is play-tested on the PC (while the game is closed); read the report from the `selftest-results` release (docs/testing.md) instead of asking the user.
- **Deploy scripts:** Windows PowerShell 5.1 on the PC; bash + python3 on the Deck (SteamOS, no extra packages). The Deck launcher updates itself from `main`, so a broken `launch.sh` reaches every Deck: keep it `bash -n` clean (CI checks).
- **History:** the loader was moved here from afterian/stardewenergistics on 2026-11-28. Don't change that repo from here.
