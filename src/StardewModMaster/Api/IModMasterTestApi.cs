// Stardew Mod Master's test API: the play-test tool other mods use to run their own in-game tests.
//
// To use it from your mod, copy THIS FILE into your mod (change the namespace to yours; keep every name and signature
// as it is) and get the API in GameLaunched:
//
//     var tests = Helper.ModRegistry.GetApi<IModMasterTestApi>("afterian.StardewModMaster");
//
// Null means Mod Master isn't installed (or is too old): skip your tests, nothing else changes for players.
// SMAPI maps your copy onto Mod Master's by names, so your mod never references Mod Master's DLL.
// Mod Master only ever ADDS members here; an existing one never changes. See docs/test-api.md.
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;

namespace StardewModMaster.Api;

/// <summary>Mod Master's play-test tool, as one mod sees it (each mod gets its own copy, which knows who called).</summary>
public interface IModMasterTestApi
{
    /// <summary>2 for this version (1: the first; 2 added Bot, SetDials, FightJson, LastFightJson, NewDay, Screenshot). Check it before using a member added later.</summary>
    int ApiVersion { get; }

    /// <summary>The short name your scenarios are filed under: afterian.StardewMeow -> "meow", so "pet-cat" runs as "meow:pet-cat".</summary>
    string Prefix { get; }

    /// <summary>
    /// Adds one of your play-tests. <paramref name="id"/> is yours alone: lower case, digits and dashes ("pet-cat").
    /// <paramref name="run"/> is a coroutine: <c>yield return t.WaitTicks(30)</c> lets the game run between actions.
    /// <paramref name="launchedOnly"/>: changes the real world, so only runs in a session started by deploy\selftest.bat
    /// (never saved). <paramref name="onlyWhenNamed"/>: left out of "meow:*" and full runs; runs only when named.
    /// Returns false (and says why in the SMAPI log) if the id is bad or already taken.
    /// </summary>
    bool AddScenario(string id, string title, Func<IPlayTest, IEnumerable<object?>> run, bool launchedOnly = false, bool onlyWhenNamed = false);

    /// <summary>
    /// Lets <see cref="IPlayTest.Press"/> reach your mod: the object whose <c>OnButtonPressed(object? sender, ButtonPressedEventArgs e)</c>
    /// (and optionally <c>OnButtonReleased</c>) handles input. It may be private; Mod Master calls it by name.
    /// </summary>
    void AddInputHandler(object handler);

    /// <summary>Says which feature a scenario covers; the "coverage" check fails if a scenario named here doesn't exist.</summary>
    void AddCoverage(string feature, string what, string[] scenarioIds);

    /// <summary>
    /// Runs play-tests now, in a scratch room on the loaded save; the player's backpack and place are put back after.
    /// <paramref name="which"/>: "" or "*" = all of yours; else ids, comma-separated ("pet-cat,feed", or another
    /// mod's "baddies:*" or Mod Master's own "pack"). Your own ids may leave out your prefix.
    /// <paramref name="onEvent"/> hears each thing as it happens, one line each:
    /// "START meow:pet-cat", "STEP ...", "PASS ...", "FAIL meow:pet-cat: cat is petted - expected True, got False; ...",
    /// "CRASH meow:pet-cat: NullReferenceException ... (stack trace)", "END meow:pet-cat pass 2.4s".
    /// <paramref name="onDone"/> gets the whole result as JSON (schema in docs/test-api.md) when the run ends.
    /// <paramref name="args"/>: "name=value" pairs split by ';', read with <see cref="IPlayTest.Arg"/>.
    /// Returns "" if the run started, else why not ("load a save first", "a play-test is already running",
    /// "no scenario matches 'pet-kat'").
    /// </summary>
    string Run(string which = "", Action<string>? onDone = null, Action<string>? onEvent = null, string args = "");

    /// <summary>True while any play-test run is going.</summary>
    bool IsRunning { get; }

    /// <summary>The last finished run's result as JSON ("" before the first), whoever started it.</summary>
    string LastResultJson { get; }

    /// <summary>Every scenario id a run could pick, Mod Master's and every mod's ("meow:pet-cat", "pack", ...).</summary>
    string[] ListScenarios();
}

