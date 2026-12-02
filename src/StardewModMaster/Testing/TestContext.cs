using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;
using SObject = StardewValley.Object;

namespace StardewModMaster.Testing;

/// <summary>
/// What a scenario works with: a scratch location, the player, synthetic input and checks.
/// Everything goes through the same code paths a player's actions take: the game's placement,
/// tools and menus, and the mod's own handlers. Ported from Stardew Energistics' play-tester and
/// kept mod-neutral, so any tweak (or a pack mod moved in here) can use it.
/// </summary>
internal sealed partial class TestContext
{
    public const string LocationName = "afterian.StardewModMaster_SelfTest";
    public const int AreaWidth = 10;
    public const int AreaHeight = 6;

    /// <summary>
    /// The backpack slot used as "the hand": the last toolbar slot, so items that land in the first free
    /// slots (pick-ups) are never overwritten by what a scenario holds next.
    /// </summary>
    public const int HandSlot = 11;

    private readonly IMonitor monitor;
    private readonly List<CheckResult> results;
    private int stepNumber;

    public TestContext(IModHelper helper, IMonitor monitor, TestServices services, GameLocation location, Vector2 origin, bool throwaway, List<CheckResult> results)
    {
        Helper = helper;
        this.monitor = monitor;
        S = services;
        Loc = Scratch = location;
        Origin = ScratchOrigin = origin;
        Throwaway = throwaway;
        this.results = results;
        Input = new SyntheticInput(helper, services.InputHandlers.Concat(services.Registry.InputHandlers), this);
    }

    /// <summary>The run's arguments (SMM_SELFTEST_ARGS or the test API's Run), read with <see cref="Arg"/>.</summary>
    public PlayTestArgs Args { get; init; } = PlayTestArgs.None;

    /// <summary>Where <see cref="Attach"/> copies files (beside the report).</summary>
    public string FilesDir { get; init; } = "";

    /// <summary>Numbers scenarios recorded with <see cref="Metric"/>.</summary>
    public List<MetricResult> Metrics { get; } = new();

    /// <summary>Files scenarios kept with <see cref="Attach"/>, relative to the report's folder.</summary>
    public List<(string Scenario, string Path)> Files { get; } = new();

    /// <summary>Hears each start, step, check and end as it happens (the test API's onEvent). Never throws into the run.</summary>
    public Action<string>? Events { get; set; }

    public void Emit(string line)
    {
        if (Events == null)
            return;
        try
        {
            Events(line);
        }
        catch (Exception e)
        {
            monitor.Log($"[self-test] a play-test listener threw ({e.GetBaseException().Message}); it hears nothing more this run.", LogLevel.Warn);
            Events = null;
        }
    }

    public IModHelper Helper { get; }
    public TestServices S { get; }

    /// <summary>Where the scenario is working now: the scratch location, or a real one it visited.</summary>
    public GameLocation Loc { get; private set; }

    /// <summary>Top-left tile of the area being worked in (<see cref="T"/> is relative to it).</summary>
    public Vector2 Origin { get; private set; }

    public GameLocation Scratch { get; }
    public Vector2 ScratchOrigin { get; }

    /// <summary>True when the session is a throwaway (launched for the play-tester, never saved).</summary>
    public bool Throwaway { get; }

    public SyntheticInput Input { get; }
    public Screenshots? Shots { get; set; }

    /// <summary>True for slow runs: pause at each <see cref="Show"/> and take screenshots.</summary>
    public bool Slow { get; set; }

    /// <summary>The scenario now running (set by the runner).</summary>
    public string Scenario { get; set; } = "";

    public Farmer Player => Game1.player;

    /// <summary>Slow runs: pause and save a screenshot with this caption. Yield it: <c>yield return c.Show("...")</c>.</summary>
    public object? Show(string caption, int pauseTicks = 75, int settleTicks = 20)
    {
        if (!Slow)
            return null;
        Step("screenshot: " + caption);
        return new ShotStep(caption, settleTicks, pauseTicks);
    }

