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

**From your mod:** `tests.Run("pet-cat,feed")` (or `""` for all of yours, or another mod's `"baddies:*"`, or Mod Master's
own `"pack"`). It returns `""` when the run started, or why not: `load a save first`, `a play-test is already running`,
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

**From the SMAPI console:** `smm_selftest list` shows every scenario with the mod that added it; `smm_selftest meow:*`
runs all of Meow's.

**On the PC, in a throwaway session (never saved):** `deploy\selftest.bat -Pack -Only meow:* -TestArgs "cats=3"`.
`-AddMods C:\path\StardewMeow.zip` tests a build that isn't in the pack yet. The report and `report.json` land in
`%LOCALAPPDATA%\StardewModMaster\selftest\`, with attached files under `files\`.

**On every build:** set the mod's `"selftest"` in this repo's `deploy/mods.json` to include its own scenarios, e.g.
`"selftest": "startup,pack,meow:*"`. With watcher self-tests on, the result is a `pc-selftest` tick or cross on the commit
and `<mod>-<commit>.txt/.zip` on the `selftest-results` release (see [testing.md](testing.md)).

## Arguments

`tests.Run(..., args: "cats=3;meow:pet-cat.slow=1")` or `-TestArgs` on the PC. Read them in a scenario with
`t.Arg("cats")` (null if not given). `meow:pet-cat.slow=1` is for that scenario only; `cats=3` for every scenario.

## Keeping the API stable

Mod Master only adds members to `IModMasterTestApi` and `IPlayTest`; it never changes or removes one, so an older
copy in your mod keeps working. If you use a member added later, check `tests.ApiVersion` first. If you change a
signature in your copy, `GetApi` returns null and SMAPI logs why.