/// <summary>What a scenario works with: checks, waits, and helpers that act through the game's own code paths.</summary>
public interface IPlayTest
{
    // ---- About the run ----

    /// <summary>The full id of the scenario now running ("meow:pet-cat").</summary>
    string Scenario { get; }

    /// <summary>True in a session launched by deploy\selftest.bat: a throwaway save that is never written.</summary>
    bool Launched { get; }

    /// <summary>True on slow runs (screenshots at each <see cref="Show"/>).</summary>
    bool Slow { get; }

    /// <summary>A run argument for this scenario (see <see cref="IModMasterTestApi.Run"/>), or null if not given.</summary>
    string? Arg(string name);

    // ---- Checks and results ----

    /// <summary>Names what the scenario does next, so a failure says where it happened.</summary>
    void Step(string what);

    /// <summary>A line in the SMAPI log and the crash notes.</summary>
    void Log(string line);

    /// <summary>Records a check. A failed one gets the step and the player/menu state added to its detail.</summary>
    bool Check(string name, bool passed, string detail = "");

    /// <summary>A check whose failure ends the scenario (the rest of it would be meaningless).</summary>
    void Require(string name, bool passed, string detail = "");

    /// <summary>Ends the scenario as skipped: it can't apply here (say why).</summary>
    void Skip(string why);

    /// <summary>A number to keep and compare between runs (kill time, items made per day). Shown in the result.</summary>
    void Metric(string name, double value, string unit = "");

    /// <summary>Keeps a file with the result (copied into the run's files folder, uploaded with PC runs).</summary>
    void Attach(string path);

    /// <summary>Everything that decides whether the game takes a press: location, tile, menus, dialogue, held item.</summary>
    string State();

    // ---- Waits: yield them from the scenario ----

    /// <summary>Let the game run this many ticks (60 a second): <c>yield return t.WaitTicks(60);</c></summary>
    object WaitTicks(int ticks);

    /// <summary>Wait until the condition is true; fails the scenario after <paramref name="timeoutTicks"/>.</summary>
    object WaitUntil(Func<bool> condition, string what, int timeoutTicks = 600);

    /// <summary>Slow runs: pause and take a screenshot with this caption (null, so no pause, otherwise). Yield it.</summary>
    object? Show(string caption);

    // ---- The world, through the game's own code paths ----

    /// <summary>Where the scenario works now: the scratch room, or the location it last visited.</summary>
    GameLocation Location { get; }

    /// <summary>A tile relative to the work area's top-left (the scratch room's free area is 10 x 6 tiles).</summary>
    Vector2 Tile(int dx, int dy);

    /// <summary>Empties the scratch area (objects, ground, animals), closes menus and clears the backpack.</summary>
    void Reset();

    /// <summary>Closes any menu or dialogue the way the game does.</summary>
    void CloseMenu();

    void ClearBackpack();

    /// <summary>Puts the player on a tile facing a direction (0 up, 1 right, 2 down, 3 left).</summary>
    void StandAt(Vector2 tile, int facing);

    /// <summary>Puts the player on a free tile next to a target, facing it.</summary>
    void StandBeside(Vector2 tile);

    /// <summary>Puts an item in the hand slot and selects it.</summary>
    Item Hold(string qualifiedId, int count = 1);

    void HoldNothing();

    /// <summary>Adds items to the backpack outside the hand slot, as if picked up.</summary>
    void Give(string qualifiedId, int count = 1);

    /// <summary>How many of an item the player carries.</summary>
    int Carried(string qualifiedId);

    /// <summary>Places an item the way the player does (Utility.tryToPlaceItem); checks it landed. Null if it didn't.</summary>
    StardewValley.Object? Place(string qualifiedId, Vector2 tile);

    /// <summary>Hits a placed object with a tool until it comes off (at most 6 hits). True if it came off.</summary>
    bool Break(Vector2 tile, Tool tool);

    /// <summary>The action button (right-click, or controller A with <paramref name="mouse"/> false) on a tile, through the input handlers.</summary>
    bool Action(Vector2 tile, bool mouse = true);

    /// <summary>Presses and releases a button at a tile through Mod Master's and every added input handler. True if one took it.</summary>
    bool Press(SButton button, Vector2 cursorTile, bool mouse = true);