    // ---- Diagnostics ----

    /// <summary>The last few play-tester log lines, for the crash report.</summary>
    public Queue<string> Trail { get; } = new();

    /// <summary>The step now running (in the crash report and failed checks).</summary>
    public string LastStep { get; private set; } = "";

    /// <summary>Logs what the scenario is about to do, so a failure says where it happened.</summary>
    public void Step(string what)
    {
        LastStep = what;
        Log($"step {++stepNumber}: {what}", LogLevel.Debug);
        Emit($"STEP {Scenario}: {what}");
    }

    public void Log(string line, LogLevel level = LogLevel.Trace)
    {
        monitor.Log($"[self-test] {Scenario}: {line}", level);
        Trail.Enqueue($"{DateTime.Now:HH:mm:ss.fff} {line}");
        while (Trail.Count > 60)
            Trail.Dequeue();
    }

    /// <summary>Everything that decides whether the game takes a press: where the player is, menus, dialogue.</summary>
    public string State()
    {
        var held = Player.CurrentItem;
        return $"location={Game1.currentLocation?.NameOrUniqueName}, tile={Rel(Player.Tile)}, facing={Player.FacingDirection}, "
            + $"playerFree={Context.IsPlayerFree}, canMove={Player.CanMove}, menu={Game1.activeClickableMenu?.GetType().Name ?? "none"}, "
            + $"dialogueUp={Game1.dialogueUp}, event={Game1.eventUp}, warping={Game1.isWarping}, fade={Game1.globalFade}, "
            + $"held={(held == null ? "nothing" : held.QualifiedItemId + " x" + held.Stack)}";
    }

    // ---- Checks ----

    public bool Check(string name, bool passed, string detail = "")
    {
        if (!passed)
            detail = (detail.Length > 0 ? detail + "; " : "") + $"during '{LastStep}'; {State()}";
        results.Add(new CheckResult(Scenario, name, passed, detail));
        Log($"{(passed ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " (" + detail + ")" : "")}", passed ? LogLevel.Trace : LogLevel.Warn);
        Emit(passed ? $"PASS {Scenario}: {name}" : $"FAIL {Scenario}: {name} - {detail}");
        return passed;
    }

    public bool CheckEqual<TValue>(string name, TValue expected, TValue actual)
    {
        bool ok = EqualityComparer<TValue>.Default.Equals(expected, actual);
        return Check(name, ok, $"expected {expected}, got {actual}");
    }

    /// <summary>A check whose failure makes the rest of the scenario meaningless.</summary>
    public void Require(string name, bool passed, string detail = "")
    {
        if (!Check(name, passed, detail))
            throw new ScenarioAbort($"stopped after failed check '{name}'");
    }

    /// <summary>Stops the scenario as skipped (it can't apply in this session).</summary>
    public void Skip(string why) => throw new ScenarioSkip(why);

    // ---- Combat lab dials, fights, new day, screenshots (test API version 2) ----

    private ModConfig? dialsBefore;
    private int screenshotCount;

    /// <summary>Sets the Combat lab dials for this scenario (Debug tools on); <see cref="RestoreAfterScenario"/> puts them back.</summary>
    public void SetDials(int bossHealth, int bossDamage, int monsterHealth, int monsterDamage)
    {
        var cfg = S.Config;
        if (dialsBefore == null)
        {
            dialsBefore = new ModConfig();
            dialsBefore.CopyFrom(cfg);
        }
        cfg.DebugTools = true;
        cfg.BossHealthPercent = bossHealth;
        cfg.BossDamagePercent = bossDamage;
        cfg.MonsterHealthPercent = monsterHealth;
        cfg.MonsterDamagePercent = monsterDamage;
        cfg.Normalize();
        Step($"combat dials: boss health {cfg.BossHealthPercent}%, boss damage {cfg.BossDamagePercent}%, monster health {cfg.MonsterHealthPercent}%, monster damage {cfg.MonsterDamagePercent}%");
        ApplyDialsHere();
    }

