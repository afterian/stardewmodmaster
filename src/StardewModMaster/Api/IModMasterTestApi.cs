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
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;

namespace StardewModMaster.Api;

/// <summary>Mod Master's play-test tool, as one mod sees it (each mod gets its own copy, which knows who called).</summary>
public interface IModMasterTestApi
{
    /// <summary>5 for this version (1: the first; 2 added Bot, SetDials, FightJson, LastFightJson, NewDay, Screenshot; 3 added rendering: Render, RenderWorld, RenderMenu, Capture, CaptureFrames, Captured, CapturedFrames, ScreenArea, UiArea, LoadImage, MatchesBaseline, and IRenderImage / IRenderDiff; 4 added story and cutscene testing: KeepProgress, ProgressChanges, MarkProgress, ExpectProgress, PlayEvent, Talk, StoryLog, PlaceNpc, SetFriendship, SetDate, SetClock, SetWeather, RecordEvent, ExportLocation; 5 added Combat lab entries: AddTool, AddTestBoss). Check it before using a member added later.</summary>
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

    // ---- Added in API version 5: your own entries in the Combat lab (Debug tools on) ----

    /// <summary>
    /// Adds a button to the Combat lab in Mod Master's settings (shown while Debug tools is on), under Mod Master's own.
    /// <paramref name="run"/> runs when it's pressed, with the settings menu already closed. A second call with the same
    /// label replaces the button.
    /// </summary>
    void AddTool(string label, string tooltip, Action run);

    /// <summary>
    /// Adds your boss fight to the Combat lab's "Boss to test" picker, after Stardew Baddies' bosses, as
    /// "<paramref name="name"/> (your mod's name)". With it picked, "Fight the chosen boss" heals the player and calls
    /// <paramref name="fight"/> (take them to your arena and start it); "Spawn the chosen boss next to me" calls
    /// <paramref name="spawnHere"/>, or says the fight has its own arena when that's null. <paramref name="id"/> is yours:
    /// lower case, digits and dashes ("hollow-wolf"); it's filed as "prefix:id". A second call with the same id replaces it.
    /// </summary>
    void AddTestBoss(string id, string name, Action fight, Action? spawnHere = null);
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

    // ---- Added in API version 3: rendering, to see and check the actual pixels your mod draws ----

    /// <summary>
    /// Runs your draw code now, with the game's own SpriteBatch (already begun: deferred, alpha blend, point clamp, the
    /// way the game draws), into an offscreen picture <paramref name="width"/> x <paramref name="height"/> cleared to
    /// <paramref name="background"/> (transparent if left out). Position 0, 0 is the picture's top-left. Your code may
    /// End and Begin the batch again, as the game's draw code does; Mod Master ends it and puts the game's render target
    /// and viewport back afterwards, even if your code throws. No wait, nothing on screen changes. At most 4096 x 4096.
    /// </summary>
    IRenderImage Render(int width, int height, Action<SpriteBatch> draw, Color background = default);

    /// <summary>
    /// Like <see cref="Render"/>, but the game's viewport is moved so <paramref name="worldArea"/> (world pixels: a tile
    /// is 64) fills the picture: anything that draws itself at a world position through <c>Game1.GlobalToLocal</c>
    /// (a TemporaryAnimatedSprite, a projectile, a monster, your mod's effect) lands in it, without the map, HUD or
    /// anything else. One world pixel is one picture pixel (the game's zoom isn't applied).
    /// <c>t.RenderWorld(new Rectangle(x * 64, y * 64, 3 * 64, 3 * 64), b => mySprite.draw(b));</c>
    /// </summary>
    IRenderImage RenderWorld(Rectangle worldArea, Action<SpriteBatch> draw, Color background = default);

    /// <summary>
    /// Draws a menu with its own <c>draw</c> code in UI mode (as the game does, at the player's UI scale) into an
    /// offscreen picture the size of the UI screen, then crops it to what the menu drew. The background dimming and the
    /// mouse cursor are left out. The menu doesn't need to be open.
    /// </summary>
    IRenderImage RenderMenu(IClickableMenu menu, Color background = default);

    /// <summary>
    /// Captures the next frame the game draws, as the player sees it, and keeps it as <paramref name="name"/> (read it
    /// with <see cref="Captured"/>; it's also saved as capture-&lt;name&gt;.png in files/&lt;scenario&gt;/).
    /// <paramref name="area"/>: window pixels to keep (left out: the whole window; see <see cref="ScreenArea"/> and
    /// <see cref="UiArea"/>). <paramref name="layer"/>: "all" (world, HUD and menus), "world" (without the HUD and
    /// menus) or "ui" (only the HUD and menus, transparent elsewhere). Yield it:
    /// <c>yield return t.Capture("hit flash", t.ScreenArea(boss.Tile, 3, 3));</c>
    /// </summary>
    object Capture(string name, Rectangle area = default, string layer = "all");

