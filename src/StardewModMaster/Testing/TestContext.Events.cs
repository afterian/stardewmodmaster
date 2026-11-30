using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModMaster.Core.Story;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;

namespace StardewModMaster.Testing;

/// <summary>
/// Cutscenes, dialogue, time and villagers (test API version 4, group B): play an event like a player (answering or
/// skipping), talk to a villager, place one, set friendship, the date, the clock and the weather. Everything changed is
/// put back when the scenario ends (<see cref="OnEnd"/>).
/// </summary>
internal sealed partial class TestContext
{
    private static readonly MethodInfo? SkipBounds = typeof(Event).GetMethod("skipBounds", BindingFlags.Instance | BindingFlags.NonPublic);
    private readonly Dictionary<NPC, bool> placed = new();

    /// <summary>Plays the event up now (or the one about to start) to its end like a player. Yield every step.</summary>
    public IEnumerable<object?> PlayEvent(string answers, bool skip, int timeoutTicks)
    {
        RequireHost("PlayEvent");
        KeepProgress(auto: true);
        var queue = ParseAnswers(answers);
        Step($"play the event{(skip ? ", skipping it" : "")}{(queue.Remaining > 0 ? $", answers \"{answers}\"" : "")}");
        int waited = 0;
        while (!(Game1.eventUp && Game1.CurrentEvent != null))
        {
            if (++waited > 120)
                StoryRequire("an event is playing", false, "no event started within 2 seconds");
            yield return Wait.Ticks(1);
        }
        foreach (object? step in PlayEvents(queue, skip, Math.Max(60, timeoutTicks)))
            yield return step;
        StoryCheck("every answer was used", queue.Remaining == 0, $"left over: {string.Join(", ", queue.Left.Select(a => a.Raw))}");
    }

    private AnswerQueue ParseAnswers(string answers)
    {
        try
        {
            return AnswerQueue.Parse(answers);
        }
        catch (FormatException e)
        {
            StoryRequire("answers can be read", false, e.Message);
            throw;
        }
    }

    /// <summary>Plays events one after another while they keep starting (a follow-up event in the end behaviours).</summary>
    private IEnumerable<object?> PlayEvents(AnswerQueue queue, bool skip, int timeoutTicks)
    {
        while (Game1.eventUp && Game1.CurrentEvent is { } ev)
        {
            string id = ev.id ?? "";
            long startTick = StoryWatch.Tick;
            foreach (object? step in PlayOne(ev, queue, skip, timeoutTicks))
                yield return step;
            var entry = Story.Entries.LastOrDefault(e => e.Kind == "event" && e.Id == id);
            StoryCheck($"event {id} ended", true);
            var errors = entry?.Errors ?? new List<StoryError>();
            StoryCheck($"event {id} ran without script errors", errors.Count == 0, string.Join(" | ", errors.Select(e => $"command {e.CommandIndex} ({e.CommandText}): {e.Message}")));
            Metric($"event {id} length", Math.Round((StoryWatch.Tick - startTick) / 60.0, 2), "s");

            // A follow-up event often starts a few ticks after the first ends.
            for (int i = 0; i < 20 && !(Game1.eventUp && Game1.CurrentEvent != null); i++)
                yield return Wait.Ticks(1);
            skip = false;
        }
    }

    private IEnumerable<object?> PlayOne(Event ev, AnswerQueue queue, bool skip, int timeoutTicks)
    {
        string id = ev.id ?? "";
        int ticks = 0;
        bool skipClicked = false;
        int skippableWait = 0;
        var reader = new BoxReader(this, queue);
        while (!EventOver(ev))
        {
            if (++ticks > timeoutTicks)
                StoryRequire($"event {id} ended", false, $"still playing after {timeoutTicks} ticks ({timeoutTicks / 60.0:0.#} s)");

            if (skip && !skipClicked && Game1.CurrentEvent == ev && Game1.eventUp)
            {
                if (!ev.skippable)
                {
                    if (++skippableWait > 120)
                        StoryRequire($"event {id} can be skipped", false, "the event isn't skippable");
                }
                else
                {
                    ClickSkip(ev);
                    skipClicked = true;
                    StoryCheck($"event {id} can be skipped", ev.skipped, "the skip click didn't skip it");
                }
            }

            var menu = Game1.activeClickableMenu;
            if (menu is DialogueBox box)
                reader.Tick(box);
            else if (menu is LetterViewerMenu letter)
            {
                Log($"reading a letter in event {id} ({letter.mailMessage.Count} page(s))");
                letter.page = Math.Max(0, letter.mailMessage.Count - 1);
                letter.exitThisMenu(playSound: false);
            }
            else if (menu != null)
                StoryRequire($"event {id} opened {menu.GetType().Name}", false, "PlayEvent can't handle this menu; play this part from the scenario instead");
            else if (Game1.CurrentEvent == ev && ev.playerControlSequence)
                StoryRequire($"event {id} needs the player to act", false, "the event handed control to the player (playerControl); PlayEvent leaves that to the scenario");
            yield return Wait.Ticks(1);
        }
    }

    /// <summary>The event is over and the player can move again: no event, no fade, no warp.</summary>
    private static bool EventOver(Event ev) =>
        Game1.CurrentEvent != ev && !Game1.eventUp && !Game1.globalFade && !Game1.isWarping && Game1.locationRequest == null && Game1.player.CanMove;

    /// <summary>Clicks the event's skip button where the game draws it, through the event's own click handling.</summary>
    private void ClickSkip(Event ev)
    {
        var bounds = SkipBounds?.Invoke(ev, null) as Rectangle? ?? Rectangle.Empty;
        Step($"click the skip button ({bounds.Center.X}, {bounds.Center.Y})");
        bool gamepad = Game1.options.gamepadControls;
        try
        {
            Game1.options.gamepadControls = false; // the skip button takes mouse clicks only when menus aren't snappy
            ev.receiveMouseClick(bounds.Center.X, bounds.Center.Y);
        }
        finally
        {
            Game1.options.gamepadControls = gamepad;
        }
    }

    /// <summary>Clicks through dialogue boxes like a player: waits until a box has typed out, then a short reading pause.</summary>
    private sealed class BoxReader
    {
        private readonly TestContext c;
        private readonly AnswerQueue queue;
        private DialogueBox? box;
        private string text = "";
        private int settled;

        public BoxReader(TestContext c, AnswerQueue queue)
        {
            this.c = c;
            this.queue = queue;
        }

        public void Tick(DialogueBox now)
        {
            string current = now.getCurrentString() ?? "";
            if (now != box || current != text)
            {
                box = now;
                text = current;
                settled = 0;
            }
            if (now.transitioning || now.characterIndexInDialogue < current.Length - 1)
            {
                settled = 0;
                return;
            }
            int pause = c.Slow ? Math.Min(240, 40 + current.Length) : 6;
            if (++settled < pause || now.safetyTimer > 0)
                return;
            settled = 0;
            if (now.isQuestion)
                Answer(now, current);
            else
                now.receiveLeftClick(now.xPositionOnScreen + now.width / 2, now.yPositionOnScreen + now.height / 2);
        }

        private void Answer(DialogueBox now, string question)
        {
            var choices = now.responses.Select(r => (r.responseKey ?? "", r.responseText ?? "")).ToList();
            string listed = string.Join(" | ", choices.Select((ch, i) => $"{i + 1}. {ch.Item2} (#{ch.Item1})"));
            var item = queue.Next();
            int pick = item?.Pick(choices) ?? -1;
            if (item == null)
                c.StoryRequire($"answer for question \"{question}\"", false, $"no answer left; choices: {listed}");
            if (pick < 0)
                c.StoryRequire($"answer for question \"{question}\"", false, $"\"{item!.Raw}\" matches no choice; choices: {listed}");
            c.Log($"answer \"{question}\": {pick + 1}. {choices[pick].Item2} (from \"{item!.Raw}\")");
            c.Story.Picked(pick, choices[pick].Item2);
            now.selectedResponse = pick;
            var at = now.responseCC != null && pick < now.responseCC.Count ? now.responseCC[pick].bounds.Center : new Point(now.xPositionOnScreen + now.width / 2, now.yPositionOnScreen + now.height / 2);
            now.receiveLeftClick(at.X, at.Y);
        }
    }

    // ---- Talk

    public IEnumerable<object?> Talk(NPC npc, string answers)
    {
        if (npc == null)
            throw new ArgumentNullException(nameof(npc), "Talk needs the villager to talk to");
        RequireHost("Talk");
        if (npc.currentLocation != Game1.currentLocation)
            throw new ArgumentException($"{npc.Name} is in {npc.currentLocation?.NameOrUniqueName ?? "no location"}, not here ({Game1.currentLocation?.NameOrUniqueName}): PlaceNpc them here or Visit their location first", nameof(npc));
        KeepProgress(auto: true);
        var queue = ParseAnswers(answers);
        Step($"talk to {npc.Name}{(queue.Remaining > 0 ? $", answers \"{answers}\"" : "")}");
        CloseMenu();
        var entry = Story.BeginTalk(npc);
        var tile = npc.Tile;
        StandBeside(tile);
        Player.faceGeneralDirection(npc.getStandingPosition(), 0, false, false);
        yield return Wait.Ticks(1);
        bool taken = Input.Press(SButton.MouseRight, tile, tile, mouse: true);
        if (!taken && Game1.activeClickableMenu == null && !Game1.eventUp)
            Game1.tryToCheckAt(tile, Player);
        int waited = 0;
        while (Game1.activeClickableMenu is not DialogueBox && !Game1.eventUp)
        {
            if (++waited > 30)
            {
                Story.EndTalk();
                StoryRequire($"{npc.Name} said something", false, "no dialogue opened within half a second");
            }
            yield return Wait.Ticks(1);
        }
        StoryCheck($"{npc.Name} said something", true);
        var reader = new BoxReader(this, queue);
        int ticks = 0;
        while (Game1.activeClickableMenu != null || Game1.dialogueUp || !Player.CanMove || Game1.eventUp)
        {
            if (Game1.eventUp && Game1.CurrentEvent != null)
            {
                Log($"talking to {npc.Name} started event {Game1.CurrentEvent.id}");
                foreach (object? step in PlayEvents(queue, skip: false, timeoutTicks: 3600))
                    yield return step;
                continue;
            }
            if (++ticks > 3600)
                StoryRequire($"talk with {npc.Name} ended", false, "still talking after a minute");
            if (Game1.activeClickableMenu is DialogueBox box)
                reader.Tick(box);
            else if (Game1.activeClickableMenu is { } other)
                StoryRequire($"talk with {npc.Name} opened {other.GetType().Name}", false, "Talk can't handle this menu");
            yield return Wait.Ticks(1);
        }
        Story.EndTalk();
        StoryCheck("every answer was used", queue.Remaining == 0, $"left over: {string.Join(", ", queue.Left.Select(a => a.Raw))}");
        Log($"talked to {npc.Name}: {entry.Lines.Count} line(s)");
    }

    // ---- Villagers and friendship

    public void PlaceNpc(NPC npc, GameLocation location, Vector2 tile, int facing)
    {
        if (npc == null || location == null)
            throw new ArgumentNullException(npc == null ? nameof(npc) : nameof(location), "PlaceNpc needs a villager and a location");
        RequireHost("PlaceNpc");
        Step($"place {npc.Name} in {location.NameOrUniqueName} at {Rel(tile)} facing {facing}");
        if (!placed.ContainsKey(npc))
        {
            placed[npc] = true;
            var home = npc.currentLocation;
            var at = npc.Tile;
            int face = npc.FacingDirection;
            var controller = npc.controller;
            bool follow = npc.followSchedule, ignore = npc.ignoreScheduleToday;
            OnEnd($"{npc.Name}'s place and schedule", () =>
            {
                placed.Remove(npc);
                if (home != null)
                    Game1.warpCharacter(npc, home, at);
                npc.faceDirection(face);
                npc.followSchedule = follow;
                npc.ignoreScheduleToday = ignore;
                npc.controller = null;
                if (controller != null && home == npc.currentLocation)
                    npc.controller = controller;
                else
                    npc.checkSchedule(Game1.timeOfDay);
            });
        }
        bool free = location.isTilePassable(tile) && !location.objects.ContainsKey(tile) && !location.isWaterTile((int)tile.X, (int)tile.Y);
        if (!free)
            StoryCheck($"{npc.Name} placed on a free tile", false, $"{Rel(tile)} in {location.NameOrUniqueName} is blocked");
        npc.Halt();
        npc.controller = null;
        npc.followSchedule = false;
        Game1.warpCharacter(npc, location, tile);
        npc.faceDirection(facing);
    }

    public void SetFriendship(NPC npc, int points)
    {
        if (npc == null)
            throw new ArgumentNullException(nameof(npc), "SetFriendship needs a villager");
        if (points < 0)
            throw new ArgumentOutOfRangeException(nameof(points), $"friendship points can't be negative ({points}); use 0 to 3500 (250 a heart)");
        RequireHost("SetFriendship");
        KeepProgress(auto: true);
        points = Math.Min(points, 3500);
        if (!Player.friendshipData.TryGetValue(npc.Name, out var f))
        {
            f = new Friendship(0) { Status = FriendshipStatus.Friendly };
            Player.friendshipData[npc.Name] = f;
        }
        int before = f.Points;
        f.Points = points;
        Step($"friendship with {npc.Name}: {before} -> {points} ({before / 250.0:0.#} -> {points / 250.0:0.#} hearts)");
    }

    // ---- Date, clock and weather (launched sessions only)

    private void LaunchedOnly(string member, string why)
    {
        RequireHost(member);
        if (!Throwaway)
            Skip($"{member} only runs in a session launched for the play-test ({why}; that session is never saved)");
    }

    public void SetDate(string season, int day, int year)
    {
        LaunchedOnly("SetDate", "a crash halfway could leave a real save on the wrong date");
        int days = StoryTime.DaysPlayed(season, day, year);
        var oldSeason = Game1.season;
        int oldDay = Game1.dayOfMonth, oldYear = Game1.year;
        uint oldDays = Game1.stats.DaysPlayed;
        Step($"set the date to {season} {day}, year {year} (from {Game1.Date.Localize()})");
        OnEnd($"the date ({oldSeason} {oldDay}, year {oldYear})", () => ApplyDate(oldSeason, oldDay, oldYear, oldDays));
        ApplyDate((Season)StoryTime.SeasonIndex(season), day, year, (uint)days);
    }

    private static void ApplyDate(Season season, int day, int year, uint daysPlayed)
    {
        bool newSeason = Game1.season != season;
        Game1.season = season;
        Game1.dayOfMonth = day;
        Game1.year = year;
        Game1.stats.DaysPlayed = daysPlayed;
        Game1.whereIsTodaysFest = null;
        Game1.updateWeatherIcon();
        if (newSeason)
            Game1.setGraphicsForSeason();
    }

    public IEnumerable<object?> SetClock(int time)
    {
        LaunchedOnly("SetClock", "the clock moves the whole world's day on");
        StoryTime.CheckClock(time);
        int before = Game1.timeOfDay;
        Step($"set the clock to {time} (from {before})");
        OnEnd($"the clock ({before})", () => Game1.timeOfDay = before);
        if (time < before)
        {
            Game1.timeOfDay = time;
            Log("the clock went back: villager schedules may be off until the next day", LogLevel.Debug);
            yield return Wait.Ticks(2);
            yield break;
        }
        int steps = StoryTime.TenMinuteSteps(before, time);
        if (time >= 2600)
            Log("the clock reaches 2:00 AM: the player passes out the way the game does", LogLevel.Warn);
        for (int i = 0; i < steps && Game1.timeOfDay < time; i++)
        {
            Game1.performTenMinuteClockUpdate();
            yield return Wait.Ticks(1); // SMAPI raises TimeChanged on the next tick
        }
        yield return Wait.Ticks(1);
    }

    public void SetWeather(string weather)
    {
        LaunchedOnly("SetWeather", "the weather is the whole world's");
        string w = StoryTime.Weather(weather);
        var today = Game1.netWorldState.Value.GetWeatherForLocation("Default");
        var saved = new LocationWeather();
        saved.CopyFrom(today);
        Step($"set today's weather to {w} (from {today.Weather})");
        OnEnd($"the weather ({saved.Weather})", () =>
        {
            today.CopyFrom(saved);
            ApplyWeather(today);
        });
        today.Weather = w switch { "sun" => Game1.weather_sunny, "rain" => Game1.weather_rain, "storm" => Game1.weather_lightning, "snow" => Game1.weather_snow, "wind" => Game1.weather_debris, _ => Game1.weather_green_rain };
        today.IsRaining = w is "rain" or "storm" or "greenrain";
        today.IsLightning = w == "storm";
        today.IsSnowing = w == "snow";
        today.IsDebrisWeather = w == "wind";
        today.IsGreenRain = w == "greenrain";
        ApplyWeather(today);
    }

    private static void ApplyWeather(LocationWeather w)
    {
        Game1.isRaining = w.IsRaining;
        Game1.isLightning = w.IsLightning;
        Game1.isSnowing = w.IsSnowing;
        Game1.isDebrisWeather = w.IsDebrisWeather;
        Game1.isGreenRain = w.IsGreenRain;
        if (Game1.isDebrisWeather)
            Game1.populateDebrisWeatherArray();
        else
            Game1.debrisWeather.Clear();
        if (Game1.isRaining)
            Game1.randomizeRainPositions();
        Game1.updateWeatherIcon();
    }
}
