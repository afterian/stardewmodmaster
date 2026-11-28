# Play-tester and debug tools

Stardew can't run headless, so Mod Master carries its own play-tester (ported from Stardew Energistics):
scripted scenarios that play the mod like a player, through the real game and mod code. `dotnet test`
covers the game-independent logic; this covers the game side. It also has pack-wide debug tools for
finding out why a mod, or the whole pack, misbehaves on a PC or a Steam Deck.

## Run the play-tester

**PC, one command:** double-click `deploy\selftest.bat`. It builds Mod Master, puts it in a separate Mods
folder (`%LOCALAPPDATA%\StardewModMaster\selftest\Mods`; your own Mods folder isn't touched), starts
Stardew with `SMM_SELFTEST=1`, loads your most recently played save, runs every scenario, writes the
report and quits **without saving**. Exit code 0 = all passed, 1 = something failed, 2 = couldn't run.

- `-Pack` adds every other mod of the pack from the `test-latest` release, so the run checks they all load
  and work together.
- `-Only pack,online`, `-Save <save folder>`, `-Slow` (screenshots in `selftest\shots`), `-Online` (check the connection even though the script, not Steam, starts the game), `-TimeoutMinutes 6`.
- `-Watcher on` makes the PC build watcher play-test each new build (a `pc-selftest` tick or cross on GitHub).

**In a game you're playing (PC or Deck):** turn on **Debug tools** in the Mod Master settings (F8 or both
thumbsticks). Its buttons:

- **Check the mod pack now:** runs `startup`, `pack` and `online` and shows the result.
- **Write a debug report:** writes `Mods/StardewModMaster/debug-report.txt` (see below).
- **Run the full play-test:** every scenario, in a scratch room; your backpack and position are put back.

Or type `smm_selftest` (or `smm_selftest list`, `smm_selftest pack speed`) in the SMAPI console.
Scenarios that change the whole farm (`morning-farm`) only run in a session launched by the script.

## Scenarios

