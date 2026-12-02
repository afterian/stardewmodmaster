using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModMaster.Api;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Monsters;

namespace StardewModMaster.Testing;

/// <summary>
/// The test API one mod gets from <c>ModEntry.GetApi(IModInfo)</c>: it adds that mod's scenarios under its prefix
/// and runs play-tests for it. Public members only, so SMAPI can map the mod's copy of the interface onto it.
/// <para>Every class a mod reaches through the API (this one, <see cref="PlayTestAdapter"/>, <see cref="FightBotHandle"/>,
/// <see cref="RenderImage"/>, <see cref="RenderDiff"/>) must be public: SMAPI's proxies check access levels, so a call
/// into an internal class fails with a MethodAccessException (tests/proxy-check shows it).</para>
/// </summary>
public sealed class ModMasterTestApi : IModMasterTestApi
{
    private readonly IManifest caller;
    private readonly ScenarioRegistry registry;
    private readonly TestRunner runner;
    private readonly IMonitor monitor;

    internal ModMasterTestApi(IManifest caller, ScenarioRegistry registry, TestRunner runner, IMonitor monitor)
    {
        this.caller = caller;
        this.registry = registry;
        this.runner = runner;
        this.monitor = monitor;
        Prefix = PlayTestIds.PrefixFor(caller.UniqueID);
    }

    public int ApiVersion => 5;

    public string Prefix { get; }

    public bool AddScenario(string id, string title, Func<IPlayTest, IEnumerable<object?>> run, bool launchedOnly = false, bool onlyWhenNamed = false)
    {
        if (run == null)
        {
            monitor.Log($"{caller.Name} tried to add play-test '{id}' without a scenario to run.", LogLevel.Error);
            return false;
        }
        // Accept "meow:pet-cat" from Meow itself too.
        if (id != null && id.StartsWith(Prefix + ":", StringComparison.OrdinalIgnoreCase))
            id = id[(Prefix.Length + 1)..];
        string? refused = registry.Add(caller.UniqueID, Prefix, id ?? "", title, c => run(new PlayTestAdapter(c)), launchedOnly, onlyWhenNamed);
        if (refused != null)
        {
            monitor.Log($"{caller.Name}'s play-test wasn't added: {refused}", LogLevel.Error);
            return false;
        }
        monitor.Log($"{caller.Name} added play-test {Prefix}:{id}.", LogLevel.Trace);
        return true;
    }