    /// <summary>Clicks the centre of a rectangle in a menu.</summary>
    void Click(IClickableMenu menu, Rectangle at, bool right = false);

    /// <summary>The newest HUD message's text.</summary>
    string LastMessage();

    /// <summary>Warps to a location and works there (<paramref name="origin"/> = the new area's top-left). Yield every step.</summary>
    IEnumerable<object?> Visit(GameLocation location, Vector2 origin);

    /// <summary>Back to the scratch room. Yield every step.</summary>
    IEnumerable<object?> GoHome();

    /// <summary>Runs the game clock in ten-minute steps the game's own way (every mod's TimeChanged runs). Yield every step.</summary>
    IEnumerable<object?> TimePasses(int tenMinutes = 1);

    // ---- Added in API version 2 ----

    /// <summary>
    /// A fight bot that plays against <paramref name="boss"/> like a person: walks at the player's real speed with the
    /// game's collisions and swings through the tool button. <paramref name="style"/>: "Dodger" (walks out of every danger
    /// zone, swings when the boss is open), "Statue" (never moves: takes every hit) or "Average" (late reactions, missed
    /// swings). <paramref name="danger"/>: the tiles the boss's current attack will hit, asked every tick; null reads
    /// Stardew Baddies' ZoneTiles tag. Call <see cref="IFightBot.Tick"/> once per tick. An unknown style throws an
    /// ArgumentException that lists the valid names.
    /// </summary>
    IFightBot Bot(Monster boss, string style, Func<IEnumerable<Point>>? danger = null);

    /// <summary>
    /// Sets the Combat lab dials (percent of normal): boss health, boss damage to you, monster health, monster damage to you.
    /// Turns Debug tools on for this scenario; every dial and Debug tools go back as they were when the scenario ends, even
    /// if it fails or crashes. Health dials apply to live monsters at once.
    /// </summary>
    void SetDials(int bossHealth, int bossDamage, int monsterHealth, int monsterDamage);

    /// <summary>
    /// The fight so far with this boss as JSON ("" if no fight is going): bossId, bossName, result, seconds, damageDealt,
    /// hitsLanded, damageTaken, dials, hitsByAttack [{attack, count, raw, taken, blocked}], hits [...]. Needs Debug tools
    /// (SetDials turns it on).
    /// </summary>
    string FightJson(Monster boss);

    /// <summary>The last finished boss fight as JSON, same shape as <see cref="FightJson"/> ("" before the first).</summary>
    string LastFightJson { get; }

    /// <summary>
    /// Moves to the next day without saving: every mod's DayEnding runs, the date moves one day (season and year roll
    /// over), tomorrow's mail is delivered, the clock goes to 6:00 AM, and every mod's DayStarted runs. The save file is
    /// never written. Only in a launched session (the scenario is skipped otherwise). Yield every step.
    /// </summary>
    IEnumerable<object?> NewDay();

    /// <summary>
    /// Saves a screenshot (world, HUD and menus) into the run's files/&lt;scenario&gt;/ folder on every run (it's listed in
    /// the result and uploaded with PC runs). No pause. <paramref name="width"/> x <paramref name="height"/> (e.g. 1280 x 800,
    /// the Steam Deck) resizes the game window for the shot and puts it back after; 0 keeps the window as it is.
    /// Yield it: <c>yield return t.Screenshot("boss at half health", 1280, 800);</c>
    /// </summary>
    object Screenshot(string caption, int width = 0, int height = 0);
}

/// <summary>A fight bot from <see cref="IPlayTest.Bot"/> (API version 2).</summary>
public interface IFightBot
{
    /// <summary>Dodger, Statue or Average.</summary>
    string Style { get; }

    /// <summary>Plays one tick. Call it once per update tick while the fight goes (e.g. in a loop with <c>yield return t.WaitTicks(1)</c>).</summary>
    void Tick();

    /// <summary>What the bot did on the last tick ("dodging to (12, 8)", "swinging", ...).</summary>
    string Doing { get; }

    /// <summary>Swings made.</summary>
    int Swings { get; }

    /// <summary>Ticks spent standing in a danger zone.</summary>
    int TicksInDanger { get; }

    /// <summary>The boss's attack ids, in the order they started (read from Baddies' Attack tag).</summary>
    string[] AttacksSeen { get; }
}
