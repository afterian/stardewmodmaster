using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModMaster.Api;
using StardewModMaster.Core;
using StardewValley;
using StardewValley.Monsters;

namespace StardewModMaster.Testing;

/// <summary>
/// The "test-api" scenario: plays the test API's version 2 members the way another mod sees them (through
/// <see cref="IPlayTest"/>): dials set and put back, a screenshot saved on a normal run, the fight bot's styles, fight
/// JSON, and (launched sessions) a new day without saving.
/// </summary>
internal static class TestApiScenario
{
    public const string Id = "test-api";
    private const string TestMail = "afterian.StardewModMaster_TestApiMail";

    public static IEnumerable<object?> Run(TestContext c)
    {
        IPlayTest t = new PlayTestAdapter(c);
        var cfg = c.S.Config;

        // ---- SetDials, and putting them back
        bool debugBefore = cfg.DebugTools;
        int bossHpBefore = cfg.BossHealthPercent, dmgBefore = cfg.MonsterDamagePercent;
        t.SetDials(50, 0, 200, 300);
        t.Check("SetDials turns Debug tools on", cfg.DebugTools);
        t.Check("SetDials sets the four dials", cfg.BossHealthPercent == 50 && cfg.BossDamagePercent == 0 && cfg.MonsterHealthPercent == 200 && cfg.MonsterDamagePercent == 300,
            $"{cfg.BossHealthPercent}/{cfg.BossDamagePercent}/{cfg.MonsterHealthPercent}/{cfg.MonsterDamagePercent}");
        var slime = new GreenSlime(t.Tile(6, 2) * Game1.tileSize, 0);
        t.Location.characters.Add(slime);
        int baseMax = slime.MaxHealth;
        yield return t.WaitTicks(8);
        t.Check("the monster health dial applies to a live monster", slime.MaxHealth == CombatDials.ScaledMax(baseMax, 200) || baseMax <= 1, $"max {baseMax} -> {slime.MaxHealth}");
        c.RestoreAfterScenario();
        t.Check("the dials go back when the scenario ends", cfg.DebugTools == debugBefore && cfg.BossHealthPercent == bossHpBefore && cfg.MonsterDamagePercent == dmgBefore);

        // ---- Fight bot and fight JSON
        bool threw = false;
        try { t.Bot(slime, "Ninja"); }
        catch (ArgumentException e) { threw = e.Message.Contains("Dodger") && e.Message.Contains("Statue") && e.Message.Contains("Average"); }
        t.Check("an unknown bot style is an ArgumentException listing the styles", threw);
        var statue = t.Bot(slime, "statue", () => FightBot.Feet(c.Player).ToList());
        for (int i = 0; i < 10; i++)
        {
            statue.Tick();
            yield return t.WaitTicks(1);
        }
        t.Check("the Statue stands still in the zone it was given", statue.Style == "Statue" && statue.TicksInDanger == 10 && statue.Swings == 0, $"style {statue.Style}, in danger {statue.TicksInDanger}, swings {statue.Swings}");
        var dodger = t.Bot(slime, "Dodger", () => Array.Empty<Microsoft.Xna.Framework.Point>());
        dodger.Tick();
        t.Check("a Dodger bot plays a tick", dodger.Style == "Dodger" && dodger.Doing.Length > 0, dodger.Doing);
        t.Check("no fight JSON for a monster that isn't in a boss fight", t.FightJson(slime) == "");
        t.Location.characters.Remove(slime);

        // ---- Screenshot on a normal run
        object shot = t.Screenshot("test api screenshot");
        yield return shot;
        yield return t.WaitTicks(3);
        string file = c.Files.LastOrDefault(f => f.Scenario == c.Scenario).Path ?? "";
        string full = Path.Combine(c.FilesDir, file.Replace("files/", "").Replace('/', Path.DirectorySeparatorChar));
        t.Check("Screenshot saves a PNG in the run's files folder", file.EndsWith(".png") && File.Exists(full), full);

        // ---- New day without saving (launched sessions only)
        if (!c.Throwaway)
        {
            t.Log("not a launched session: NewDay isn't tried");
            yield break;
        }
        string saveFile = Path.Combine(Constants.SavesPath, Constants.SaveFolderName ?? "", Constants.SaveFolderName ?? "");
        DateTime savedAt = File.Exists(saveFile) ? File.GetLastWriteTimeUtc(saveFile) : DateTime.MinValue;
        int days = Game1.Date.TotalDays;
        int started = 0;
        void OnStarted(object? s, DayStartedEventArgs e) => started++;
        c.Helper.Events.GameLoop.DayStarted += OnStarted;
        Game1.addMailForTomorrow(TestMail);
        try
        {
            foreach (object? step in t.NewDay())
                yield return step;
        }
        finally
        {
            c.Helper.Events.GameLoop.DayStarted -= OnStarted;
        }
        t.Check("NewDay moves the date one day", Game1.Date.TotalDays == days + 1, $"{days} -> {Game1.Date.TotalDays}");
        t.Check("tomorrow's mail is in the mailbox", c.Player.mailbox.Contains(TestMail));
        t.Check("DayStarted ran once", started == 1, $"{started} times");
        t.Check("the save file wasn't written", !File.Exists(saveFile) || File.GetLastWriteTimeUtc(saveFile) == savedAt, saveFile);
        t.CheckClock();
        c.Player.mailbox.Remove(TestMail);
    }

    private static void CheckClock(this IPlayTest t) => t.Check("the clock is at 6:00 AM", Game1.timeOfDay == 600, Game1.timeOfDay.ToString());
}