    /// <summary>
    /// Captures <paramref name="frames"/> frames (at most 120), one every <paramref name="everyTicks"/> ticks, as
    /// <see cref="Capture"/> does, so you can see an effect play out. Read frame i with <c>Captured(name, i)</c>; all of
    /// them are saved side by side in capture-&lt;name&gt;.png. Yield it.
    /// </summary>
    object CaptureFrames(string name, int frames, int everyTicks = 1, Rectangle area = default, string layer = "all");

    /// <summary>A frame <see cref="Capture"/> or <see cref="CaptureFrames"/> kept in this scenario (frame 0 = the first), or null.</summary>
    IRenderImage? Captured(string name, int frame = 0);

    /// <summary>How many frames are kept under <paramref name="name"/> in this scenario (0 if none).</summary>
    int CapturedFrames(string name);

    /// <summary>Where tiles are in the window now, in window pixels (the game's zoom and the viewport applied): for <see cref="Capture"/>'s area.</summary>
    Rectangle ScreenArea(Vector2 tile, int widthTiles = 1, int heightTiles = 1);

    /// <summary>A rectangle in UI coordinates (a menu's xPositionOnScreen, yPositionOnScreen, width, height) in window pixels (the UI scale applied).</summary>
    Rectangle UiArea(Rectangle uiArea);

    /// <summary>Reads a PNG: a path relative to your mod's folder, or a full path. Null (and a log line) if it isn't there or can't be read.</summary>
    IRenderImage? LoadImage(string path);

    /// <summary>
    /// Checks a picture against a baseline PNG you keep in your mod's folder (<paramref name="baseline"/>, relative to it,
    /// e.g. "baselines/hp-bar.png"). It matches if both are the same size and at most <paramref name="maxChangedPercent"/>
    /// percent of the pixels differ by more than <paramref name="tolerance"/> in a channel (0-255). Records a check
    /// ("looks like baselines/hp-bar.png") and returns whether it passed. The picture is saved in the run's files as
    /// &lt;name&gt;.actual.png; when it doesn't match, also &lt;name&gt;.expected.png and &lt;name&gt;.diff.png (changes in magenta).
    /// No baseline yet: the check fails and says so. Run with the argument <c>baselines=record</c> to write the picture
    /// as the baseline (then copy it into your mod's source so it ships with the mod).
    /// </summary>
    bool MatchesBaseline(IRenderImage image, string baseline, double maxChangedPercent = 0, int tolerance = 8);

    // ---- Added in API version 4: story and cutscene testing (see docs/test-api.md) ----

    /// <summary>
    /// Keeps the player's progress (events seen, mail, mailbox, tomorrow's mail, quests, friendship, conversation
    /// topics, answered questions, trigger actions, modData) and puts it all back when the scenario ends, however it
    /// ends. PlayEvent, Talk and SetFriendship turn it on by themselves. Calling it twice does nothing.
    /// </summary>
    void KeepProgress();

    /// <summary>
    /// What changed in the player's progress since the scenario started (or since <see cref="MarkProgress"/>), as a
    /// JSON array, oldest first: [{kind, key, change, from, to, tick, during, how}] ("[]" when nothing changed). Kinds:
    /// event, mail, mailbox, mailTomorrow, quest, friendship, dialogueEvent, answered, trigger, modData, item.
    /// </summary>
    string ProgressChanges();

    /// <summary>Starts a new baseline for <see cref="ProgressChanges"/> and <see cref="ExpectProgress"/> (not for what KeepProgress puts back).</summary>
    void MarkProgress();

    /// <summary>
    /// Records one check: exactly these changes since the baseline, among keys that start with <paramref name="prefix"/>.
    /// <paramref name="expected"/> is comma-separated: "+event {mod}_E1, +mail {mod}_Note, quest 12 completed,
    /// friendship Abigail +80, friendship Abigail &gt;= +50, +item (O){mod}_Tuft, +modData {mod}/step". {mod} is your mod's
    /// unique ID; "" means nothing changed. A failure lists what's missing and what wasn't expected.
    /// </summary>
    bool ExpectProgress(string expected, string prefix = "");

    /// <summary>
    /// Plays the current event (or the one about to start) to its end like a player: clicks each dialogue box once it
    /// has typed out, answers questions from <paramref name="answers"/> ("2,~fur,#SA_Ask,*": by number from 1, by words
    /// in the choice, by response key, or the first), or with <paramref name="skip"/> clicks the game's own skip button.
    /// Records the checks "event &lt;id&gt; ended" and "event &lt;id&gt; ran without script errors". Yield every step.
    /// </summary>
    IEnumerable<object?> PlayEvent(string answers = "", bool skip = false, int timeoutTicks = 3600);

    /// <summary>Talks to a villager the way a player does (they must be in the player's location) and clicks through what they say, answering questions as PlayEvent does. Yield every step.</summary>
    IEnumerable<object?> Talk(NPC npc, string answers = "");

    /// <summary>Every event and conversation in this scenario, as JSON {events: [...], talks: [...]}: commands, lines, questions and answers, script errors, and how each ended (docs/test-api.md).</summary>
    string StoryLog();

    /// <summary>Puts a villager on a tile and holds them there (schedule paused) until the scenario ends, when they go back to their day.</summary>
    void PlaceNpc(NPC npc, GameLocation location, Vector2 tile, int facing);