    /// <summary>Puts back what the scenario changed for the whole run: the Combat lab dials and Debug tools, and everything the story members (test API v4) changed. Called by the runner when a scenario ends, however it ends.</summary>
    public void RestoreAfterScenario()
    {
        screenshotCount = 0;
        ClearRenders();
        RestoreStory();
        if (dialsBefore == null)
            return;
        S.Config.CopyFrom(dialsBefore);
        dialsBefore = null;
        try
        {
            ApplyDialsHere();
        }
        catch (Exception e)
        {
            Log($"couldn't put the monsters back on their dials: {e.Message}", LogLevel.Warn);
        }
    }

    private void ApplyDialsHere()
    {
        if (Game1.currentLocation != null)
            S.Combat.ApplyHealthDials(Game1.currentLocation);
        if (Loc != Game1.currentLocation)
            S.Combat.ApplyHealthDials(Loc);
    }

    public string FightJson(Monster boss) => S.Combat.Current(boss)?.ToJson() ?? "";

    public string LastFightJson => S.Combat.Last?.ToJson() ?? "";

    /// <summary>A fight bot for this boss (test API: Bot).</summary>
    public FightBot Bot(Monster boss, string style, Func<IEnumerable<Point>>? danger = null)
    {
        if (boss == null)
            throw new ArgumentNullException(nameof(boss), "Bot needs the boss to fight.");
        var bot = new FightBot(FightBot.ParseStyle(style), danger: danger);
        Step($"{bot.Style} fight bot against {boss.Name}");
        return bot;
    }

    /// <summary>A screenshot into files/&lt;scenario&gt;/ on every run, optionally at a window size. Yield it.</summary>
    public object Screenshot(string caption, int width = 0, int height = 0)
    {
        string folder = Scenario.Replace(':', '_');
        string file = $"shot-{++screenshotCount:00}-{Screenshots.Slug(caption)}.png";
        Step($"screenshot{(width > 0 && height > 0 ? $" at {width}x{height}" : "")}: {caption}");
        Files.Add((Scenario, "files/" + folder + "/" + file));
        return new ShotStep(caption, SettleTicks: 2, PauseTicks: 0)
        {
            Folder = Path.Combine(FilesDir.Length > 0 ? FilesDir : Path.GetTempPath(), folder),
            FileName = file,
            Width = width > 0 && height > 0 ? width : 0,
            Height = width > 0 && height > 0 ? height : 0,
        };
    }

    /// <summary>
    /// The next day without saving (launched sessions only): every mod's DayEnding, the date one day on (season and year
    /// roll over), tomorrow's mail delivered, 6:00 AM, every mod's DayStarted. Yield every step.
    /// </summary>
    public IEnumerable<object?> NewDay()
    {
        if (!Throwaway)
            Skip("NewDay only runs in a session launched for the play-test (it moves the date; that session is never saved)");
        var before = Game1.Date;
        Step($"new day after {before.Localize()} (DayEnding, date, mail, DayStarted; never saved)");
        CloseMenu();
        RaiseSmapiEvent("DayEnding", "StardewModdingAPI.Events.DayEndingEventArgs");
        yield return Wait.Ticks(2);

        // The date, the way the game moves it overnight.
        Game1.stats.DaysPlayed++;
        Game1.dayOfMonth++;
        if (Game1.dayOfMonth > 28)
        {
            Game1.dayOfMonth = 1;
            if (Game1.season == Season.Winter)
            {
                Game1.season = Season.Spring;
                Game1.year++;
            }
            else
                Game1.season = (Season)((int)Game1.season + 1);
        }
        Game1.timeOfDay = 600;

        // Tomorrow's mail, as the game delivers it overnight ("%&NL&%" marks a flag with no letter).
        foreach (string mail in Player.mailForTomorrow.ToList())
        {
            if (mail.Contains("%&NL&%"))
                Player.mailReceived.Add(mail.Replace("%&NL&%", ""));
            else if (!Player.mailbox.Contains(mail))
                Player.mailbox.Add(mail);
        }
        Player.mailForTomorrow.Clear();
        Player.Stamina = Player.MaxStamina;

        RaiseSmapiEvent("DayStarted", "StardewModdingAPI.Events.DayStartedEventArgs");
        yield return Wait.Ticks(2);
        Log($"new day: {before.Localize()} -> {Game1.Date.Localize()}");
    }

