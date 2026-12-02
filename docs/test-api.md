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

## API version 3: rendering (see what your mod draws)

Check `tests.ApiVersion >= 3` before using these, and copy the new `IModMasterTestApi.cs` in (it adds `IRenderImage`
and `IRenderDiff`, and `using Microsoft.Xna.Framework.Graphics;`). Everything runs the game's real draw code: your
mod's draw methods, the game's sprites and menus, through `Game1.spriteBatch`. You get the pixels back to check in
code, and every picture can be saved into the run's files for a person (or Claude) to look at.

Two ways to get pixels:

- **Offscreen renders** (`Render`, `RenderWorld`, `RenderMenu`): no wait, nothing on screen changes. Only what you
  draw is in the picture, on a clear (or chosen) background, so checks are exact and baselines don't change with the
  weather or where the player stands. Best for one effect, sprite or menu.
- **Screen captures** (`Capture`, `CaptureFrames`): the next frame(s) as the player sees them, with the map, lighting,
  HUD and every mod. Yield them. Best for "does it look right in the game" and for effects that play out over time.

| Member | What it does | Example |
|---|---|---|
| `IRenderImage Render(int width, int height, Action<SpriteBatch> draw, Color background = default)` | Runs your draw code now into an offscreen picture, with the game's SpriteBatch already begun the way the game begins it (deferred, alpha blend, point clamp). 0, 0 is the top-left. Your code may `End()` and `Begin()` again. Render target, viewport and batch are put back even if your code throws (the exception reaches your scenario). Up to 4096 x 4096. | `var icon = t.Render(64, 64, b => myItem.drawInMenu(b, Vector2.Zero, 1f));` |
| `IRenderImage RenderWorld(Rectangle worldArea, Action<SpriteBatch> draw, Color background = default)` | Same, with `Game1.viewport` moved onto `worldArea` (world pixels, 64 a tile), so anything that draws at a world position through `Game1.GlobalToLocal` lands in the picture: TemporaryAnimatedSprites, projectiles, monsters, your effects. No map or HUD. One world pixel is one picture pixel. | `var fx = t.RenderWorld(new Rectangle(x * 64, y * 64, 192, 192), b => sprite.draw(b));` |
| `IRenderImage RenderMenu(IClickableMenu menu, Color background = default)` | The menu's own `draw` in UI mode (the player's UI scale), cropped to what it drew; the background dimming and the mouse cursor are left out. The menu doesn't need to be open (and isn't opened). | `var shop = t.RenderMenu(new MyShopMenu(stock));` |
| `object Capture(string name, Rectangle area = default, string layer = "all")` | The next frame the game draws, kept as `name`. `area`: window pixels to keep (default the whole window). `layer`: `"all"`, `"world"` (no HUD or menus) or `"ui"` (only HUD and menus, transparent elsewhere). Saved as `capture-<name>.png` in the run's files. Yield it. | `yield return t.Capture("boss", t.ScreenArea(boss.Tile - new Vector2(1, 2), 3, 3));` |
| `object CaptureFrames(string name, int frames, int everyTicks = 1, Rectangle area = default, string layer = "all")` | Up to 120 frames, one every `everyTicks` ticks; saved side by side (a grid) in `capture-<name>.png`. Full-window frames take a lot of memory: name an area for more than a few. Yield it. | `yield return t.CaptureFrames("slam", 30, 2, t.ScreenArea(boss.Tile, 4, 4));` |
| `IRenderImage? Captured(string name, int frame = 0)` / `int CapturedFrames(string name)` | Read back what this scenario captured (null / 0 if nothing). | `var peak = t.Captured("slam", 12);` |
| `Rectangle ScreenArea(Vector2 tile, int widthTiles = 1, int heightTiles = 1)` | Tiles in window pixels now (viewport and zoom applied), for a capture's area. | `t.ScreenArea(t.Tile(3, 2), 2, 2)` |
| `Rectangle UiArea(Rectangle uiArea)` | UI coordinates (a menu's `xPositionOnScreen`, `width`, ...) in window pixels (UI scale applied). | `t.UiArea(new Rectangle(menu.xPositionOnScreen, menu.yPositionOnScreen, menu.width, menu.height))` |
| `IRenderImage? LoadImage(string path)` | Reads a PNG, relative to your mod's folder (or a full path). Null and a log line if it's missing or unreadable. | `var expected = t.LoadImage("baselines/icon.png");` |
| `bool MatchesBaseline(IRenderImage image, string baseline, double maxChangedPercent = 0, int tolerance = 8)` | A check, "looks like `<baseline>`": same size, and at most `maxChangedPercent` % of pixels differ by more than `tolerance` (0-255) in a channel. Saves `<name>.actual.png`; on a mismatch also `<name>.expected.png` and `<name>.diff.png` (changes in magenta). Adds a metric "changed from `<baseline>`" in %. | `t.MatchesBaseline(icon, "baselines/icon.png");` |

`IRenderImage` (each picture): `Name`, `Width`, `Height`, `GetPixel(x, y)` (transparent outside), `GetPixels()` (row by
row), `Bounds(background, tolerance)` (the box around what was drawn), `Count(color, tolerance)`,
`Coverage(background, tolerance)` (percent drawn), `Average(background, tolerance)` (average colour of what was drawn),
`DistinctColors()`, `Crop(area)`, `Resize(width, height)` (no smoothing), `Beside(other, gap)` (a strip),
`Compare(expected, tolerance)` and `Save(caption)` (a PNG in `files/<scenario>/`, listed in the result; returns its path).

`IRenderDiff` (from `Compare`): `SameSize`, `ChangedPixels`, `ChangedPercent`, `MaxDelta`, `ChangedArea`, `Summary`
("12 of 4096 pixels changed (0.293%), in 4x3 at (10, 22); biggest change 255/255, mean 0.7") and `Save(caption)`.

Colours are as the game's render targets hold them: alpha is premultiplied (half-transparent red is `(128, 0, 0, 128)`),
and captures are fully opaque. `tolerance` is the most any one channel may differ, so `Count(Color.Red, 8)` also counts
`(250, 4, 0)`. `default` for a background means transparent.

### Example: check an effect and a menu

```csharp
private IEnumerable<object?> SparkleLooksRight(IPlayTest t)
{
    if (tests.ApiVersion < 3) { t.Skip("needs Mod Master's render API (version 3)"); yield break; }

    t.Step("draw the sparkle at its brightest frame, alone");
    var at = t.Tile(3, 2) * 64;
    var sparkle = new Sparkle(at) { Frame = 4 };          // your mod's own effect class
    var pic = t.RenderWorld(new Rectangle((int)at.X - 64, (int)at.Y - 64, 192, 192), b => sparkle.Draw(b));
    t.Check("the sparkle is drawn around its tile", pic.Bounds().Contains(new Rectangle(64, 64, 64, 64)), pic.Bounds().ToString());
    t.Check("it's mostly gold", pic.Count(new Color(255, 215, 0), 40) > pic.Count(Color.White, 40), pic.Average().ToString());
    t.MatchesBaseline(pic, "baselines/sparkle-frame4.png", maxChangedPercent: 0.5);

    t.Step("watch it play in the game");
    var area = t.ScreenArea(t.Tile(2, 1), 3, 3);
    yield return t.Capture("before", area);
    sparkle.Spawn(t.Location);
    yield return t.CaptureFrames("sparkle", 20, everyTicks: 3, area: area);
    var before = t.Captured("before")!;
    t.Check("it shows while it plays", t.Captured("sparkle", 6)!.Compare(before).ChangedPixels > 0);
    t.Check("it's gone by the end", t.Captured("sparkle", 19)!.Compare(before, 16).ChangedPercent < 1);

    t.Step("the shop menu");
    var shop = t.RenderMenu(new SparkleShopMenu());
    shop.Save("sparkle shop");                          // look at it in the run's files
    t.MatchesBaseline(shop, "baselines/sparkle-shop.png", maxChangedPercent: 1);
}
```

### Baselines

A baseline is a PNG of what it should look like, which a person has looked at and kept. Keep them in your mod's source
(for example `baselines/`) and ship them in the mod folder; `MatchesBaseline` finds them relative to your mod's folder.

1. First run: there's no baseline, so the check fails with "no baseline at ... yet" and the picture is in the run's
   files as `<name>.actual.png`. Look at it.
2. If it's right, either copy it to the baseline path in your mod's source, or run once with the argument
   `baselines=record` (`tests.Run("sparkle-*", args: "baselines=record")`, or `-TestArgs "baselines=record"` on the PC),
   which writes every baseline into the installed mod folder; copy those into your source.
3. From then on a change in what's drawn fails the check, with a diff picture showing where. A deliberate change: look
   at the new `.actual.png` and record again.

Pick `tolerance` and `maxChangedPercent` for what varies: offscreen renders of your own sprites can match exactly
(`0, 0`); screen captures change with lighting, weather and other mods, so compare an area, allow a few percent, or
check numbers (`Bounds`, `Count`, `Average`) instead of a baseline.

### Notes

- Renders run your code between ticks (from the scenario), never inside a draw event: calling one while the game is
  drawing throws `InvalidOperationException`.
- A capture the game never draws (window minimised, 5 seconds without a frame) ends with a failed check
  "capture '<name>' taken" instead of holding the run.
- Mod Master's own `render-api` scenario plays every member above the way your mod sees them.

## API version 4: story and cutscenes

Check `tests.ApiVersion >= 4` before using these, and copy the new `IModMasterTestApi.cs` in. They let a play-test
play an event or a conversation the way a player does, see what it changed in the player's progress, set up the
day around it, and record it for a person to watch.

### Story progress

| Member | What it does |
|---|---|
| `void KeepProgress()` | Copies the player's progress (events seen, mail, mailbox, tomorrow's mail, quests, friendship, conversation topics, answered questions, trigger actions, the player's `modData`) and puts every set back exactly when the scenario ends, however it ends (before the backpack and position are put back). A second call does nothing and logs `KeepProgress already on`. **The runner turns it on for you** as soon as a scenario uses `PlayEvent`, `Talk` or `SetFriendship`, so a story test can't forget it. |
| `string ProgressChanges()` | What changed since the scenario started (or the last `MarkProgress`), as the JSON below. `[]` when nothing changed, never `""`. Works whether or not `KeepProgress` is on (that only decides whether the changes are undone). |
| `void MarkProgress()` | A new baseline for `ProgressChanges` and `ExpectProgress`. It doesn't change what `KeepProgress` restores to. |
| `bool ExpectProgress(string expected, string prefix = "")` | One check, `progress: <expected>`: exactly these changes since the baseline, among keys starting with `prefix`. On failure the detail lists `missing: ...` and `unexpected: ...`, then the full `ProgressChanges` JSON. |

`expected` is a comma-separated list. `""` means nothing changed.

| Item | Means |
|---|---|
| `+event <id>`, `-event <id>` | added to / removed from events seen (also `mail`, `mailbox`, `mailTomorrow`, `dialogueEvent`, `answered`, `trigger`) |
| `+quest <id>`, `-quest <id>`, `quest <id> completed` | the quest log |
| `friendship <npc> +80`, `friendship <npc> -20`, `friendship <npc> >= +50` | net points gained or lost with a villager (250 a heart) |
| `+item <qualified id>`, `+item <qualified id> 3`, `-item <qualified id>` | the backpack; without a count any gain (or loss) passes |
| `+modData <key>`, `-modData <key>`, `~modData <key>` | the player's `modData`: added, removed, or changed value |

`{mod}` in a key or in `prefix` stands for your mod's UniqueID: for a mod `afterian.StardewAlchemy`,
`+event {mod}_E1_AbigailRoom` means `+event afterian.StardewAlchemy_E1_AbigailRoom`. Friendship and items are
matched by name, not by `prefix`: with a `prefix` given, only the villagers and items you list are compared. An item
it can't read fails the check with `can't read "<item>"` and the forms above.

The comparison is on **net** changes: a flag added then removed is no change, friendship and items are summed, a
quest added and completed is `completed`.

Progress change JSON (`ProgressChanges`), oldest first:

```json
[
  { "kind": "mail", "key": "afterian.StardewAlchemy_MetAbigail", "change": "added", "tick": 51230, "during": "afterian.StardewAlchemy_E1", "how": "finished" },
  { "kind": "friendship", "key": "Abigail", "change": "+80", "from": "250", "to": "330", "tick": 51230, "during": "afterian.StardewAlchemy_E1", "how": "finished" },
  { "kind": "item", "key": "(O)afterian.StardewAlchemy_GreyFurTuft", "change": "+1", "tick": 51302, "during": "", "how": "" }
]
```

| kind | read from | change |
|---|---|---|
| `event` | `eventsSeen` | `added` / `removed` |
| `mail` | `mailReceived` (also mail-flag progress flags) | `added` / `removed` |
| `mailbox` | `mailbox` | `added` / `removed` |
| `mailTomorrow` | `mailForTomorrow` | `added` / `removed` |
| `quest` | the quest log, by quest id | `added` / `removed` / `completed` |
| `friendship` | `friendshipData` points | `+n` / `-n`, with `from` and `to` |
| `dialogueEvent` | `activeDialogueEvents` (conversation topics) | `added` / `removed` |
| `answered` | `dialogueQuestionsAnswered` | `added` / `removed` |
| `trigger` | `triggerActionsRun` | `added` / `removed` |
| `modData` | `Game1.player.modData` | `added` / `removed` / `changed`, with `from` and `to` |
| `item` | the backpack, by qualified id | `+n` / `-n` |

`during` is the id of the event that was up when the change was seen (`""` if none), and `how` is how that event
ended (see the story log). **Limit:** changes are found by comparing snapshots once per update tick, and once more
when an event ends (`exitEvent` and `endBehaviors`), so a flag set and cleared within one tick doesn't show up.

### Cutscenes and conversations

| Member | What it does |
|---|---|
| `IEnumerable<object?> PlayEvent(string answers = "", bool skip = false, int timeoutTicks = 3600)` | Plays the event that's up (or waits up to 120 ticks for one, failing `an event is playing`) to its end like a player. Dialogue boxes are clicked once they've typed out and a short pause has passed (6 ticks; on slow runs 40 plus 1 per character, at most 240). Questions (`question`, `quickQuestion`, `$q`) are answered from `answers` by clicking the choice, so the game's own answer code runs. A letter is read and closed; any other menu fails `event opened <Menu>, which PlayEvent can't handle`; `playerControl` fails `needs the player to act`. With `skip` it clicks the game's skip button (failing `event <id> can be skipped` on an unskippable one). A follow-up event started by the event is played in the same call. Records `event <id> ended`, `event <id> ran without script errors` and the metric `event <id> length` (seconds). After `timeoutTicks` it fails with the command it was stuck on. Festivals are out of scope. |
| `IEnumerable<object?> Talk(NPC npc, string answers = "")` | Stands beside the villager, faces them and presses the action button (every mod's input handlers see it), then clicks through what they say like `PlayEvent`. Throws `ArgumentException` naming where they are if they're not in the player's location. Fails `<npc> said something` if no dialogue opens within 30 ticks. A heart event it starts is played with the answers left. |
| `string StoryLog()` | Every event and conversation in this scenario, as the JSON below. It records no checks itself. |

**The answers string.** A comma-separated queue, used in the order questions appear:

| Item | Picks |
|---|---|
| `2` | the second choice (counting from 1) |
| `~fur` | the first choice whose shown text contains "fur", ignoring case (write a comma in the text as `\,`) |
| `#SA_Ask` | the choice whose response key is `SA_Ask` |
| `*` | the first choice (for questions the test doesn't care about) |

A question with no item left fails `answer for question "<text>"` with the choices in the detail and ends the
scenario; so does an item that matches no choice. Answers left over at the end fail `every answer was used`.

Story log JSON (`StoryLog`):

```json
{
  "events": [
    {
      "id": "afterian.StardewAlchemy_E1", "location": "BusStop", "start": 51000, "end": 51230, "how": "finished",
      "commands": [ { "index": 4, "text": "speak Abigail \"Hi!\"", "tick": 51040 } ],
      "lines": [ { "tick": 51041, "kind": "speak", "speaker": "Abigail", "portrait": 0, "text": "Hi, @!" } ],
      "questions": [ { "tick": 51100, "text": "Fur or feather?", "choices": [ { "key": "0", "text": "Fur" }, { "key": "1", "text": "Feather" } ], "picked": 0, "pickedText": "Fur" } ],
      "errors": [ { "tick": 51120, "command": 7, "text": "move Nobody 1 0 2", "error": "no NPC found with name 'Nobody'" } ]
    }
  ],
  "talks": [ { "id": "Abigail", "location": "BusStop", "start": 52000, "end": 52090, "how": "finished", "commands": [], "lines": [], "questions": [], "errors": [] } ]
}
```

`how` is `finished` (the script reached its end), `skipped`, `interrupted` (the scenario ended or the location
changed with the event still up) or `error` (the game halted the event). `commands` is one entry per command reached,
not every tick a command waits. `lines` hold the text as shown (after the game's token and `@` replacement), one per
dialogue page; `kind` is `speak`, `message` or `dialogue`. `errors` are the game's own event-command errors. `picked`
counts from 0 (-1 if nothing was picked).

### Villagers, date, clock and weather

Everything here is put back when the scenario ends. Date, clock and weather are the whole world's, so they run only
in a session launched for the play-test (never saved); elsewhere the scenario is skipped.

| Member | What it does |
|---|---|
| `void PlaceNpc(NPC npc, GameLocation location, Vector2 tile, int facing)` | Puts a villager on a tile and holds them there (schedule paused). At the end they go back to where they were and carry on with their day. A blocked tile fails `<npc> placed on a free tile` but still places them. Placing the same villager twice keeps the first spot to go back to. |
| `void SetFriendship(NPC npc, int points)` | Sets friendship points (250 a heart), creating the entry (met, not dating) if missing; clamped to 0 to 3500; negative throws. Turns `KeepProgress` on. |
| `void SetDate(string season, int day, int year)` | Jumps to a date (`"spring"`, 14, 1); days played follows. It doesn't run DayEnding or DayStarted: for a real morning, set the day before and use `NewDay`. |
| `IEnumerable<object?> SetClock(int time)` | Moves the clock (600 to 2600, in tens). Forward runs the game's ten-minute update once per tick, so every mod's TimeChanged, the lights and schedules follow. Back sets the time directly (the log warns schedules may be off). Yield every step. **2600 makes the player pass out**, which ends the launched session; stop at 2550 or earlier. |
| `void SetWeather(string weather)` | Today's weather: `sun`, `rain`, `storm`, `snow`, `wind` or `greenrain`. |

### Recording and maps

| Member | What it does |
|---|---|
| `object RecordEvent(string name, int everyTicks = 6, int width = 0, int height = 0)` | Yield it, then play the event: it records the event up now (or the next to start) in the background until it ends, a frame every `everyTicks` ticks from the drawn screen (world, HUD, dialogue, menus). `width`/`height` resize the window for the recording like `Screenshot`. It writes `files/<scenario>/<name>.flipbook.html` (one file, frames embedded, play/pause, scrubber, arrow keys, 0.5x/1x/2x, the command, line and ♪ sounds under each frame, a command list that jumps; within 15 MB, dropping every second frame as often as needed) and `<name>.sheet.png` (48 frames, 6 across, captioned). Both go in the result's files, and it checks `recorded <name>: <n> frames, <s> s`. A second one while recording fails `already recording <name>`. It stops at 2000 frames or when the scenario ends. |
| `string ExportLocation(GameLocation location, string name)` | Writes `<name>.map.json` (in the run's files) and returns its full path. The map picture `<name>.map.png` is vanilla game art, so it goes to `<Mod Master folder>/exports/maps/` on the PC only, never into the files or uploaded; the JSON says where it went. |

Map JSON:

```json
{
  "location": "BusStop", "width": 35, "height": 30, "tileSize": 16,
  "legend": { "walkable": ".", "blocked": "#", "water": "~", "warp": "W", "door": "D" },
  "grid": [ "####W###...", "#....D...." ],
  "warps": [ { "x": -1, "y": 23, "target": "Farm", "targetX": 79, "targetY": 17 } ],
  "doors": [ { "x": 10, "y": 7, "target": "Bus" } ],
  "actions": [ { "x": 7, "y": 11, "property": "Action", "value": "BusTicket" } ],
  "picture": "D:\\...\\Mods\\StardewModMaster\\exports\\maps\\busstop.map.png"
}
```

Walkable (`.`) means passable and a farmer-sized box there collides with nothing. `W` wins over `D`, `D` over `~`.

### Example: the bus stop scene

```csharp
tests.AddScenario("bus-stop", "Abigail's bus stop scene", Run, launchedOnly: true);

IEnumerable<object?> Run(IPlayTest t)
{
    if (tests.ApiVersion < 4) { t.Skip("needs Mod Master's story API (version 4)"); yield break; }
    var abigail = Game1.getCharacterFromName("Abigail");
    t.SetDate("spring", 5, 1);
    foreach (var s in t.SetClock(1200)) yield return s;   // one tick per ten minutes
    t.SetWeather("sun");
    t.SetFriendship(abigail, 500);                 // two hearts; turns KeepProgress on
    Game1.warpFarmer("BusStop", 12, 23, 2);
    yield return t.WaitTicks(30);

    yield return t.RecordEvent("bus-stop");        // the event starts the tick after the warp
    foreach (var s in t.PlayEvent(answers: "~fur")) yield return s;

    t.ExpectProgress("+event {mod}_E1_BusStop, +mail {mod}_ChoseFur, friendship Abigail +80", prefix: "{mod}");
    t.Check("Abigail asked about fur", t.StoryLog().Contains("Fur or feather?"));

    t.MarkProgress();
    foreach (var s in t.Talk(abigail)) yield return s;
    t.ExpectProgress("");                          // small talk changes nothing
}
```

When the scenario ends, the date, clock, weather, Abigail's friendship and every flag the event set go back.

### Notes and choices made

- One update tick is the smallest step the progress tracker sees (see the limit above).
- `KeepProgress` turns on by itself for `PlayEvent`, `Talk` and `SetFriendship`.
- `ExpectProgress` compares net changes; `+item X` with no count means any gain; `~modData` means the value changed.
- `SetClock` to 2600 makes the player pass out (logged as a warning).
- Mod Master's own scenarios `test-api-v4-progress`, `-progress-back`, `-event`, `-event-errors`, `-talk`, `-time`,
  `-record`, `-export` and `cutscene-lab` play every member above, using `assets/test-event.txt`.
- The cutscene lab (`mm_cutscene`) and the `cutscene` scenario are in [testing.md](testing.md#cutscene-lab-preview-an-event-script).

## API version 5: your boss fight and buttons in the Combat lab

With Debug tools on, Mod Master's settings show the Combat lab. A mod can add to it:

```csharp
if (tests.ApiVersion >= 5)
{
    // In the "Boss to test" picker, after Stardew Baddies' bosses, as "Hollow Wolf (Stardew Alchemy)".
    // "Fight the chosen boss" heals the player, then calls fight; "Spawn ... next to me" calls spawnHere (or says no).
    tests.AddTestBoss("hollow-wolf", "Hollow Wolf", fight: () => DenPractice.Launch());
    // A button under Mod Master's own Combat lab buttons.
    tests.AddTool("Fight the Hollow Wolf (practice)", "Straight into the den fight.", () => DenPractice.Launch());
}
```

- The boss id is filed under your prefix (`alchemy:hollow-wolf`); a second call with the same id (or button label) replaces it.
- The fight callback runs with the settings menu closed, on the host (the Combat lab's fight buttons are host only).
- Stardew Alchemy before it calls `AddTestBoss`: Mod Master adds its Hollow Wolf itself (through `alchemy_den`) once a save loads.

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

Mod Master only adds members to `IModMasterTestApi`, `IPlayTest` and the interfaces they return; it never changes or
removes one, so an older copy in your mod keeps working. If you use a member added later, check `tests.ApiVersion` first. If you change a
signature in your copy, `GetApi` returns null and SMAPI logs why.

**Checking the proxies without the game:** SMAPI hands your mod a proxy (Pintail) over Mod Master's classes, and the
proxy refuses to call into a class that isn't public. `tools/ProxyCheck` builds a copy of the interface file the way a
mod does and calls the API through SMAPI's own proxy factory: build Mod Master (see CLAUDE.md), then
`dotnet run --project tools/ProxyCheck -p:GamePath=<game DLLs>`. It prints `ALL OK` or each member that failed.

## Changelog

- **Version 5**: Combat lab entries: `AddTestBoss` (a boss fight in the "Boss to test" picker) and `AddTool` (a button).

- **Version 4** (Mod Master 0.2.0): story and cutscenes: `KeepProgress`, `ProgressChanges`, `MarkProgress`,
  `ExpectProgress`, `PlayEvent`, `Talk`, `StoryLog`, `PlaceNpc`, `SetFriendship`, `SetDate`, `SetClock`,
  `SetWeather`, `RecordEvent`, `ExportLocation`; the cutscene lab (`mm_cutscene`, `mm_export_map`).
- **Version 3**: rendering (`Render`, `RenderWorld`, `RenderMenu`, `Capture`, `CaptureFrames`, pictures and baselines).
- **Version 2**: fights, dials, days and screenshots.
- **Version 1**: scenarios, checks, waits and arguments.
