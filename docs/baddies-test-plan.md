# Stardew Baddies: end-to-end test plan

Written 2026-11-28. Nothing here has run yet: it's the plan. Part 1 reviews Mod Master's test API ([test-api.md](test-api.md))
as a base for these tests. Part 2 lists every Baddies feature and how its test runs.

**Status (2026-11-28):** A1-A3 fixed and G1-G5 built in test API version 2 (see [test-api.md](test-api.md)); G6 is a
design note there. A4 (moving Mod Master's `baddies-*` scenarios into Baddies) is Baddies' to do with G1 and G2.

## Part 1: test API review

**How it works.** A mod copies `Api/IModMasterTestApi.cs` and adds scenarios as coroutines over `IPlayTest` in
`GameLaunched`. They are filed as `<prefix>:<id>` (Baddies gets `baddies:`). A run starts from the mod (`Run`), the console
(`smm_selftest baddies:*`), the PC (`deploy\selftest.bat -Pack -Only baddies:*`), or the watcher after each build (the
`selftest` list in `deploy/mods.json`). Each check, metric and crash streams out live and lands in `report.json` (schema 2).
PC runs upload to the `selftest-results` release.

**What's good.** The design is solid. Mods own their tests and can use their own code (no tag coupling), and the
interface is add-only. Crashes are caught with stack traces, and metrics plus attached files fit balance work
(kill times, fight logs). Launched-only scenarios keep anything that changes the world off real saves.

**Bugs and rough edges**

| # | What | Effect | Fix |
|---|---|---|---|
| A1 | `Report.Result` is FAIL when every scenario was skipped (`Passed > 0` is required) | A console run of launched-only Baddies scenarios reports FAIL with 0 failures | PASS (or a new `SKIP`) when failed + crashed = 0 and everything skipped |
| A2 | A launched-only skip emits `END ... skip` without a `START` first | Listeners that pair START/END get confused | Emit START before the skip END |
| A3 | Selectors only know `*`, `prefix:*` and exact ids | Can't run one group such as `baddies:mine-*` or `baddies:*-kill` | Allow `*` anywhere in a pattern (glob) |
| A4 | Mod Master's own `baddies-floor10/-dodge/-hits/-kill` sit next to Baddies' future `baddies:*` | Two naming schemes for the same mod | Move them into Baddies (Part 2) once the fight tools are on the API; keep Mod Master generic |
| A5 | `selftest.ps1 -TimeoutMinutes` defaults to 6 | A full Baddies suite (19 bosses) takes about 60-90 min | The watcher uses `selftestMinutes`; split the suite into groups (needs A3) |

**Gaps that block Baddies' own tests** (add as new members, `ApiVersion` 2)

| # | Missing | Needed for | Proposal |
|---|---|---|---|
| G1 | The fight bot isn't on the API | Dodge, hits and kill tests in Baddies' own scenarios | `IFightBot Bot(Monster boss, string style, Func<IEnumerable<Point>>? danger = null)` with `Tick()`, `Doing`, `Swings`, `TicksInDanger`, `AttacksSeen`. Baddies passes its zone tiles straight in |
| G2 | Combat lab dials and fight records aren't on the API | Damage and health checks, kill-time metrics | `SetDials(bossHp, bossDmg, monsterHp, monsterDmg)`, `string FightJson(Monster boss)` (hits by attack, damage dealt, seconds) |
| G3 | No new day without saving | Respawn, recipe letter, world boss roll, weekly rules | `IEnumerable<object?> NewDay()`: runs DayEnding and DayStarted for every mod, moves the date, never saves (launched only) |
| G4 | No screenshot outside slow runs | HUD and danger-zone visual checks on every build | `object Screenshot(string caption)`: always saved to `files/` |
| G5 | No way for Claude to start a run from the cloud | "Run tests as needed" | The watcher picks up a request (a file on a `test-requests` branch, or a GitHub issue with a label), runs `selftest.ps1 -Publish -Only ... -TestArgs ...` while the game is closed, then posts the result. Claude dropped this piece so it wouldn't overlap with your API. It's yours to build, or say the word and Claude will |
| G6 | One game process means one player | Multiplayer | Later: a second instance as a LAN farmhand (see M1-M6). Manual until then |

None of these change existing members.

## Part 2: what to test, and how

**How each row runs**

- **Unit:** `dotnet test tests/StardewBaddies.Tests` in the cloud, no game needed. Already covers the fairness rule for
  every attack at every difficulty, loading every boss file, the brain, phases, loot and respawn rules.
- **MM:** a Mod Master scenario that exists today (`baddies-floor10`, `baddies-dodge`, `baddies-hits`, `baddies-kill`).
- **B:** a scenario in Baddies (`baddies:<id>`) through the API as it is now.
- **B+G#:** a Baddies scenario that needs API gap G#.
- **Manual:** a person on the PC or a Deck, with a short checklist.

Every in-game row is launched-only (a throwaway session, never saved), runs with `-Pack`, and uses `baddies_*` console
commands or Baddies' own code to set up. Numbers go out as metrics: kill time, damage taken per attack, hits to break a part.

### Shared boss checks (one generated scenario per boss)

Run once per boss: 12 mine bosses and 7 world bosses. Ids: `baddies:<boss>-<check>`. Parameters come from the boss
file, so a new boss gets tests for free.

| Check | What passes | Runs as |
|---|---|---|
| spawn | The setup command puts the boss there: tagged, asleep or idle, full health, boss bar shown | B |
| wake | It wakes within its wake range (mine) or on approach (world) | B |
| attacks | Within N minutes, every attack whose phase was reached is seen at least once | B+G1 |
| dodge | The Dodger takes no telegraphed hits at Relaxed, Normal and Souls (zones can be walked out of at walking speed) | B+G1 |
| hits | The Statue: each attack hits for file damage times the difficulty scale, the same every time; damage-0 attacks never hurt | B+G1,G2 |
| phases | Each phase starts within 5% of its `AtHealth`, with its roar/adds/pace; the act-only attacks start only in that act | B+G1 |
| stagger | Enough hits in a window stagger it; recovery bonus damage applies (`RecoveryDamageTaken`) | B+G2 |
| kill | The Average bot wins (metric: kill time); fight report says Defeated; drops roll per `Drops`; kill recorded | B+G1,G2 |
| no-soft-lock | No state lasts over 20 s; never stuck out of reach; an attack never runs on after death | B+G1 |
| leave | Leaving mid-fight resets it cleanly (no orphan zones, adds or marks); coming back the same day is sane | B |
| zones-art | A screenshot per attack beat (windup, hold, strike), checked by a person once and diffed later | B+G4, Manual |

Mudmaw's spawn, dodge, hits, kill and respawn checks already exist as MM rows. They move to Baddies with G1 and G2.

### Mine bosses (floors 10-120)

Setup: `baddies_floor <n>` (resets that floor's boss and warps there). Every row also gets the shared checks.

| Floor | Boss | Signature checks | Runs as |
|---|---|---|---|
| 10 | Mudmaw | Floor chest sealed until the kill, then freed; belly-flop tracks; mud-spit marks 3 tiles; roar and 3 slimelets at 50%; drops Mudmaw's Core and Elite Essence | MM now, then B |
| 20 | Rootmother | Burrow hides her (mound art, can't be hit while hidden); acid line | B+G1 |
| 30 | Sir Rustvow | Combo 1-2-3 strikes in order with the right zones; shield shove pushes; moth adds | B+G1 |
| 40 | Rimeback | Ice ring; belly-slide stops at walls and rocks; back-shake | B+G1 |
| 50 | Glasswing Matriarch | Wing shield: hits glance off (no damage) until it opens; dive-cross; dust cone; mothlings | B+G1,G2 |
| 60 | The Frozen Choir | Three members share one health bar; only the lead attacks; harmony beam fills a row (`Bar`) | B+G1 |
| 70 | Old Grindstone | Roll, bounce and roll-back paths; slam wave; pebbles | B+G1 |
| 80 | Cindershell | Fireball volley; shell spin; eruption tiles | B+G1 |
| 90 | The Ember Twins | Two lanes with a safe middle (`Gap`); swap teleports; mirror dash; shared health | B+G1 |
| 100 | Magma Wyrmling | Breath cone; flying shadow while airborne (can't be hit); tail sweep | B+G1 |
| 110 | Obsidian Warden | Pillars; gaze; arena shrink with a closing edge that always leaves room | B+G1 |
| 120 | The Deep Heart | Every echo plays its source boss's attack; pairs play back to back; pulse | B+G1 |

Plus, for the mine as a whole:

| Check | What passes | Runs as |
|---|---|---|
| floors-off | `MineBosses = false`: no boss, chest not sealed, on every boss floor | B |
| not-boss-floors | Floors 11-19 and so on never get a boss | B |
| skull-cavern | No mine boss in the Skull Cavern | B |
| elevator | Taking the elevator to a boss floor still seals the chest and spawns the boss | B |

### World bosses

Setup: `baddies_world <boss>` brings one out today and warps there; `baddies_world <boss> tomorrow` schedules it with
the letter. The unlock and day rules use G3 (NewDay).

| Boss | Where and when | Unlock | Signature checks | Runs as |
|---|---|---|---|---|
| Bartholomew | Cindersap Forest, leaves by 2 AM | Mine floor 40 | 3 acts (60%, 25%); a charge into a tree, stump or boulder sticks him 4 s; fruit or a Smelly Lure distracts once per act; a Snare holds 3 s once per act; antlers (8 hits each) and nest (6) break and drop shards and twigs; Gerald flies off once the nest breaks; Big Flop forced at 10%; Act 3 rests | B+G1,G2 |
| The Thing Beneath the Tide | Beach, from 6 PM | Floor 120 | Tide cycle announced 3 s ahead; stranded at low tide (sea star exposed); half damage at high tide except while open; tide-only attacks; grab ends after 3 friend hits, 6 presses or a timeout; gaze beam with rock shade (ZoneSkip); dive can't be hit; ink rings with gaps; Act 4 darkness and light circle; sea star on your head; a dropped fish gets grabbed; 4 tentacles reduce bursts | B+G1,G2 |
| The Many-Eyed Guest | Desert, from 6 PM | Skull Cavern floor 50 (level 170) | Stare freezes anyone facing it when the chime ends; the second of a double stare comes from behind; rays per open eye; pull with 3 safe rings; blink teleport; reflections pop when hit; 20% everything-looks then 4 s blink; a dropped gem gives heart eyes for 4 s | B+G1 |
| The Dam Foreman | Mountain lake | Floor 40 | Dam meter rises per apprentice stick; bonking drops the stick; a gnaw that crosses the dam smashes a section and he sulks; a full dam floods (high-ground safe circles) and resets; log walls block players and shield lanes from the log roll; dash ends dizzy unless the tail is broken; Act 3 coffee breaks; wood lures him | B+G1 |
| Old Mossfoot | Secret Woods | Floor 80 | Hides in a bush (quarter damage, footprints); a hit flushes him (open 2.5 s); a wrong bush pops a squirrel; shuffle in Act 2; berries or a lure bring him out; boulder regrows after 8 s; rock slide leaves one safe lane; fog in Acts 2-3; naps and the yawn; the big boulder blocks walking | B+G1 |
| Captain Calamity | Community center, town | Floor 100 | Fame meter fills from hits, flexes, finished speeches and cheering fans; bonking a fan costs fame; full fame empowers the next strike, then resets; breaking the cape costs fame; enough hits interrupt a monologue or ultimate; the sidekick cut-out; crisis hold at empty fame in Act 3; holding a trophy nearby gets a photo pose | B+G1 |
| Doctor Drizzle and the Weather Engine | Town square | Floor 100, rainy days only | Two health bars; Drizzle repairs the Engine if unhit; a Battery Pack distracts him; the Engine can't die while Drizzle stands; either down jumps to the last act; the dial cycles Rain, Storm, Wind and Sun every 15 s; Sun doubles Engine damage and dries puddles; chain lightning hits puddles; wind pushes players; his front shield | B+G1,G2 |

World boss rules:

| Check | What passes | Runs as |
|---|---|---|
| unlock | Before its unlock floor it never rolls; after, it can | B+G3 |
| roll-rate | Over 200 simulated evenings at each `WorldBossFrequency`, the rate matches (about 2 a season on Normal); never on festival days; never two at once | Unit (add) + B+G3 |
| letter | The evening roll sends Lewis's letter (text, `@` name); the boss shows up the next day | B+G3 |
| time-window | The Tide and the Guest appear only from 6 PM; Bartholomew leaves by 2 AM | B (set `Game1.timeOfDay`) |
| weather | Drizzle only on rainy days | B (set `Game1.isRaining`) |
| trail | Hoofprints, twigs and the nibbled bush lead to Bartholomew | B, Manual |
| save-clean | Removed before the save: after a night, no tagged monster, mark or zone is left | B+G3 |
| off | `WorldBosses = false`: no rolls, no letters, `baddies_world` still works for testing | B+G3 |

### Rewards and crafting (all 19 bosses)

| Check | What passes | Runs as |
|---|---|---|
| first-kill | The first kill teaches the trophy, weapon, boots and hat recipes; a later kill doesn't teach them again | B (`baddies_rewards`, kill) |
| letter | Marlon's letter lists them the next morning | B+G3 |
| old-saves | A save that beat Mudmaw before rewards existed gets them on the next day start | B+G3 |
| craft | Each recipe crafts with the trophy and its listed items; the result is the right item | B |
| icons | Every reward item, trophy and recipe has a sprite: production art or the placeholder, never the error icon | B (checks textures) + B+G4 |
| trophy | Every wall trophy places on a wall, including the Deep Heart's 3x3, and can be picked up again | B |
| weapons | Each weapon effect does what it says: Bogslosh mud slow (2.5 s), root-snare, third-hit, fifth-freeze, crit-frost, sound-ring, stagger-crush, block-reflect, twin-burst, special-breath, violet-mark, heart-echo, Trident ink ring, Oculus mark, Stormcaller bolt; bosses take the bonuses but ignore stuns, slows and pushes | B+G2 |
| armor | Boots and hats give their listed stats | B |
| kit | Hunter's kit items: Smelly Lure, Snare, Battery Pack work on the bosses that list them and do nothing elsewhere | B+G1 |

### Settings and difficulty

| Check | What passes | Runs as |
|---|---|---|
| difficulty | Relaxed, Normal and Souls scale health, damage and pace as `Scaling/Difficulty` says; the fairness rule holds at each | Unit + B+G1,G2 |
| live-change | Changing difficulty mid-fight doesn't break a live boss (it keeps its numbers); the next spawn uses the new ones | B |
| respawn | Daily: back the next day. Weekly: back on Monday. Never: gone for good. Never on the day it was beaten | MM now (Daily, faked date) + B+G3 |
| enabled | `Enabled = false`: no bosses, no sealed chests, no world rolls, vanilla mines | B |
| colorblind | `ColorBlindZones`: hatching is drawn on every zone | B+G4 |
| gmcm | Every config option shows in GMCM and saves | B |

### Elite mobs (milestone M3, when they exist)

| Check | What passes | Runs as |
|---|---|---|
| rates | Over N mine floors, elites appear at the depth-table rates | B |
| affixes | Each affix (Volatile, Bulwark, Brutal, Swift, Molten, Frost, later ones) does its effect and shows its tint and icon | B+G2 |
| banned-combos | Banned affix pairs never roll together | Unit |
| packs | Rares get names; champion packs spawn together with name bars | B |
| loot | Elites drop Elite Essence at their rate | B |
| dials | The Combat lab's monster health and damage dials cover elites | MM (`combat-lab`) |

### HUD and danger zones

| Check | What passes | Runs as |
|---|---|---|
| boss-bar | Name, health, stagger and meters (dam, fame, tide) match the boss's numbers each second | B |
| banner | The encounter banner shows once per fight | B |
| zones-sync | Drawn zone tiles equal the hit tiles (`ZoneTiles`) at every beat; the hold fill grows with the hold timer | B+G1 |
| marks | Mud, snare, lure, wall, bush, print, puddle and block marks appear, act and clear at the fight's end | B |
| screens | Screenshots of each boss's HUD at 100%, 50% and the last act, at 1280x800 (Deck) and 1920x1080 | B+G4, Manual once |
| zoom | Zones line up at 75%, 100% and 150% zoom and UI scale | B+G4 |

### Multiplayer and saves

| Check | What passes | Runs as |
|---|---|---|
| S1 save-safety | Save during or after a fight, reload: no custom classes in the save; a boss on its floor comes back as a plain vanilla monster with its tags, or is removed | B+G3 (a real save on a copy, not the user's) |
| S2 uninstall | Load a save with Baddies removed: no errors, no leftover items that break the game | Manual (PC) |
| S3 old-save | A save from before the latest change loads and gets missed rewards | B+G3 |
| M1 farmhand-view | A farmhand sees the same boss pose, zones and HUD as the host | Manual (host PC + a Deck), later G6 |
| M2 host-ai | Only the host runs the AI; a farmhand's hits count; damage reaches the farmhand | Manual, later G6 |
| M3 scaling | Health scales with players in the fight (`Scaling/` multiplayer) | Unit + Manual |
| M4 recipes | Recipe learning reaches farmhands (mod message) | Manual, later G6 |
| M5 slows | Slows and pulls reach farmhands (PlayerEffects messages) | Manual, later G6 |
| M6 leave | A farmhand leaving mid-fight doesn't break it | Manual |

### Steam Deck and controller

| Check | What passes | Runs as |
|---|---|---|
| D1 install | The Deck pack installs Baddies on launch (latest build from `test-latest`) | Manual (Deck debug report) |
| D2 controller | A fight is playable with the controller only: swing, move and tool selection; the lure, snare and battery work from the toolbar | B (`Press` with `mouse: false`) + Manual |
| D3 screen | HUD readable at 1280x800; no text off screen | B+G4 at 1280x800 + Manual |
| D4 performance | No hitches: frame time over a 2-minute Deep Heart and Tidebeast fight stays under 20 ms on the PC (metric); felt on the Deck | B (metric) + Manual |

## Suggested run groups

Once A3 (globs) is in, `deploy/mods.json` can run a quick group on every Baddies build and the long ones on request:

| Group | Selector | Time | When |
|---|---|---|---|
| smoke | `baddies:*-spawn,baddies:*-wake,baddies:mudmaw-*` | ~10 min | Every build |
| mine | `baddies:mine-*` | ~45 min | On request, or nightly |
| world | `baddies:world-*` | ~40 min | On request |
| rules | `baddies:rule-*` (respawn, unlock, letters, saves) | ~15 min | On request |

## Order to build this in

1. The API fixes A1-A3 and gaps G1-G4 in Mod Master (small, add-only).
2. Baddies adds the generated shared checks for every boss (one loop over the boss files), plus the signature checks for
   floor 10-40 and Bartholomew.
3. Rewards and settings rows; the rest of the signature checks.
4. A request trigger from the cloud (G5), so Claude can run a group on demand and read the result.
5. Multiplayer (G6) and the manual Deck checklist.
