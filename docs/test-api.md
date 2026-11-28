# Test API: play-test your own mod with Mod Master

Mod Master is the tool; your mod owns its tests. Your mod adds in-game play-test scenarios through Mod Master's test API,
runs them when it wants, and gets every check, error and number back straight away: line by line while the run goes,
and as one JSON result at the end. Mod Master gives you the runner, the scratch room, synthetic input, waits, screenshots,
crash notes, and the launched never-saved session on the PC.

## 1. Add the API to your mod

1. Copy [`src/StardewModMaster/Api/IModMasterTestApi.cs`](../src/StardewModMaster/Api/IModMasterTestApi.cs) into your mod
   (for example `PlayTests/IModMasterTestApi.cs`) and change its `namespace` line to yours. Don't change anything else:
   SMAPI matches your copy to Mod Master's by names and signatures.
2. In your `manifest.json`, add Mod Master as an optional dependency, so it loads first when it's there:
   ```json
   "Dependencies": [ { "UniqueID": "afterian.StardewModMaster", "IsRequired": false } ]
   ```
3. In `GameLaunched`, get the API and add your scenarios. Without Mod Master, `GetApi` returns null and nothing happens,
   so players aren't affected.

## 2. Write scenarios

A scenario is a coroutine over `IPlayTest`: do something, `yield return` a wait so the game runs, then check.

```csharp
private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
{
    var tests = Helper.ModRegistry.GetApi<IModMasterTestApi>("afterian.StardewModMaster");
    if (tests == null)
        return;
    tests.AddScenario("pet-cat", "Petting a cat raises its friendship", PetCat);   // runs as "meow:pet-cat"
    tests.AddInputHandler(this);   // so t.Press / t.Action reach this mod's OnButtonPressed
    tests.AddCoverage("petting", "Cats can be petted once a day", new[] { "pet-cat" });

    // Run your tests from the SMAPI console and print each result as it happens:
    Helper.ConsoleCommands.Add("meow_test", "Runs Stardew Meow's play-tests.", (_, args) =>
    {
        string why = tests.Run(string.Join(",", args),
            onDone: json => Monitor.Log("Play-test finished:\n" + json, LogLevel.Info),
            onEvent: line => Monitor.Log(line, line.StartsWith("FAIL") || line.StartsWith("CRASH") ? LogLevel.Error : LogLevel.Debug));
        if (why != "")
            Monitor.Log("Couldn't start: " + why, LogLevel.Warn);
    });
}

private IEnumerable<object?> PetCat(IPlayTest t)
{
    t.Step("put a cat in the scratch room");
    var at = t.Tile(3, 2);
    var cat = new Pet((int)at.X, (int)at.Y, "0", Pet.type_cat);   // your mod's own code and classes are yours to use too
    t.Location.characters.Add(cat);
    int before = cat.friendshipTowardFarmer.Value;
    yield return t.WaitTicks(10);

    t.Step("pet it");
    t.StandBeside(at);
    cat.checkAction(Game1.player, t.Location);   // the game's own petting code
    yield return t.WaitUntil(() => cat.friendshipTowardFarmer.Value > before, "friendship goes up", 120);

    t.Check("friendship went up", cat.friendshipTowardFarmer.Value > before, $"before {before}, after {cat.friendshipTowardFarmer.Value}");
    t.Metric("friendship gained", cat.friendshipTowardFarmer.Value - before, "points");
}
```

Rules:

- Ids: lower case letters, digits and dashes. Mod Master files them under your mod's short name: `afterian.StardewMeow` is
  `meow`, so `pet-cat` runs as `meow:pet-cat` (see `tests.Prefix`).
- Each scenario starts in an empty scratch room (10 x 6 free tiles from `t.Tile(0, 0)`) with an empty backpack.
  `t.Visit(location, origin)` and `t.TimePasses(n)` are coroutines too: `foreach (var s in t.Visit(...)) yield return s;`.
- `t.Require(...)` stops the scenario when a check fails and the rest would be meaningless; `t.Skip("why")` when it
  can't apply here. An exception is caught and reported as a crash with its stack trace: it never takes the game down.
- `launchedOnly: true` for a scenario that changes the real world (the whole farm, the calendar): it runs only in a
  session started by `deploy\selftest.bat`, which never saves. `onlyWhenNamed: true` for long ones (left out of `meow:*`).
- `t.Press` and `t.Action` reach the input handlers of Mod Master and of every mod that called `AddInputHandler`, not
  the game's own button handling; to use the game itself, call its code (`checkAction`, `Utility.tryToPlaceItem`, a
  tool's `DoFunction`), as `t.Place` and `t.Break` do.
- Never save in a scenario. In a launched session a save closes the game instead.

## 3. Run them and read the result