    /// <summary>Sets friendship points with a villager (250 a heart, 0 to 3500). Put back when the scenario ends.</summary>
    void SetFriendship(NPC npc, int points);

    /// <summary>Jumps to a date ("spring", 14, 1) without running DayEnding or DayStarted. Launched sessions only. Put back when the scenario ends.</summary>
    void SetDate(string season, int day, int year);

    /// <summary>Moves the clock to a time (2000 = 8 PM). Forward runs every ten minutes the game's way, so every mod's TimeChanged runs. Launched only. Put back when the scenario ends. Yield every step.</summary>
    IEnumerable<object?> SetClock(int time);

    /// <summary>Today's weather here: sun, rain, storm, snow, wind or greenrain. Launched sessions only. Put back when the scenario ends.</summary>
    void SetWeather(string weather);

    /// <summary>
    /// Records the event that is playing (or the next one to start) until it ends, into one self-contained
    /// &lt;name&gt;.flipbook.html (watch it on a phone) and a &lt;name&gt;.sheet.png in files/&lt;scenario&gt;/. A frame every
    /// <paramref name="everyTicks"/> ticks; <paramref name="width"/> x <paramref name="height"/> resizes the window while
    /// it records (0 keeps it). Yield it, then play the event: <c>yield return t.RecordEvent("bus stop");</c>
    /// </summary>
    object RecordEvent(string name, int everyTicks = 6, int width = 0, int height = 0);

    /// <summary>
    /// Writes the location's walkable grid, warps, doors and action tiles as &lt;name&gt;.map.json (in the run's files,
    /// uploaded) and its map picture as &lt;name&gt;.map.png (kept on this PC only, in Mod Master's exports/maps/).
    /// Returns the JSON file's full path.
    /// </summary>
    string ExportLocation(GameLocation location, string name);
}

/// <summary>
/// A picture from the render API (API version 3): pixels as the game drew them (alpha premultiplied, as the game's
/// render targets hold them). Positions are from the top-left.
/// </summary>
public interface IRenderImage
{
    /// <summary>What it is ("render 64x64", "capture hit-flash #2", "menu ShopMenu", or the file it was loaded from).</summary>
    string Name { get; }

    int Width { get; }

    int Height { get; }

    /// <summary>One pixel (transparent outside the picture).</summary>
    Color GetPixel(int x, int y);

    /// <summary>Every pixel, row by row from the top-left (Width * Height of them).</summary>
    Color[] GetPixels();

    /// <summary>The smallest box holding every pixel that isn't <paramref name="background"/> (within <paramref name="tolerance"/>); empty if none.</summary>
    Rectangle Bounds(Color background = default, int tolerance = 0);

    /// <summary>How many pixels are <paramref name="color"/>, within <paramref name="tolerance"/> in every channel (0-255).</summary>
    int Count(Color color, int tolerance = 0);

    /// <summary>Percent of the picture (0-100) that isn't <paramref name="background"/>.</summary>
    double Coverage(Color background = default, int tolerance = 0);

    /// <summary>The average colour of the pixels that aren't <paramref name="background"/>.</summary>
    Color Average(Color background = default, int tolerance = 0);

    /// <summary>How many different colours it has.</summary>
    int DistinctColors();

    /// <summary>The part inside <paramref name="area"/> (clipped to the picture).</summary>
    IRenderImage Crop(Rectangle area);

    /// <summary>Resized without smoothing (as the game scales pixel art).</summary>
    IRenderImage Resize(int width, int height);

    /// <summary>This picture with <paramref name="other"/> to its right, <paramref name="gap"/> pixels apart (to build a strip of frames).</summary>
    IRenderImage Beside(IRenderImage other, int gap = 0);

    /// <summary>How this picture differs from <paramref name="expected"/>: a pixel counts as changed when a channel differs by more than <paramref name="tolerance"/>.</summary>
    IRenderDiff Compare(IRenderImage expected, int tolerance = 8);

    /// <summary>Saves it as a PNG in the run's files/&lt;scenario&gt;/ folder (listed in the result, uploaded with PC runs). Returns the file's full path.</summary>
    string Save(string caption);
}

/// <summary>How two pictures differ, from <see cref="IRenderImage.Compare"/> (API version 3).</summary>
public interface IRenderDiff
{
    /// <summary>False when the sizes differ (then every pixel counts as changed).</summary>
    bool SameSize { get; }

    int ChangedPixels { get; }

    /// <summary>Percent of the pixels (0-100) that changed.</summary>
    double ChangedPercent { get; }

    /// <summary>The biggest change in one channel of one pixel (0-255).</summary>
    int MaxDelta { get; }

    /// <summary>The smallest box holding every changed pixel (empty if none).</summary>
    Rectangle ChangedArea { get; }

    /// <summary>One line: "12 of 4096 pixels changed (0.293%), in 4x3 at (10, 22); biggest change 255/255, mean 0.7".</summary>
    string Summary { get; }

    /// <summary>Saves the changes as a PNG (changed pixels magenta over a faded copy of the expected picture) in the run's files. Returns its full path.</summary>
    string Save(string caption);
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
