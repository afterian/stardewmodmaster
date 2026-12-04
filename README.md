# Stardew Mod Master

**[Steam Deck installer](https://github.com/afterian/stardewmodmaster/releases/download/player-setup/Install-Stardew-ModMaster.desktop)**: on the Deck in Desktop Mode, open this link (it downloads straight away, no sign-in), then double-click the file in Downloads. **Windows PC player:** [Install-Stardew-ModMaster.bat](https://github.com/afterian/stardewmodmaster/releases/download/player-setup/Install-Stardew-ModMaster.bat), steps in [docs/player-install.md](docs/player-install.md). Full steps: [Steam Deck setup](docs/steam-deck-setup.md).

**Friend joining from a Windows PC (just playing, no building):** [docs/player-install.md](docs/player-install.md).

Two things in one repo:

1. **The mod pack loader.** Your PC builds every mod in [`deploy/mods.json`](deploy/mods.json) when it gets a new commit and publishes them to this repo's `test-latest` release. Each Steam Deck installs the newest build of every mod each time Stardew starts. See [deploy/README.md](deploy/README.md).
2. **The Mod Master mod.** Small quality-of-life tweaks, all switchable in one in-game settings menu.

## Tweaks

| Setting | Default | What it does |
|---|---|---|
| Speed bonus | 1 | Extra walking and running speed (0 = off, 1 is about a coffee, up to 5). |
| Keep items when you faint | On | Fainting doesn't cost items or gold; whatever the game takes is given back when you wake up. |
| Skull Cavern elevator | On | Going into the Skull Cavern opens an elevator like the Mines one: a stop every 5 levels up to 100, then every 50 (1000+ levels, in pages). |
| Auto-Petter at Krobus | On | Krobus sells the Auto-Petter in the sewers for 200,000g. |
| Creative mode | Off | Shows a free catalog in the Mod Master menu for every mod that adds items, plus the base game. |
| Pet animals each morning | Off | Pets every farm animal nobody has petted yet, like an Auto-Petter everywhere. |
| Fill pet bowls each morning | Off | Fills every pet water bowl. |
| Fences never break | Off | Repairs every fence and gate to full health each morning. |
| Water crops each morning | Off | Waters every tilled tile that has a crop, in every location and garden pot. |
| Show mod pack on load | On | Shows how many pack mods are loaded when a save loads. |

Farm tweaks only run on the host in multiplayer; the changes sync to everyone.

## Settings menu

- **Built-in menu:** press **F8**, or click both thumbsticks on a controller or Steam Deck (works on the title screen too, or type `modmaster` in the SMAPI console). Changes save immediately. It also lists the installed mods of the pack with their build numbers.
- **Generic Mod Config Menu**, if installed, shows the same settings, plus the settings of every other mod that registers with it.

Settings live in `Mods/StardewModMaster/config.json`; the Deck launcher keeps it across updates.

## Play-tester and debug tools

Mod Master carries the in-game play-tester (moved over from Stardew Energistics) and pack-wide debug tools: a pack check, Steam online (co-op) check and a debug report, from the settings menu's **Debug tools** or the SMAPI console. See [docs/testing.md](docs/testing.md). Debug tools also opens the **Combat lab** for tuning combat mods like Stardew Baddies: boss and monster health and damage dials, health numbers over monsters, fight reports and quick boss buttons.

## Adding a tweak

1. Add a property to `src/StardewModMaster.Core/ModConfig.cs`.
2. Add one line for it to `SettingsCatalog.All` in `src/StardewModMaster.Core/SettingsCatalog.cs`. Both menus pick it up from there; `dotnet test` fails if a config property has no line.
3. Write the tweak in `src/StardewModMaster/Tweaks/` and register it in `ModEntry`.
4. Give it a play-test: a scenario in `Testing/Scenarios.cs` and a `setting:` line in `PlayTestCoverage` (`dotnet test` fails without one).

## Layout

- `src/StardewModMaster` - the SMAPI mod (needs the game to build; the PC watcher builds it).
- `src/StardewModMaster.Core` - config and settings catalogue, no game references.
- `tests/StardewModMaster.Tests` - xUnit tests for Core and the deploy files (run in GitHub Actions).
- `deploy/` - PC watcher, pack loader, self-test and Steam Deck installer.