    public void AddInputHandler(object handler)
    {
        if (handler.GetType().GetMethod("OnButtonPressed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) == null)
        {
            monitor.Log($"{caller.Name}'s input handler {handler.GetType().Name} has no OnButtonPressed method; play-test presses won't reach it.", LogLevel.Error);
            return;
        }
        registry.AddInputHandler(handler);
    }

    public void AddCoverage(string feature, string what, string[] scenarioIds) =>
        registry.AddCoverage(caller.UniqueID, feature, what, (scenarioIds ?? Array.Empty<string>()).Select(Qualify).ToArray());

    public string Run(string which = "", Action<string>? onDone = null, Action<string>? onEvent = null, string args = "")
    {
        var selector = ScenarioSelector.From(ScenarioSelector.Parse(string.IsNullOrWhiteSpace(which) ? Prefix + ":*" : which).Patterns.Select(Qualify));
        return runner.StartFor(caller.Name, selector, PlayTestArgs.Parse(args), onDone, onEvent) ?? "";
    }

    public bool IsRunning => runner.Running;

    public string LastResultJson => runner.LastResultJson;

    public string[] ListScenarios() => registry.All.Select(s => s.Id).ToArray();

    public void AddTool(string label, string tooltip, Action run)
    {
        if (string.IsNullOrWhiteSpace(label) || run == null)
        {
            monitor.Log($"{caller.Name} tried to add a Combat lab button without a label or an action.", LogLevel.Error);
            return;
        }
        ModBossFights.AddTool(label, tooltip ?? "", () =>
        {
            try
            {
                run();
            }
            catch (Exception ex)
            {
                monitor.Log($"{caller.Name}'s button '{label}' failed: {ex}", LogLevel.Error);
            }
        });
        monitor.Log($"{caller.Name} added the Combat lab button '{label}'.", LogLevel.Trace);
    }

    public void AddTestBoss(string id, string name, Action fight, Action? spawnHere = null)
    {
        if (id != null && id.StartsWith(Prefix + ":", StringComparison.OrdinalIgnoreCase))
            id = id[(Prefix.Length + 1)..];
        if (string.IsNullOrWhiteSpace(id) || !PlayTestIds.IsValidLocal(id) || fight == null)
        {
            monitor.Log($"{caller.Name}'s test boss '{id}' wasn't added: it needs an id (lower case, digits, dashes) and a fight to start.", LogLevel.Error);
            return;
        }
        ModBossFights.Add(PlayTestIds.Full(Prefix, id), string.IsNullOrWhiteSpace(name) ? id : name, caller.Name, fight, spawnHere);
        monitor.Log($"{caller.Name} added {name} to the Combat lab's boss picker.", LogLevel.Trace);
    }

    /// <summary>"pet-cat" -> "meow:pet-cat" (and "mine-*" -> "meow:mine-*") when it names Meow's and nothing else's; "*" -> "meow:*".</summary>
    private string Qualify(string id)
    {
        id = id.Trim().ToLowerInvariant();
        if (id == "*")
            return Prefix + ":*";
        if (id.Contains(':') || registry.All.Any(s => ScenarioSelector.Matches(id, s.Id)))
            return id;
        string mine = PlayTestIds.Full(Prefix, id);
        return registry.All.Any(s => ScenarioSelector.Matches(mine, s.Id)) ? mine : id;
    }
}

/// <summary>A mod's view of the scenario context (<see cref="IPlayTest"/>) over Mod Master's own <see cref="TestContext"/>.</summary>
public sealed class PlayTestAdapter : IPlayTest
{
    private readonly TestContext c;

    internal PlayTestAdapter(TestContext context) => c = context;

    public string Scenario => c.Scenario;
    public bool Launched => c.Throwaway;
    public bool Slow => c.Slow;
    public string? Arg(string name) => c.Arg(name);

    public void Step(string what) => c.Step(what);
    public void Log(string line) => c.Log(line, LogLevel.Debug);
    public bool Check(string name, bool passed, string detail = "") => c.Check(name, passed, detail ?? "");
    public void Require(string name, bool passed, string detail = "") => c.Require(name, passed, detail ?? "");
    public void Skip(string why) => c.Skip(why);
    public void Metric(string name, double value, string unit = "") => c.Metric(name, value, unit ?? "");
    public void Attach(string path) => c.Attach(path);
    public string State() => c.State();

    public object WaitTicks(int ticks) => Wait.Ticks(ticks);
    public object WaitUntil(Func<bool> condition, string what, int timeoutTicks = 600) => Wait.Until(condition, what, timeoutTicks);
    public object? Show(string caption) => c.Show(caption);

    public GameLocation Location => c.Loc;
    public Vector2 Tile(int dx, int dy) => c.T(dx, dy);
    public void Reset() => c.Reset();
    public void CloseMenu() => c.CloseMenu();
    public void ClearBackpack() => c.ClearBackpack();
    public void StandAt(Vector2 tile, int facing) => c.StandAt(tile, facing);
    public void StandBeside(Vector2 tile) => c.StandBeside(tile);
    public Item Hold(string qualifiedId, int count = 1) => c.Hold(qualifiedId, count);
    public void HoldNothing() => c.HoldNothing();
    public void Give(string qualifiedId, int count = 1) => c.Give(qualifiedId, count);
    public int Carried(string qualifiedId) => c.Carried(qualifiedId);
    public StardewValley.Object? Place(string qualifiedId, Vector2 tile) => c.Place(qualifiedId, tile);
    public bool Break(Vector2 tile, Tool tool) => c.Break(tile, tool);
    public bool Action(Vector2 tile, bool mouse = true) => c.Action(tile, mouse);
    public bool Press(SButton button, Vector2 cursorTile, bool mouse = true) => c.Input.Press(button, cursorTile, mouse ? null : c.Player.GetGrabTile(), mouse);
    public void Click(IClickableMenu menu, Rectangle at, bool right = false) => c.Click(menu, at, right);
    public string LastMessage() => c.LastMessage();
    public IEnumerable<object?> Visit(GameLocation location, Vector2 origin) => c.Visit(location, origin);
    public IEnumerable<object?> GoHome() => c.GoHome();
    public IEnumerable<object?> TimePasses(int tenMinutes = 1) => c.TimePasses(tenMinutes);

    // API version 2
    public IFightBot Bot(Monster boss, string style, Func<IEnumerable<Point>>? danger = null) => new FightBotHandle(c.Bot(boss, style, danger), boss);
    public void SetDials(int bossHealth, int bossDamage, int monsterHealth, int monsterDamage) => c.SetDials(bossHealth, bossDamage, monsterHealth, monsterDamage);
    public string FightJson(Monster boss) => c.FightJson(boss);
    public string LastFightJson => c.LastFightJson;
    public IEnumerable<object?> NewDay() => c.NewDay();
    public object Screenshot(string caption, int width = 0, int height = 0) => c.Screenshot(caption, width, height);

    // API version 3: rendering
    public IRenderImage Render(int width, int height, Action<SpriteBatch> draw, Color background = default) => c.Render(width, height, draw, background);
    public IRenderImage RenderWorld(Rectangle worldArea, Action<SpriteBatch> draw, Color background = default) => c.RenderWorld(worldArea, draw, background);
    public IRenderImage RenderMenu(IClickableMenu menu, Color background = default) => c.RenderMenu(menu, background);
    public object Capture(string name, Rectangle area = default, string layer = "all") => c.Capture(name, 1, 1, area, layer);
    public object CaptureFrames(string name, int frames, int everyTicks = 1, Rectangle area = default, string layer = "all") => c.Capture(name, frames, everyTicks, area, layer);
    public IRenderImage? Captured(string name, int frame = 0) => c.Captured(name, frame);
    public int CapturedFrames(string name) => c.CapturedFrames(name);
    public Rectangle ScreenArea(Vector2 tile, int widthTiles = 1, int heightTiles = 1) => c.ScreenArea(tile, widthTiles, heightTiles);
    public Rectangle UiArea(Rectangle uiArea) => c.UiArea(uiArea);
    public IRenderImage? LoadImage(string path) => c.LoadImage(path);
    public bool MatchesBaseline(IRenderImage image, string baseline, double maxChangedPercent = 0, int tolerance = 8) => c.MatchesBaseline(image, baseline, maxChangedPercent, tolerance);

    // API version 4: story and cutscene testing
    public void KeepProgress() => c.KeepProgress();
    public string ProgressChanges() => c.ProgressChanges();
    public void MarkProgress() => c.MarkProgress();
    public bool ExpectProgress(string expected, string prefix = "") => c.ExpectProgress(expected, prefix);
    public IEnumerable<object?> PlayEvent(string answers = "", bool skip = false, int timeoutTicks = 3600) => c.PlayEvent(answers ?? "", skip, timeoutTicks);
    public IEnumerable<object?> Talk(NPC npc, string answers = "") => c.Talk(npc, answers ?? "");
    public string StoryLog() => c.Story.ToJson();
    public void PlaceNpc(NPC npc, GameLocation location, Vector2 tile, int facing) => c.PlaceNpc(npc, location, tile, facing);
    public void SetFriendship(NPC npc, int points) => c.SetFriendship(npc, points);
    public void SetDate(string season, int day, int year) => c.SetDate(season, day, year);
    public IEnumerable<object?> SetClock(int time) => c.SetClock(time);
    public void SetWeather(string weather) => c.SetWeather(weather);
    public object RecordEvent(string name, int everyTicks = 6, int width = 0, int height = 0) => c.RecordEvent(name, everyTicks, width, height);
    public string ExportLocation(GameLocation location, string name) => c.ExportLocation(location, name);
}

/// <summary>A fight bot as a mod sees it (<see cref="IFightBot"/>), bound to its boss.</summary>
public sealed class FightBotHandle : IFightBot
{
    private readonly FightBot bot;
    private readonly Monster boss;

    internal FightBotHandle(FightBot bot, Monster boss)
    {
        this.bot = bot;
        this.boss = boss;
    }

    public string Style => bot.Style;
    public void Tick() => bot.Tick(boss);
    public string Doing => bot.Doing;
    public int Swings => bot.Swings;
    public int TicksInDanger => bot.TicksInDanger;
    public string[] AttacksSeen => bot.AttacksSeen.ToArray();
}