**From your mod:** `tests.Run("pet-cat,feed")` (or `""` for all of yours, a group such as `"mine-*"` or `"*-spawn"`,
another mod's `"baddies:*"`, or Mod Master's own `"pack"`). It returns `""` when the run started, or why not: `load a save first`, `a play-test is already running`,
`no scenario matches 'pet-kat' (known: ...)`.

`onEvent` hears each thing the moment it happens:

```
START meow:pet-cat: Petting a cat raises its friendship
STEP meow:pet-cat: pet it
FAIL meow:pet-cat: friendship went up - before 0, after 0; during 'pet it'; location=..., tile=(3,3), menu=none, ...
METRIC meow:pet-cat: friendship gained = 0 points
CRASH meow:feed: NullReferenceException: Object reference not set ... at step 'fill the bowl'
<full stack trace>
END meow:pet-cat fail 1.3s
```

Every scenario sends `START` first and `END` last, whatever happens to it (a launched-only scenario skipped in a normal
session too: `START ...` then `END meow:x skip 0.0s - runs only in a session launched for the self-test`).

`onDone` gets the whole result as JSON (also in `tests.LastResultJson`, and in `report.json` beside the report):

```json
{
  "schema": 2, "result": "FAIL", "passed": 1, "failed": 1, "crashed": 0, "skipped": 0,
  "modMaster": "0.1.0.0", "game": "1.6.15", "args": { "cats": "3" },
  "scenarios": [
    { "id": "meow:pet-cat", "mod": "afterian.StardewMeow", "status": "fail", "detail": "", "seconds": 1.3,
      "checks": [ { "name": "friendship went up", "passed": false, "detail": "before 0, after 0; during 'pet it'; ..." } ],
      "metrics": [ { "name": "friendship gained", "value": 0, "unit": "points" } ],
      "files": [ "files/meow_pet-cat/cat-log.txt" ] }
  ]
}
```

`result` is `PASS` (nothing failed or crashed, at least one passed), `FAIL` (something failed or crashed, or no scenario
ran at all) or `SKIP` (every scenario was skipped, nothing failed: e.g. launched-only ones run from the console). A
scenario's `status` is `pass`, `fail`, `crash` or `skip`. On the PC, `SKIP` exits with code 0 like `PASS`.

**From the SMAPI console:** `smm_selftest list` shows every scenario with the mod that added it; `smm_selftest meow:*`
runs all of Meow's.

**Picking scenarios:** a comma-separated list of ids and globs. `*` anywhere stands for any run of characters:
`baddies:*` (one mod's), `baddies:mine-*` (a group), `baddies:*-spawn`, `*` (everything). A scenario added with
`onlyWhenNamed: true` runs only when its exact id is named, never through a glob. A pattern that matches nothing is
reported (`Run` returns why; the console and the PC log say so).

**On the PC, in a throwaway session (never saved):** `deploy\selftest.bat -Pack -Only meow:* -TestArgs "cats=3"`.
The report and `report.json` land in
`%LOCALAPPDATA%\StardewModMaster\selftest\`, with attached files under `files\`.

**On every build:** set the mod's `"selftest"` in this repo's `deploy/mods.json` to include its own scenarios, e.g.
`"selftest": "startup,pack,meow:*"`. With watcher self-tests on, the result is a `pc-selftest` tick or cross on the commit
and `<mod>-<commit>.txt/.zip` on the `selftest-results` release (see [testing.md](testing.md)). `selftestMinutes` (up to 120)
is how long that run may take.

**From anywhere (Claude in the cloud, or you on your phone):** open an issue in this repo with the label `play-test`
holding one JSON object; the PC runs it the next time the game is closed and answers on the issue. See
[testing.md](testing.md#start-a-play-test-from-anywhere).

## API version 2: fights, dials, days and screenshots

Check `tests.ApiVersion >= 2` before using these. Your copy of the file needs them too (copy the new file in).

| Member | What it does | Example |
|---|---|---|
| `IFightBot Bot(Monster boss, string style, Func<IEnumerable<Point>>? danger = null)` | A fight bot that plays like a person (real walking speed, the game's collisions, swings through the tool button). Styles: `Dodger` (walks out of every danger zone, swings when the boss is open), `Statue` (never moves, takes every hit), `Average` (late reactions, missed swings). `danger` gives the tiles the current attack will hit, asked every tick; without it the bot reads Stardew Baddies' `ZoneTiles` tag. An unknown style throws an `ArgumentException` listing the styles. | `var bot = t.Bot(boss, "Dodger", () => MyZones(boss));` |
| `IFightBot.Tick()`, `Style`, `Doing`, `Swings`, `TicksInDanger`, `AttacksSeen` | Call `Tick()` once per tick; read what it did. `AttacksSeen` comes from Baddies' `Attack` tag. | `while (boss.Health > 0) { bot.Tick(); yield return t.WaitTicks(1); }` |
| `void SetDials(int bossHealth, int bossDamage, int monsterHealth, int monsterDamage)` | Combat lab dials in percent; turns Debug tools on. Everything goes back when the scenario ends, even after a failure or crash. Health dials apply to live monsters at once. | `t.SetDials(100, 0, 100, 100); // bosses can't hurt you` |
| `string FightJson(Monster boss)` | The fight so far with that boss as JSON (needs Debug tools: `SetDials` turns it on); `""` if none. | `t.Check("no hits", JsonDocument.Parse(t.FightJson(boss)).RootElement.GetProperty("damageTaken").GetInt32() == 0);` |
| `string LastFightJson` | The last finished boss fight, same shape. | `var fight = t.LastFightJson;` |
| `IEnumerable<object?> NewDay()` | The next day without saving (launched sessions only; the scenario is skipped otherwise): every mod's DayEnding, the date moves one day (season and year roll over), tomorrow's mail goes in the mailbox, 6:00 AM, every mod's DayStarted. The save is never written. It doesn't run the game's own overnight world update (crops, animals, weather). | `foreach (var s in t.NewDay()) yield return s;` |
| `object Screenshot(string caption, int width = 0, int height = 0)` | A PNG of the screen (world, HUD, menus) in `files/<scenario>/` on every run, listed in the result's `files` and uploaded with PC runs. No pause. A size resizes the game window for the shot and puts it back (windowed mode; full screen keeps the screen's size). | `yield return t.Screenshot("boss at half health", 1280, 800); // Steam Deck` |

