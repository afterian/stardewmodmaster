# Play-tester and debug tools

Stardew can't run headless, so Mod Master carries its own play-tester (ported from Stardew Energistics):
scripted scenarios that play the mod like a player, through the real game and mod code. `dotnet test`
covers the game-independent logic; this covers the game side. It also has pack-wide debug tools for
finding out why a mod, or the whole pack, misbehaves on a PC or a Steam Deck.

**Other mods test themselves with it:** a mod adds its own scenarios through Mod Master's test API and runs them,
getting each check and error back live. See [test-api.md](test-api.md).

## Run the play-tester

**PC, one command:** double-click `deploy\selftest.bat`. It builds Mod Master, puts it in a separate Mods
folder (`%LOCALAPPDATA%\StardewModMaster\selftest\Mods`; your own Mods folder isn't touched), starts
Stardew with `SMM_SELFTEST=1`, loads your most recently played save, runs every scenario, writes the
report and quits **without saving**. Exit code 0 = all passed, 1 = something failed, 2 = couldn't run.

- `-Pack` adds every other mod of the pack from the `test-latest` release, so the run checks they all load
  and work together.
- `-Only pack,online` (another mod's own: `-Only meow:*`; a group: `-Only "baddies:mine-*"`), `-TestArgs "cats=3"`, `-Save <save folder>`, `-Slow` (screenshots in `selftest\shots`), `-Online` (check the connection even though the script, not Steam, starts the game), `-TimeoutMinutes 6`.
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
| creative | Creative mode off hides the catalogs; on shows one per mod and the base game; the base game catalog opens with everything at 0g and a diamond can be taken with no money |
| keep-items | (launched sessions only) Faint in the mines carrying items and 10,000g; after waking up everything and all the gold are still there |
| combat-lab | Monster and boss health dials scale max health (and the boss bar's); the damage dials scale a hit, 0% blocks it; a boss kill writes a fight report and a fight-log.csv line. Uses a real Mudmaw when Stardew Baddies is loaded, else a stand-in |
| boss-trials | (launched sessions only, `-Only boss-trials`) Stardew Baddies' testing ground: every boss walked through every act and mechanic in its real home. See below |
| baddies-floor10 | (Stardew Baddies, throwaway save) `baddies_floor10` takes you to mine floor 10 with Mudmaw tagged as a boss, the floor's chest locked |
| baddies-dodge | The fight bot (Dodger) fights Mudmaw at Relaxed, Normal and Souls: every attack's danger zone must be escapable by walking at your real speed, and the bot must win without being hit by a telegraphed attack |
| baddies-hits | The Statue bot takes every attack: each attack's damage matches the boss file times one shared difficulty scale, and the same attack always does the same damage |
| baddies-kill | The Average bot fights Mudmaw at real health with a Rusty Sword (logs the kill time; warns past 4 min): the second phase starts near half health with its roar and adds; the kill says Defeated, frees the chest, drops Mudmaw's core; it stays beaten the same day and is back the next day (BossRespawn Daily) |
| report | The debug report names the versions, how the game was started, online status, the pack and logged errors |
| test-api | The test API's version 2 members as another mod sees them: dials set and put back, a screenshot saved on a normal run, the fight bot's styles (an unknown one is an error); launched sessions: a new day moves the date, delivers tomorrow's mail, runs DayStarted once and writes no save |
| render-api | The render API (test API version 3) as another mod sees it: an offscreen render has the right pixels, bounds and colours and puts the game's render target, viewport and batch back (also when the draw code throws or ends the batch itself); a world render follows the viewport; a menu renders cropped, without the dimming or cursor, and isn't opened; whole-screen, UI-layer and 3-frame captures are the right size; pictures compare, save, load and match a baseline |

Every setting must have a scenario: `dotnet test` fails if a `ModConfig` setting has no `PlayTestCoverage` entry.

## Debug tools

- `debug-report.txt`: game and SMAPI versions, platform, whether Steam started the game, the command line and
  working folder, the online services status, the pack and every mod with versions, and the last errors and
  warnings in the SMAPI log. On a Deck: Desktop Mode > Dolphin > the game's `Mods/StardewModMaster` folder.
- Console: `smm_report`, `smm_mods`, `smm_online` (is co-op connected?), `smm_errors [all] [mod name]`,
  `smm_give <qualified id> [count]` (needs Debug tools).

## Play-tests on every build, results on GitHub

With `deploy\selftest.bat -Watcher on`, the PC build watcher queues a play-test for every new build: Mod Master's own
scenarios for a Mod Master commit, and for a pack mod whose `deploy/mods.json` entry has `"selftest": "<scenario ids>"`
(Stardew Baddies), those scenarios with the whole pack. Queued runs start one a minute, **only while the game is
closed**: open the game and they wait (`%LOCALAPPDATA%\StardewModMaster\selftest-pending-<mod>.json`), close it and
the next one runs within a minute. A newer build of the same mod replaces its waiting run.

Each run sets a `pc-selftest` tick or cross on the commit (in that mod's repo) and uploads its results to this repo's
[`selftest-results`](https://github.com/afterian/stardewmodmaster/releases/tag/selftest-results) release:
`<mod>-<commit>.txt` (the report) and `<mod>-<commit>.zip` (report.txt/.json, selftest-crash.txt, SMAPI-latest.txt,
fight-log.csv, screenshots), plus `<mod>-latest.*`. The newest 40 runs are kept.

Reading them from a cloud session: `gh api repos/afterian/stardewmodmaster/releases/tags/selftest-results --jq '.assets[]|.name+" "+.url'`,
then `gh api -H "Accept: application/octet-stream" <asset url> > report.txt`.

## Start a play-test from anywhere

Claude in a cloud session (or you, from GitHub on your phone) can ask the PC for a run: open an issue in this repo with
the label `play-test` whose text holds one JSON object.

```bash
gh api repos/afterian/stardewmodmaster/issues -f title="Play-test: Baddies mine bosses" -f 'labels[]=play-test' \
  -f body='{ "only": "baddies:mine-*", "args": "bosses=Mudmaw", "minutes": 45, "pack": true }'
```

- `only` (required): scenario ids and globs, as `-Only` (`baddies:*`, `baddies:mine-*`, `startup,pack`).
- `args`: run arguments, as `-TestArgs` (`name=value;scenario.name=value`, one line, no quotes).
- `minutes`: the time limit, 1 to 120 (default 30). `pack`: add the rest of the pack (default true).

Within a minute the watcher labels it `play-test-queued` and says so on the issue. The run waits in the same queue as the
build play-tests, so it starts **only while the game is closed** and only while watcher self-tests are on
(`deploy\selftest.bat -Watcher on`). When it's done, the watcher comments with the result line, the failed checks, and
links to `request-<issue>-<commit>.txt` and `.zip` on the `selftest-results` release, then closes the issue. A request
that doesn't parse gets a comment saying why and is closed. It never sets a tick on a commit.

Only issues opened by the repo's owner count, and a request only picks scenarios, arguments and a time limit for the
mods already in the pack: it never brings code to the PC. Read the answer with
`gh api repos/afterian/stardewmodmaster/issues/<n>/comments --jq '.[-1].body'`.

## Cutscene lab (preview an event script)

Write an event in a text file and watch it in the open game (any save, not during a play-test, festival or another
event). In the SMAPI console:

- `mm_cutscene StardewAlchemy/cutscenes/intro.txt` plays it. **Save the file and it plays again** from the top, so
  you can edit and watch. The path can be relative to the Mods folder, Mod Master's folder or the game folder.
- `mm_cutscene <file> 12 4` starts at command 12 (everything before runs at 16x) and plays at 4x (speeds 1, 2, 4).
- `mm_cutscene record <file>` plays it once and writes `<file>.flipbook.html` and `<file>.sheet.png` into
  `Mods/StardewModMaster/exports/cutscenes/`.
- `mm_cutscene stop` ends it.
- `mm_export_map BusStop` (or no name: where you are) writes `busstop.map.json` and `busstop.map.png` into
  `Mods/StardewModMaster/exports/maps/`.

The file holds one command per line (joined with `/`) or the usual single slash-separated line. Lines starting with
`#` are options or comments: `# location: BusStop` warps there first, `# answers: 2,~fur` answers questions (the
answers syntax is in [test-api.md](test-api.md#cutscenes-and-conversations)), `# offset: 0 0` moves the tile
numbers. Script errors show on the HUD as they happen. The event is never marked as seen. Mod Master's own example
is `Mods/StardewModMaster/assets/test-event.txt`.

**From anywhere:** the `cutscene` scenario (only when named, launched sessions only) plays a script and records a
flipbook into the run's files, so Claude in the cloud can preview a scene without anyone at the PC:

```bash
gh api repos/afterian/stardewmodmaster/issues -f title="Play-test: preview intro" -f 'labels[]=play-test' \
  -f body='{ "only": "cutscene", "args": "script=StardewAlchemy/cutscenes/intro.txt;answers=~fur", "minutes": 10, "pack": true }'
```

`script=` is relative to the Mods folder (a pack mod's folder, such as `StardewAlchemy/cutscenes/intro.txt`);
`location=` and `answers=` override the file's options. The answer on the issue links the run's zip, which holds the
flipbook.

**Exported maps:** the map JSON can be uploaded and committed, but the `.map.png` pictures are the game's own art
and the repos are public, so they stay in `Mods/StardewModMaster/exports/maps/` on the PC and are never uploaded or
committed (`exports/` is in `.gitignore`).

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
- **Boss to test:** arrows pick any Stardew Baddies boss: every mine boss by floor (10-120), then every world boss. The list comes
  from Baddies' boss files, so new bosses show up by themselves.
  Then the boss fights other mods add through the test API (version 5, `AddTestBoss`): Stardew Alchemy's Hollow Wolf
  ("Hollow Wolf (Stardew Alchemy)") takes you into its den practice fight (`alchemy_den`); nothing in the story changes.
- **Buttons:** Fight the chosen boss (heals you, resets it and takes you to its mine floor, or brings a world boss out today
  and takes you to it), Spawn the chosen boss next to me, Boss to half
  health (its second phase), Heal me, Spawn 3 slimes, Clear monsters here, Danger zone labels on/off, Show the last
  fight report. The boss buttons run Stardew Baddies' own console commands, so they need Baddies installed.
- **Console:** `smm_combat` (show), `smm_combat boss-hp 70`, `boss-dmg 50`, `hp 200`, `dmg 0`, `god`, `reset`;
  `smm_heal`, `smm_mine <level>`, `smm_spawn <kind> [count]` (slime, bat, bug, crab, golem, skeleton, brute, ...),
  `smm_clear`, `smm_monsters`, `smm_boss_health <percent>`, `smm_fight`. Baddies' own: `baddies_floor10`,
  `baddies_spawn mudmaw`, `baddies_boss hp <n>`, `baddies_zones`.

### Fight bot

`Testing/FightBot.cs` plays a boss fight like a person: it walks at the player's real speed with the game's collisions
and swings through the game's tool button. Styles: **Dodger** (walks out of every danger zone, swings only when the boss
is open), **Statue** (never moves: takes every hit), **Average** (late reactions, missed swings; for kill times).
It reads only Baddies' tags: `/ZoneTiles` (every tile the current attack hits), `/Beat` (windup, strike, recovery and
ms left) and `/State`.

Mod Master never references Baddies' code: it reads the tags Baddies puts on its monsters
(`afterian.StardewBaddies/Boss`, `/State`, `/Attack`, `/MaxHealth`, `/ZoneTiles`, `/Beat`) and calls its console commands. If Baddies renames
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

## End-to-end plan for Stardew Baddies

See [baddies-test-plan.md](baddies-test-plan.md): every feature, how each test runs, and what the test API still needs.

## Adding a scenario

Add it to `Scenarios.All` (`src/StardewModMaster/Testing/Scenarios.cs`) and its ID to
`PlayTestCoverage.ScenarioIds`, and list it under the features it covers. A scenario is a coroutine:
`yield return Wait.Ticks(n)` or `Wait.Until(...)` lets the game run between actions; `c.Check`, `c.Require`
and `c.Skip` record the outcome. `TestContext` has the helpers (place, break, hold, click a menu, visit a
location, let time pass).