    /// <summary>Raises one of SMAPI's events for every mod, the way SMAPI does (its event manager, by reflection).</summary>
    private void RaiseSmapiEvent(string name, string argsType)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var smapi = typeof(IModHelper).Assembly;
        var coreType = smapi.GetType("StardewModdingAPI.Framework.SCore") ?? throw new InvalidOperationException("SMAPI's core wasn't found (SMAPI changed?)");
        object core = coreType.GetProperty("Instance", all)?.GetValue(null) ?? throw new InvalidOperationException("SMAPI's core instance wasn't found");
        object events = coreType.GetField("EventManager", all)?.GetValue(core) ?? throw new InvalidOperationException("SMAPI's event manager wasn't found");
        object managed = events.GetType().GetField(name, all)?.GetValue(events) ?? throw new InvalidOperationException($"SMAPI has no {name} event");
        var type = smapi.GetType(argsType) ?? throw new InvalidOperationException($"SMAPI has no {argsType}");
        object args = Activator.CreateInstance(type, nonPublic: true)!;
        var raise = managed.GetType().GetMethod("Raise", all, null, new[] { type }, null) ?? throw new InvalidOperationException($"SMAPI's {name} can't be raised");
        Log($"raising {name} for every mod");
        raise.Invoke(managed, new[] { args });
    }

    /// <summary>A run argument for the scenario now running, or null.</summary>
    public string? Arg(string name) => Args.Get(Scenario, name);

    /// <summary>A number to keep with the result and compare between runs.</summary>
    public void Metric(string name, double value, string unit = "")
    {
        Metrics.Add(new MetricResult(Scenario, name, value, unit ?? ""));
        Log($"metric {name} = {value:0.###}{(string.IsNullOrEmpty(unit) ? "" : " " + unit)}");
        Emit($"METRIC {Scenario}: {name} = {value:0.###}{(string.IsNullOrEmpty(unit) ? "" : " " + unit)}");
    }

    /// <summary>Copies a file into the run's files folder (files/&lt;scenario&gt;/) so it's kept with the result.</summary>
    public void Attach(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                Log($"attach: no file at {path}", LogLevel.Warn);
                return;
            }
            string folder = Scenario.Replace(':', '_');
            string dir = Path.Combine(FilesDir.Length > 0 ? FilesDir : Path.GetTempPath(), folder);
            Directory.CreateDirectory(dir);
            string name = Path.GetFileName(path);
            File.Copy(path, Path.Combine(dir, name), overwrite: true);
            Files.Add((Scenario, "files/" + folder + "/" + name));
            Log($"attached {name}");
        }
        catch (Exception e)
        {
            Log($"attach {path} failed: {e.Message}", LogLevel.Warn);
        }
    }

    // ---- Area and player ----

    /// <summary>Empties the scratch area: objects, ground, animals, menus, HUD messages and the backpack.</summary>
    public void Reset()
    {
        CloseMenu();
        Loc = Scratch;
        Origin = ScratchOrigin;
        Loc.objects.Clear();
        Loc.debris.Clear();
        Loc.terrainFeatures.Clear();
        Loc.animals.Clear();
        Game1.hudMessages.Clear();
        ClearBackpack();
        StandAt(T(0, 2), Game1.up);
    }

    /// <summary>Closes any menu the way the game does, including dialogue boxes (which also lock the player).</summary>
    public void CloseMenu()
    {
        var menu = Game1.activeClickableMenu;
        if (menu is DialogueBox box)
            box.closeDialogue();
        else
            menu?.exitThisMenuNoSound();
        Game1.activeClickableMenu = null;
        Game1.dialogueUp = false;
        Player.CanMove = true;
    }

    public void ClearBackpack()
    {
        for (int i = 0; i < Player.Items.Count; i++)
            Player.Items[i] = null;
        Player.CurrentToolIndex = 0;
    }

    /// <summary>Tile at an offset from the area's top-left.</summary>
    public Vector2 T(int dx, int dy) => Origin + new Vector2(dx, dy);

    public string Rel(Vector2 tile) => $"({tile.X - Origin.X},{tile.Y - Origin.Y})";

    /// <summary>Moves the player onto a tile, facing a direction (Game1.up/down/left/right).</summary>
    public void StandAt(Vector2 tile, int facing)
    {
        Player.Position = tile * Game1.tileSize;
        Player.FacingDirection = facing;
        Player.Halt();
    }

    /// <summary>Stand on the free tile below (or beside) a target so it's in reach.</summary>
    public void StandBeside(Vector2 tile)
    {
        foreach (var (d, facing) in new[] { (new Vector2(0, 1), Game1.up), (new Vector2(-1, 0), Game1.right), (new Vector2(1, 0), Game1.left), (new Vector2(0, -1), Game1.down) })
        {
            var at = tile + d;
            if (!Loc.objects.ContainsKey(at) && Loc.isTilePassable(at))
            {
                StandAt(at, facing);
                return;
            }
        }
        StandAt(tile + new Vector2(0, 1), Game1.up);
    }

    /// <summary>Puts an item in the hand slot and selects it.</summary>
    public Item Hold(Item item)
    {
        Player.Items[HandSlot] = item;
        Player.CurrentToolIndex = HandSlot;
        return item;
    }

    public Item Hold(string qualifiedId, int count = 1) => Hold(ItemRegistry.Create(qualifiedId, count));

    public void HoldNothing()
    {
        Player.Items[HandSlot] = null;
        Player.CurrentToolIndex = HandSlot;
    }

    /// <summary>Adds items to the backpack outside the hand slot, as if picked up.</summary>
    public void Give(string qualifiedId, int count = 1)
    {
        bool wasEmpty = Player.Items[HandSlot] == null;
        Player.addItemToInventoryBool(ItemRegistry.Create(qualifiedId, count));
        if (!wasEmpty || Player.Items[HandSlot] is not { } landed)
            return;
        for (int i = 0; i < Player.Items.Count; i++)
        {
            if (i != HandSlot && Player.Items[i] == null)
            {
                Player.Items[i] = landed;
                Player.Items[HandSlot] = null;
                return;
            }
        }
    }

    /// <summary>How many of an item the player carries.</summary>
    public int Carried(string qualifiedId) => Player.Items.Where(i => i?.QualifiedItemId == qualifiedId).Sum(i => i!.Stack);

    // ---- Actions, through the real code paths ----

    /// <summary>Places an item on a tile the way the game does when the player uses it (Utility.tryToPlaceItem).</summary>
    public SObject? Place(string qualifiedId, Vector2 tile)
    {
        StandBeside(tile);
        var item = Hold(qualifiedId);
        bool placed = Utility.tryToPlaceItem(Loc, (SObject)item, (int)tile.X * Game1.tileSize + 32, (int)tile.Y * Game1.tileSize + 32);
        Check($"place {qualifiedId} at {Rel(tile)}", placed && Loc.objects.ContainsKey(tile), placed ? "" : "tryToPlaceItem returned false");
        return Loc.objects.TryGetValue(tile, out var obj) ? obj : null;
    }

    /// <summary>Hits a placed object with a tool the way the game's tool use does, until it comes off (at most 6 hits).</summary>
    public bool Break(Vector2 tile, Tool tool)
    {
        StandBeside(tile);
        Hold(tool);
        Player.Stamina = Player.MaxStamina;
        for (int hit = 0; hit < 6 && Loc.objects.ContainsKey(tile); hit++)
        {
            tool.DoFunction(Loc, (int)tile.X * Game1.tileSize + 32, (int)tile.Y * Game1.tileSize + 32, 1, Player);
            Player.Stamina = Player.MaxStamina;
        }
        return !Loc.objects.ContainsKey(tile);
    }

    /// <summary>The action button (right-click / controller A) on a tile, through the input handlers.</summary>
    public bool Action(Vector2 tile, bool mouse = true) =>
        mouse ? Input.Press(SButton.MouseRight, tile) : Input.Press(SButton.ControllerA, tile, Player.GetGrabTile(), mouse: false);

    /// <summary>Items lying on the ground in the current area's location.</summary>
    public List<Item> Debris() => Loc.debris.Where(d => d.item != null).Select(d => d.item).ToList();

    /// <summary>Clicks the centre of a rectangle in a menu, as the mouse (or the controller's A on a snapped cursor) does.</summary>
    public void Click(IClickableMenu menu, Rectangle at, bool right = false)
    {
        var p = at.Center;
        Step($"click {(right ? "right" : "left")} at {p.X},{p.Y} in {menu.GetType().Name}");
        if (right)
            menu.receiveRightClick(p.X, p.Y);
        else
            menu.receiveLeftClick(p.X, p.Y);
    }

    // ---- Going places and time ----

    /// <summary>
    /// Warps the player to a location and makes it the one the helpers work in.
    /// Yield every step: <c>foreach (var s in c.Visit(...)) yield return s;</c>
    /// </summary>
    public IEnumerable<object?> Visit(GameLocation location, Vector2 origin, Vector2? stand = null)
    {
        Step($"go to {location.NameOrUniqueName}");
        CloseMenu();
        var at = stand ?? origin + new Vector2(0, 1);
        Loc = location;
        Origin = origin;
        if (Game1.currentLocation != location)
        {
            var request = Game1.getLocationRequest(location.NameOrUniqueName, location.isStructure.Value);
            Game1.warpFarmer(request, (int)at.X, (int)at.Y, Game1.up);
            yield return Wait.Until(() => Game1.currentLocation == location && !Game1.isWarping && !Game1.globalFade && Context.IsPlayerFree,
                $"arrive at {location.NameOrUniqueName}", 900);
        }
        yield return Wait.Ticks(2);
        StandAt(at, Game1.up);
    }

    /// <summary>Back to the scratch room after visiting somewhere else.</summary>
    public IEnumerable<object?> GoHome() => Visit(Scratch, ScratchOrigin, ScratchOrigin + new Vector2(0, 2));

    /// <summary>
    /// Lets the game clock run ten-minute steps the game's own way, so every mod's TimeChanged handler runs.
    /// Keeps the clock before 10 PM so the player never passes out (which would save).
    /// </summary>
    public IEnumerable<object?> TimePasses(int tenMinutes = 1)
    {
        Step($"let {tenMinutes * 10} minutes pass on the game clock (from {Game1.timeOfDay})");
        for (int i = 0; i < tenMinutes; i++)
        {
            if (Game1.timeOfDay >= 2200)
            {
                Game1.timeOfDay = 600;
                yield return Wait.Ticks(2);
            }
            Game1.performTenMinuteClockUpdate();
            yield return Wait.Ticks(2); // SMAPI raises TimeChanged on the next tick
        }
    }

    /// <summary>The latest HUD message text.</summary>
    public string LastMessage() => Game1.hudMessages.Count > 0 ? Game1.hudMessages[^1].message ?? "" : "";
}