Fight JSON:

```json
{
  "bossId": "Mudmaw", "bossName": "Mudmaw, the Bog Slime", "location": "UndergroundMine10", "difficulty": "Normal",
  "result": "Defeated", "seconds": 92.4, "bossMaxHealth": 225, "playerMaxHealth": 100, "weapon": "Rusty Sword",
  "damageDealt": 225, "hitsLanded": 31, "damageTaken": 19, "fainted": 0,
  "dials": { "bossHealth": 100, "bossDamage": 100, "monsterDamage": 100 },
  "hitsByAttack": [ { "attack": "belly-flop", "count": 2, "raw": 16, "taken": 15, "blocked": 0 } ],
  "hits": [ { "atSeconds": 10, "source": "belly-flop", "raw": 8, "taken": 8, "blocked": false } ]
}
```

`result` is empty while the fight goes, then `Defeated`, `Fainted`, `Left the fight` or `Gone` (the boss vanished). `raw` is the hit before the damage dial,
`taken` what the player lost.

## Arguments

`tests.Run(..., args: "cats=3;meow:pet-cat.slow=1")` or `-TestArgs` on the PC. Read them in a scenario with
`t.Arg("cats")` (null if not given). `meow:pet-cat.slow=1` is for that scenario only; `cats=3` for every scenario.

## Multiplayer (not yet)

One game process is one player, so a play-test can't have a second farmer yet. How it would work, when it's needed:

1. **Host:** the launched session (never saved) on the PC starts a co-op game from the save: `Game1.multiplayerMode = 2`
   and the LAN server (Lidgren) instead of Steam/Galaxy, so no Steam account or invite is needed.
2. **Farmhand:** `selftest.ps1` starts a second Stardew process with its own Mods folder, `SMM_SELFTEST_ROLE=farmhand`
   and `SMM_SELFTEST_JOIN=127.0.0.1`. Steam won't start the same game twice, so the second copy runs through SMAPI
   directly with its own `--mods-path` and a separate settings and saves folder (`StardewValley` app data), or on a
   second computer or a Deck on the LAN.
3. **Scenarios:** a scenario runs on both; `IPlayTest.Role` ("host" or "farmhand") says which. The two sides meet at
   named barriers (`yield return t.Sync("boss-spawned")`), sent as SMAPI mod messages, so checks happen in step:
   the host spawns the boss, the farmhand checks it sees the same pose, zones and HUD, takes a hit, and so on.
4. **Results:** the farmhand writes its own report; the host waits for it (with a time limit) and merges it into one
   `report.json`, its checks marked `farmhand`.

Not done yet because it doubles the PC's load (two games), needs the LAN server path to work without Steam on the
user's machine, and needs a way to keep the second window from taking focus. Until then, the multiplayer rows in the
Baddies plan (M1-M6) are manual checks.

## Keeping the API stable

Mod Master only adds members to `IModMasterTestApi` and `IPlayTest`; it never changes or removes one, so an older
copy in your mod keeps working. If you use a member added later, check `tests.ApiVersion` first. If you change a
signature in your copy, `GetApi` returns null and SMAPI logs why.