| ID | What it checks |
|---|---|
| coverage | Every scenario on the coverage list (`PlayTestCoverage`) exists, and every one here is on it |
| startup | config.json loads and is in range; the menu key parses; every setting has a menu line |
| pack | Every mod in the Mods folder loaded; no pack mod logged an error |
| online | The native online libraries (Galaxy, Steam) are in the game folder and load, with the system's reason if not; and when Steam started the game (or `-Online`), the online services connect as the Co-op screen needs |
| settings-menu | The menu opens and shows every setting; a toggle click flips and saves; arrows change and stop at the limit; Debug buttons appear; reset restores defaults |
| speed | The speed buff turns on, follows a change, and comes off |
| morning | In a scratch room: a chicken gets petted, a worn fence repaired, a dry crop watered; with the tweaks off nothing changes |
| morning-farm | On the real farm (launched sessions only, never saved): every animal petted, every pet bowl full, every fence whole |
| krobus-shop | Krobus's shop sells the Auto-Petter for 200,000g, buying one works, and turning the setting off takes it out |
| skull-elevator | (launched sessions only) Walking into the Skull Cavern opens the elevator with stops down to 1000; pressing 1000 rides there; with the setting off nothing opens |
| combat-lab | Monster and boss health dials scale max health (and the boss bar's); the damage dials scale a hit, 0% blocks it; a boss kill writes a fight report and a fight-log.csv line. Uses a real Mudmaw when Stardew Baddies is loaded, else a stand-in |
| boss-trials | (launched sessions only, `-Only boss-trials`) Stardew Baddies' testing ground: every boss walked through every act and mechanic in its real home. See below |
| report | The debug report names the versions, how the game was started, online status, the pack and logged errors |

Every setting must have a scenario: `dotnet test` fails if a `ModConfig` setting has no `PlayTestCoverage` entry.

## Debug tools

- `debug-report.txt`: game and SMAPI versions, platform, whether Steam started the game, the command line and
  working folder, the online services status, the pack and every mod with versions, and the last errors and
  warnings in the SMAPI log. On a Deck: Desktop Mode > Dolphin > the game's `Mods/StardewModMaster` folder.
- Console: `smm_report`, `smm_mods`, `smm_online` (is co-op connected?), `smm_errors [all] [mod name]`,
  `smm_give <qualified id> [count]` (needs Debug tools).

## Combat lab (tuning Stardew Baddies)

Turn on **Debug tools** (F8 or both thumbsticks): the settings menu then shows a **Combat lab** section. Everything
in it only works while Debug tools is on, so turning Debug tools off puts every monster back to normal.

- **Dials** (arrows move 10% a click): *Boss health*, *Boss damage to you*, *Monster health*, *Monster damage to you*.
  Bosses are the monsters Stardew Baddies tags as bosses; "monsters" is everything else (vanilla, elites, a boss's
  adds). Health dials apply to live monsters straight away and keep their health fraction. Damage at 0% means no damage,
  but the hit still counts in the fight report.
- **Show monster health:** health numbers over every monster; over a boss also its state, attack and stagger.
- **Fight reports:** when a boss dies (or you leave or faint) you get a summary on screen and in the SMAPI console, and a
  line in `Mods/StardewModMaster/fight-log.csv`: time, damage dealt (per hit, per second), every hit taken by attack,
  the difficulty and dials, and which numbers to write in the boss file to make your dials the default, e.g.
  `in assets/bosses/mudmaw.json: Health 225 -> 158; belly-flop Damage 20 -> 10`.
- **Buttons:** Fight the floor 10 boss (heals you, resets Mudmaw, warps there), Spawn a boss next to me, Boss to half
  health (its second phase), Heal me, Spawn 3 slimes, Clear monsters here, Danger zone labels on/off, Show the last
  fight report. The boss buttons run Stardew Baddies' own console commands, so they need Baddies installed.
- **Console:** `smm_combat` (show), `smm_combat boss-hp 70`, `boss-dmg 50`, `hp 200`, `dmg 0`, `god`, `reset`;
  `smm_heal`, `smm_mine <level>`, `smm_spawn <kind> [count]` (slime, bat, bug, crab, golem, skeleton, brute, ...),
  `smm_clear`, `smm_monsters`, `smm_boss_health <percent>`, `smm_fight`. Baddies' own: `baddies_floor10`,
  `baddies_spawn mudmaw`, `baddies_boss hp <n>`, `baddies_zones`.

Mod Master never references Baddies' code: it reads the tags Baddies puts on its monsters
(`afterian.StardewBaddies/Boss`, `/State`, `/Attack`, `/MaxHealth`) and calls its console commands. If Baddies renames
those, update `Testing/CombatLab.cs`.

## Boss trials (Stardew Baddies' testing ground)

`deploy\selftest.bat -Pack -Only boss-trials` plays every boss Stardew Baddies has, at Normal difficulty (where the
boss file's numbers are the real ones), in its real home: a mine boss on its floor, a world boss on its day's spot.
`-Boss Mudmaw,Guest` plays only those; `-AddMods C:\path\StardewBaddies.zip` uses that build of Baddies instead of the
pack's. It takes a while (the default timeout is 90 minutes for this run). One line per trial goes to
`boss-trials.txt` beside the report: `PASS`, `FAIL` (with the checks that passed out of all), or `----` (nothing to check).

Baddies gives Mod Master its test hooks through its mod API (`IStardewBaddiesApi`; Mod Master's copy is
`Testing/BaddiesApi.cs`): force an attack, freeze or calm the boss, pause its tide, and read its state, beat, zone
tiles, parts, poise and an event log ("attack-start:belly-flop", "strike:...", "phase:1", "grab" ...). The plan is built
from each boss's data (`BossTrialPlan` in `StardewModMaster.Core/BossTrials.cs`, checked by `dotnet test` against
copies of the boss files in `tests/StardewModMaster.Tests/Fixtures`), so a new boss gets trials with no new test code.
For every boss:

- **Wake:** asleep and harmless far away, wakes when you come close, can't be hurt while it gets up, then hurts to touch.
- **Each act:** the roar (it can't be hurt, its message, its adds), which attacks it can pick (act, parts, tide).
- **Each attack**, the first act it comes in: it hits a player in its locked zone (damage, push, slow, mud patches,
  adds, a charge down its lane, a grab, a pull, a stare that freezes you) and misses one who stepped out, stood on a
  safe tile (glowing ring, rock's shadow) or looked away; shields and dives can't be hurt; blinks, teleports and
  reflections; its opening after the strike takes the file's bonus damage; rests after an attack.
- **Mechanics:** stagger, a charge into a tree (world bosses), lures (fruit, a Smelly Lure, or the boss's own bait),
  snares, rests every few attacks, the tide (warning, stranded, damage at high and low tide), parts breaking only while
  exposed (flinch, drop), weaker or missing attacks and fewer rays without them, the finisher at its health, once.
- **Death:** its drops, the kill record, its reward recipes, the fight report, and a mine floor's chest.

Refresh the fixtures when bosses change: copy `stardewbaddies/src/StardewBaddies/assets/bosses/*.json` into
`tests/StardewModMaster.Tests/Fixtures/`.

## When something fails

- Every step is logged (`[self-test]` lines in the SMAPI log), and a failed check records the step and the
  player and menu state.
- A scenario that stops writes `selftest-crash.txt` beside the report: scenario, last step, state, the
  exception with its stack trace, and the last 60 play-tester log lines. The PC script prints it.
- Report: `%LOCALAPPDATA%\StardewModMaster\selftest\report.txt` (and `.json`) plus `SMAPI-latest.txt`.
  Console runs: `selftest-report.txt` in the mod folder. The last line is `SMM-SELFTEST RESULT: PASS|FAIL (...)`.

## Adding a scenario

Add it to `Scenarios.All` (`src/StardewModMaster/Testing/Scenarios.cs`) and its ID to
`PlayTestCoverage.ScenarioIds`, and list it under the features it covers. A scenario is a coroutine:
`yield return Wait.Ticks(n)` or `Wait.Until(...)` lets the game run between actions; `c.Check`, `c.Require`
and `c.Skip` record the outcome. `TestContext` has the helpers (place, break, hold, click a menu, visit a
location, let time pass).
