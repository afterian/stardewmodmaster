using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Utilities;
using StardewModMaster.Core;
using StardewModMaster.Tweaks;
using StardewModMaster.UI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.TerrainFeatures;

namespace StardewModMaster.Testing;

/// <summary>
/// The play-tester's scenarios. Each starts from an empty scratch room and a cleared backpack. Every setting
/// must be played by at least one of them (PlayTestCoverage; `dotnet test` and the coverage scenario check it).
/// </summary>
internal static class Scenarios
{
    public static readonly IReadOnlyList<Scenario> All = new List<Scenario>
    {
        new("coverage", "Every scenario on the coverage list exists, and every one here is on it", Coverage),
        new("startup", "config.json loads, is in range, and every setting has a menu line", Startup),
        new("pack", "Every mod in the Mods folder loaded, and no pack mod logged an error", Pack),
        new("online", "Steam's online services connect (what the Co-op screen waits for)", Online),
        new("settings-menu", "The settings menu opens; toggles, arrows and reset change and save the config", SettingsMenuScenario),
        new("speed", "The speed buff follows the setting: on, changed, off", Speed),
        new("morning", "Morning pass pets animals, repairs fences and waters crops; off leaves them", Morning),
        new("morning-farm", "Morning pass on the whole farm: every animal petted, every pet bowl full, every fence whole", MorningFarm, ThrowawayOnly: true),
        new("krobus-shop", "Krobus sells the Auto-Petter for 200,000g and buying one works; off takes it out", KrobusShopScenario),
        new("creative", "Creative mode shows a free catalog per mod and the base game; taking an item costs nothing", CreativeScenario),
        new("keep-items", "Fainting in the mines keeps every item and all the gold", KeepItemsScenario, ThrowawayOnly: true),
        new("skull-elevator", "Going into the Skull Cavern opens the elevator with stops to 1000+; a stop rides down; off opens nothing", SkullElevatorScenario, ThrowawayOnly: true),
        new("combat-lab", "Combat lab: health and damage dials scale monsters and hits, 0% blocks; a boss fight writes a report", CombatLabScenario),
        new("report", "The debug report has the pack, online status and log errors", Report),
        new(BossTrials.ScenarioId, "Boss trials: every Stardew Baddies boss through every act, attack (hit and dodged), part, trick and the kill", BossTrials.Run, ThrowawayOnly: true, OnlyWhenNamed: true),
        new(TestApiScenario.Id, "Test API v2: dials set and put back, a screenshot on a normal run, fight bot styles; launched: a new day without saving", TestApiScenario.Run),
        new(RenderApiScenario.Id, "Render API (test API v3): offscreen renders put the game's draw state back, world and menu renders, screen captures and frames, compare and baseline", RenderApiScenario.Run),
    }.Concat(BaddiesScenarios.All).Concat(StoryApiScenarios.All).ToList();

    /// <summary>Restores config values a scenario changed, so a console run leaves the player's settings as they were.</summary>
    private sealed class ConfigScope : IDisposable
    {
        private readonly ModConfig config;
        private readonly ModConfig saved = new();

        public ConfigScope(ModConfig config)
        {
            this.config = config;
            saved.CopyFrom(config);
        }

        public void Dispose() => config.CopyFrom(saved);
    }

    // ---------------------------------------------------------------

    private static IEnumerable<object?> Coverage(TestContext c)
    {
        c.Step("compare the scenario list with the coverage list");
        var here = All.Select(s => s.Id).ToHashSet();
        foreach (string id in PlayTestCoverage.ScenarioIds)
            c.Check($"scenario '{id}' exists", here.Contains(id));
        foreach (string id in here)
            c.Check($"scenario '{id}' is on the coverage list", PlayTestCoverage.ScenarioIds.Contains(id));

        // Other mods' coverage (the test API's AddCoverage): every scenario they name must exist.
        foreach (var (mod, feature, _, ids) in c.S.Registry.Coverage)
            foreach (string id in ids)
                c.Check($"{mod} feature '{feature}': scenario '{id}' exists", c.S.Registry.Find(id) != null);
        yield break;
    }

    private static IEnumerable<object?> Startup(TestContext c)
    {
        var cfg = c.S.Config;
        c.Step("check the loaded config");
        var copy = new ModConfig();
        copy.CopyFrom(cfg);
        c.Check("config values are in range", !copy.Normalize(), "config.json had values out of range");
        c.Check("menu key parses", KeybindList.TryParse(cfg.MenuKey, out _, out string[] errors), string.Join("; ", errors));
        var listed = SettingsCatalog.All.Select(s => s.Id).ToHashSet();
        var missing = typeof(ModConfig).GetProperties().Select(p => p.Name).Where(n => !listed.Contains(n)).ToList();
        c.Check("every setting has a menu line", missing.Count == 0, "missing: " + string.Join(", ", missing));
        c.Check("config.json exists in the mod folder", File.Exists(Path.Combine(c.Helper.DirectoryPath, "config.json")));
        yield break;
    }

    private static IEnumerable<object?> Pack(TestContext c)
    {
        c.Step("check every expected mod loaded");
        var expect = (Environment.GetEnvironmentVariable("SMM_SELFTEST_EXPECT") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (expect.Count == 0)
            expect = c.Helper.ModRegistry.GetAll().Where(m => m.Manifest.UniqueID.StartsWith("afterian.", StringComparison.OrdinalIgnoreCase)).Select(m => m.Manifest.UniqueID).ToList();
        foreach (string id in expect)
            c.Check($"mod loaded: {id}", c.Helper.ModRegistry.IsLoaded(id), "not loaded; the SMAPI log says why");
        c.Check("Mod Master sees itself in the pack", c.S.Pack.Lines().Any(l => l.StartsWith("Stardew Mod Master")), string.Join(", ", c.S.Pack.Lines()));

        c.Step("look for pack mod errors in the SMAPI log");
        var bad = c.S.Diagnostics.PackModsWithErrors();
        c.Check("no pack mod logged an error", bad.Count == 0, "errors from: " + string.Join(", ", bad) + ". Lines: " + string.Join(" | ", c.S.Diagnostics.LoggedProblems().Take(5)));
        yield break;
    }

    private static IEnumerable<object?> Online(TestContext c)
    {
        c.Step("load the game's native online libraries");
        foreach (var lib in c.S.Diagnostics.NativeLibraries())
            c.Check($"{lib.Name} is in the game folder and loads", lib.Loads, lib.Detail);
        // SMM_SELFTEST_ONLINE=1 (selftest.ps1 -Online) checks the connection even when Steam didn't start the game.
        if (!Diagnostics.StartedBySteam && Environment.GetEnvironmentVariable("SMM_SELFTEST_ONLINE") != "1")
        {
            c.Log("not started from Steam, so the connection itself isn't checked", StardewModdingAPI.LogLevel.Info);
            yield break;
        }
        c.Step("wait for the game's online services");
        yield return Wait.Until(() => c.S.Diagnostics.OnlineStatus().Finished != false, "online services finish connecting", 60 * 30);
        var (finished, networking, detail) = c.S.Diagnostics.OnlineStatus();
        c.Check("online services finished connecting", finished == true, detail);
        c.Check("co-op networking is available", networking == true,
            detail + ". If the plain game connects but this fails, the launcher is starting the game differently from Steam.");
    }

    private static IEnumerable<object?> SettingsMenuScenario(TestContext c)
    {
        var cfg = c.S.Config;
        using var scope = new ConfigScope(cfg);
        string configPath = Path.Combine(c.Helper.DirectoryPath, "config.json");
        byte[]? savedFile = File.Exists(configPath) ? File.ReadAllBytes(configPath) : null;
        try
        {
            c.Step("open the settings menu as the menu key does");
            var menu = c.S.OpenMenu();
            c.Require("settings menu opens", menu != null && Game1.activeClickableMenu == menu, $"menu={Game1.activeClickableMenu?.GetType().Name ?? "none"}");
            yield return Wait.Ticks(2);
            foreach (string name in SettingsCatalog.All.Where(s => !s.DebugOnly || cfg.DebugTools).Select(s => s.Name))
                c.Check($"menu shows '{name}'", menu!.RowTexts.Contains(name));

            c.Step("click the 'Fences never break' checkbox");
            bool before = cfg.NoFenceDecay;
            c.Click(menu!, menu!.RowOf(nameof(ModConfig.NoFenceDecay)));
            c.CheckEqual("clicking a toggle flips it", !before, cfg.NoFenceDecay);
            c.Check("the change is saved to config.json", File.ReadAllText(configPath).Contains($"\"NoFenceDecay\": {(!before).ToString().ToLowerInvariant()}"));

            c.Step("speed bonus arrows");
            cfg.SpeedBonus = 2;
            var (left, right) = menu.ArrowsOf(nameof(ModConfig.SpeedBonus));
            c.Click(menu, right);
            c.CheckEqual("right arrow adds one", 3, cfg.SpeedBonus);
            c.Click(menu, left);
            c.Click(menu, left);
            c.CheckEqual("left arrow takes one", 1, cfg.SpeedBonus);
            var max = SettingsCatalog.Get(nameof(ModConfig.SpeedBonus)).Max;
            for (int i = 0; i < max + 3; i++)
                c.Click(menu, right);
            c.CheckEqual("the right arrow stops at the maximum", max, cfg.SpeedBonus);

            c.Step("debug buttons appear with Debug tools on");
            cfg.DebugTools = false;
            c.Click(menu, menu.RowOf(nameof(ModConfig.DebugTools)));
            c.Check("Debug tools turned on", cfg.DebugTools);
            c.Check("the Debug buttons are shown", menu.ButtonOf(ModEntry.ButtonReport) != Rectangle.Empty);
            foreach (string name in SettingsCatalog.All.Where(s => s.DebugOnly).Select(s => s.Name))
                c.Check($"Debug tools shows the Combat lab's '{name}'", menu.RowTexts.Contains(name));
            c.Check("the Combat lab buttons are shown", menu.ButtonOf(CombatLab.ButtonHeal) != Rectangle.Empty);

            c.Step("percent arrows move in steps of 10");
            cfg.BossHealthPercent = 100;
            var (pl, pr) = menu.ArrowsOf(nameof(ModConfig.BossHealthPercent));
            c.Click(menu, pr);
            c.CheckEqual("right arrow adds 10%", 110, cfg.BossHealthPercent);
            c.Click(menu, pl);
            c.Click(menu, pl);
            c.CheckEqual("left arrow takes 10%", 90, cfg.BossHealthPercent);

            c.Step("controller: D-pad down to Speed bonus, right/left change it");
            string firstChangeable = SettingsCatalog.All.First(s => s.Kind != SettingKind.Keybind).Id;
            menu.snapToDefaultClickableComponent();
            c.CheckEqual("the first setting is selected", firstChangeable, menu.FocusedSetting);
            bool MoveTo(string id)
            {
                for (int i = 0; i < 100 && menu!.FocusedSetting != id; i++)
                    menu!.applyMovementKey(2);
                return menu!.FocusedSetting == id;
            }
            c.Require("D-pad down reaches Speed bonus", MoveTo(nameof(ModConfig.SpeedBonus)));
            cfg.SpeedBonus = 2;
            menu.applyMovementKey(1);
            c.CheckEqual("D-pad right adds one", 3, cfg.SpeedBonus);
            menu.applyMovementKey(3);
            menu.applyMovementKey(3);
            c.CheckEqual("D-pad left takes one", 1, cfg.SpeedBonus);

            c.Step("controller: A on 'Fences never break' (the game clicks at the cursor)");
            c.Require("D-pad down reaches Fences never break", MoveTo(nameof(ModConfig.NoFenceDecay)));
            before = cfg.NoFenceDecay;
            var at = menu.CursorPoint;
            menu.receiveLeftClick(at.X, at.Y);
            c.CheckEqual("A flips the selected toggle", !before, cfg.NoFenceDecay);
            menu.applyMovementKey(before ? 1 : 3);
            c.CheckEqual("D-pad left/right sets the toggle", before, cfg.NoFenceDecay);

            c.Step("controller: scroll to the bottom and back");
            for (int i = 0; i < 100 && menu.FocusedRow != -1; i++)
                menu.applyMovementKey(2);
            c.CheckEqual("D-pad down scrolls to Reset to defaults", -1, menu.FocusedRow);
            c.Check("the cursor is on Reset to defaults", menu.ResetButton.Contains(menu.CursorPoint));
            menu.receiveGamePadButton(Microsoft.Xna.Framework.Input.Buttons.LeftShoulder);
            c.Check("the left shoulder button scrolls up a page", menu.FocusedRow >= 0);
            for (int i = 0; i < 100 && menu.FocusedSetting != firstChangeable; i++)
                menu.applyMovementKey(0);
            c.CheckEqual("D-pad up scrolls back to the top", firstChangeable, menu.FocusedSetting);
            yield return c.Show("settings menu with the controller");

            c.Step("reset to defaults");
            c.Click(menu, menu.ResetButton);
            var d = new ModConfig();
            c.Check("reset puts every setting back", SettingsCatalog.All.All(s => s.Display(cfg) == s.Display(d)));
            c.Check("reset hides the Debug buttons again", menu.ButtonOf(ModEntry.ButtonReport) == Rectangle.Empty);
            yield return c.Show("Mod Master settings menu");

            c.Step("controller: B closes the menu");
            menu.receiveGamePadButton(Microsoft.Xna.Framework.Input.Buttons.B);
            c.Check("B closes the menu", Game1.activeClickableMenu != menu);
        }
        finally
        {
            c.CloseMenu();
            if (savedFile != null)
                File.WriteAllBytes(configPath, savedFile);
        }
    }

    private static IEnumerable<object?> Speed(TestContext c)
    {
        const string buffId = "afterian.StardewModMaster_Speed";
        var cfg = c.S.Config;
        using var scope = new ConfigScope(cfg);
        c.Step("speed bonus 2");
        cfg.SpeedBonus = 2;
        c.S.Speed.Apply();
        yield return Wait.Ticks(2);
        c.Check("the speed buff is on", c.Player.hasBuff(buffId));
        c.CheckEqual("the buff gives +2 speed", 2f, c.Player.buffs.AppliedBuffs.TryGetValue(buffId, out var b) ? b.effects.Speed.Value : -1f);

        c.Step("speed bonus 4");
        cfg.SpeedBonus = 4;
        c.S.Speed.Apply();
        yield return Wait.Ticks(2);
        c.CheckEqual("the buff follows the change", 4f, c.Player.buffs.AppliedBuffs.TryGetValue(buffId, out b) ? b.effects.Speed.Value : -1f);

        c.Step("speed bonus off");
        cfg.SpeedBonus = 0;
        c.S.Speed.Apply();
        yield return Wait.Ticks(2);
        c.Check("off removes the buff", !c.Player.hasBuff(buffId));
        // The scope puts the player's own setting back when the scenario ends; the speed tweak
        // re-applies it within a second.
    }

    private static IEnumerable<object?> Morning(TestContext c)
    {
        var cfg = c.S.Config;
        using var scope = new ConfigScope(cfg);

        void Setup(out FarmAnimal animal, out Fence fence, out HoeDirt dirt)
        {
            c.Reset();
            c.Step("put an unpetted chicken, a worn fence and a dry crop in the scratch room");
            animal = new FarmAnimal("White Chicken", 1_000_000 + Game1.random.Next(1, 1_000_000), c.Player.UniqueMultiplayerID);
            animal.Position = c.T(5, 3) * Game1.tileSize;
            animal.wasPet.Value = animal.wasAutoPet.Value = false;
            c.Loc.animals.Add(animal.myID.Value, animal);

            var placed = c.Place("(O)322", c.T(2, 0)); // Wood Fence
            fence = placed as Fence ?? throw new ScenarioAbort($"placing a Wood Fence made {placed?.GetType().Name ?? "nothing"}");
            fence.health.Value = 1;

            dirt = new HoeDirt(HoeDirt.dry, c.Loc);
            c.Loc.terrainFeatures[c.T(4, 0)] = dirt;
            dirt.crop = new Crop("472", (int)c.T(4, 0).X, (int)c.T(4, 0).Y, c.Loc); // Parsnip
        }

        // Every tweak on.
        cfg.AutoPetAnimals = cfg.NoFenceDecay = cfg.WaterCropsEachMorning = true;
        Setup(out var animal, out var fence, out var dirt);
        yield return Wait.Ticks(2);
        c.Step("run the morning pass on the scratch room");
        var result = c.S.Morning.Run(new[] { c.Loc });
        c.Check("the chicken is petted", IsPetted(animal));
        c.CheckEqual("one animal counted", 1, result.Petted);
        c.Check("the fence is repaired to full", fence.health.Value >= fence.maxHealth.Value, $"health {fence.health.Value}/{fence.maxHealth.Value}");
        c.CheckEqual("the crop is watered", HoeDirt.watered, dirt.state.Value);
        yield return c.Show("morning pass done");

        // Every tweak off: nothing changes.
        cfg.AutoPetAnimals = cfg.NoFenceDecay = cfg.WaterCropsEachMorning = cfg.FillPetBowls = false;
        Setup(out animal, out fence, out dirt);
        yield return Wait.Ticks(2);
        c.Step("run the morning pass with every tweak off");
        result = c.S.Morning.Run(new[] { c.Loc });
        c.Check("off: the chicken isn't petted", !IsPetted(animal));
        c.Check("off: the fence stays worn", fence.health.Value <= 1);
        c.CheckEqual("off: the crop stays dry", HoeDirt.dry, dirt.state.Value);
        c.CheckEqual("off: nothing counted", default(Tweaks.MorningResult), result);
        c.Reset();
    }

    /// <summary>Petted today, by hand (wasPet) or automatically (wasAutoPet, what the morning pass sets).</summary>
    private static bool IsPetted(FarmAnimal a) => a.wasPet.Value || a.wasAutoPet.Value;

    private static IEnumerable<object?> MorningFarm(TestContext c)
    {
        var cfg = c.S.Config;
        using var scope = new ConfigScope(cfg);
        cfg.AutoPetAnimals = cfg.FillPetBowls = cfg.NoFenceDecay = true;

        c.Step("wear the farm's fences and empty its pet bowls");
        var farm = Game1.getFarm();
        foreach (var f in farm.objects.Values.OfType<Fence>())
            f.health.Value = 1;
        foreach (var bowl in farm.buildings.OfType<PetBowl>())
            bowl.watered.Value = false;
        yield return Wait.Ticks(2);

        c.Step("run the morning pass on the whole world");
        var result = c.S.Morning.Run();
        var animals = new List<FarmAnimal>();
        Utility.ForEachLocation(l => { animals.AddRange(l.animals.Values); return true; });
        c.Check("every farm animal is petted", animals.All(IsPetted), $"{animals.Count(a => !IsPetted(a))} of {animals.Count} not petted");
        c.Check("every pet bowl is full", farm.buildings.OfType<PetBowl>().All(b => b.watered.Value));
        c.Check("every fence is whole", farm.objects.Values.OfType<Fence>().All(f => f.health.Value >= f.maxHealth.Value));
        c.Log($"farm: {animals.Count} animals, {farm.buildings.OfType<PetBowl>().Count()} bowls, {farm.objects.Values.OfType<Fence>().Count()} fences; {result}");
        c.Check("the farm had something to check", animals.Count + farm.buildings.OfType<PetBowl>().Count() + farm.objects.Values.OfType<Fence>().Count() > 0,
            "no animals, pet bowls or fences on this save");
    }

    private static IEnumerable<object?> KrobusShopScenario(TestContext c)
    {
        var cfg = c.S.Config;
        var scope = new ConfigScope(cfg);
        int money = c.Player.Money;
        try
        {
            c.Step("Auto-Petter at Krobus on");
            cfg.AutoPetterAtKrobus = true;
            c.S.Krobus.Apply(force: true);
            var stock = StardewValley.Internal.ShopBuilder.GetShopStock(KrobusShop.ShopId);
            var entry = stock.FirstOrDefault(p => p.Key.QualifiedItemId == KrobusShop.AutoPetterId);
            c.Require("Krobus's shop has the Auto-Petter", entry.Key != null, $"{stock.Count} items for sale");
            c.CheckEqual("it costs 200,000g", KrobusShop.AutoPetterPrice, entry.Value.Price);

            c.Step("open Krobus's shop and buy one");
            c.Require("the shop opens", Utility.TryOpenShopMenu(KrobusShop.ShopId, "Krobus"));
            yield return Wait.Until(() => Game1.activeClickableMenu is StardewValley.Menus.ShopMenu, "the shop menu is open", 120);
            var menu = (StardewValley.Menus.ShopMenu)Game1.activeClickableMenu;
            var item = menu.forSale.FirstOrDefault(s => s.QualifiedItemId == KrobusShop.AutoPetterId);
            c.Require("the shop menu lists the Auto-Petter", item != null);
            yield return c.Show("Krobus sells the Auto-Petter");
            c.Player.Money = KrobusShop.AutoPetterPrice;
            bool bought = false;
            try
            {
                c.Helper.Reflection.GetMethod(menu, "tryToPurchaseItem").Invoke<bool>(item!, null!, 1, 0, 0);
                bought = true;
            }
            catch (Exception ex)
            {
                c.Check("buying runs", false, ex.Message);
            }
            if (bought)
            {
                c.CheckEqual("buying it costs 200,000g", 0, c.Player.Money);
                bool got = menu.heldItem?.QualifiedItemId == KrobusShop.AutoPetterId || c.Carried(KrobusShop.AutoPetterId) > 0;
                c.Check("the player gets the Auto-Petter", got, $"held: {menu.heldItem?.QualifiedItemId ?? "nothing"}");
            }
            menu.heldItem = null;
            c.CloseMenu();
            c.ClearBackpack();

            c.Step("Auto-Petter at Krobus off");
            cfg.AutoPetterAtKrobus = false;
            c.S.Krobus.Apply();
            stock = StardewValley.Internal.ShopBuilder.GetShopStock(KrobusShop.ShopId);
            c.Check("off takes it out of the shop", stock.All(p => p.Key.QualifiedItemId != KrobusShop.AutoPetterId));
        }
        finally
        {
            c.Player.Money = money;
            if (Game1.activeClickableMenu is StardewValley.Menus.ShopMenu)
                c.CloseMenu();
            // Put the player's own setting back, and reload the shop data to match it.
            scope.Dispose();
            c.S.Krobus.Apply(force: true);
        }
    }

    private static IEnumerable<object?> SkullElevatorScenario(TestContext c)
    {
        var cfg = c.S.Config;
        var scope = new ConfigScope(cfg);
        var data = c.Player.modData;
        string? ownDeepest = data.TryGetValue(SkullElevator.DeepestKey, out string? d) ? d : null;
        try
        {
            cfg.SkullCavernElevator = true;
            data[SkullElevator.DeepestKey] = "1000";
            c.Step("walk into the Skull Cavern from the desert, with level 1000 reached");
            Game1.warpFarmer("SkullCave", 7, 7, Game1.up);
            yield return Wait.Until(() => Game1.currentLocation?.Name == "SkullCave" && !Game1.isWarping && !Game1.globalFade, "arrive at the Skull Cavern entrance");
            Game1.enterMine(SkullElevator.Offset + 1);
            yield return Wait.Until(() => Game1.activeClickableMenu is SkullElevatorMenu, "the elevator opens on level 1", 600);
            var menu = (SkullElevatorMenu)Game1.activeClickableMenu;
            c.CheckEqual("it's on Skull Cavern level 1", 1, SkullElevator.SkullLevel(Game1.currentLocation));
            c.Check("it has a stop every 5 levels to 100", menu.Pages >= 1 && SkullElevatorStops.For(c.S.Skull.Deepest()).Contains(95));
            c.Check("the page shown has the 1000 stop", menu.ButtonFor(1000) != null, $"page {menu.Page + 1}/{menu.Pages}");
            c.Check("there's no 1050 stop", menu.ButtonFor(1050) == null);
            yield return c.Show("Skull Cavern elevator");

            c.Step("press 1000");
            var button = menu.ButtonFor(1000);
            c.Require("the 1000 button is there", button != null);
            menu.receiveLeftClick(button!.bounds.Center.X, button.bounds.Center.Y);
            yield return Wait.Until(() => SkullElevator.SkullLevel(Game1.currentLocation) == 1000 && !Game1.isWarping, "arrive on Skull Cavern level 1000", 600);
            c.CheckEqual("the elevator rode down to level 1000", 1000, SkullElevator.SkullLevel(Game1.currentLocation));
            yield return c.Show("Skull Cavern level 1000");

            c.Step("setting off: walk in again");
            cfg.SkullCavernElevator = false;
            Game1.warpFarmer("SkullCave", 7, 7, Game1.up);
            yield return Wait.Until(() => Game1.currentLocation?.Name == "SkullCave" && !Game1.isWarping && !Game1.globalFade, "back at the Skull Cavern entrance");
            Game1.enterMine(SkullElevator.Offset + 1);
            yield return Wait.Until(() => SkullElevator.SkullLevel(Game1.currentLocation) == 1 && StardewModdingAPI.Context.IsPlayerFree, "on level 1", 600);
            yield return Wait.Ticks(30);
            c.Check("off opens no elevator", Game1.activeClickableMenu is not SkullElevatorMenu);
        }
        finally
        {
            if (Game1.activeClickableMenu is SkullElevatorMenu)
                c.CloseMenu();
            if (ownDeepest == null)
                data.Remove(SkullElevator.DeepestKey);
            else
                data[SkullElevator.DeepestKey] = ownDeepest;
            scope.Dispose();
        }
        c.Step("back to the scratch room");
        Game1.warpFarmer(TestContext.LocationName, (int)c.ScratchOrigin.X, (int)c.ScratchOrigin.Y + 2, false);
        yield return Wait.Until(() => Game1.currentLocation == c.Scratch && !Game1.isWarping && !Game1.globalFade, "back in the scratch room");
    }

    private static IEnumerable<object?> CombatLabScenario(TestContext c)
    {
        var cfg = c.S.Config;
        var lab = c.S.Combat;
        using var scope = new ConfigScope(cfg);
        if (!StardewModdingAPI.Context.IsMainPlayer)
            c.Skip("the host runs monsters, so this only runs on the host");
        string csv = lab.CsvPath;
        lab.CsvPath = Path.Combine(c.Helper.DirectoryPath, "selftest-fight-log.csv");
        if (File.Exists(lab.CsvPath))
            File.Delete(lab.CsvPath);
        int health = c.Player.health;
        var spawned = new List<StardewValley.Monsters.Monster>();
        StardewValley.Monsters.Monster Add(StardewValley.Monsters.Monster m, int dx, int dy)
        {
            m.Position = c.T(dx, dy) * Game1.tileSize;
            c.Loc.characters.Add(m);
            spawned.Add(m);
            return m;
        }
        void Unhurt()
        {
            c.Player.health = c.Player.maxHealth;
            c.Player.temporarilyInvincible = false;
            c.Player.temporaryInvincibilityTimer = 0;
        }
        try
        {
            c.Reset();
            cfg.DebugTools = true;
            cfg.BossHealthPercent = cfg.BossDamagePercent = cfg.MonsterHealthPercent = cfg.MonsterDamagePercent = 100;
            cfg.ShowMonsterHealth = cfg.FightReports = true;

            c.Step("boss picker: every Baddies boss file, mine by floor then world");
            var picker = SettingsCatalog.Get(nameof(ModConfig.TestBoss));
            var bosses = TestBosses.All;
            c.Log("boss picker: " + string.Join(", ", TestBosses.Labels));
            c.Check("Mudmaw is on the list", bosses.Any(b => b.Id == "Mudmaw"));
            if (CombatLab.BaddiesLoaded(c.Helper))
            {
                c.Check("it lists more than one boss with Baddies installed", bosses.Count > 1, $"{bosses.Count} boss(es)");
                var floors = bosses.Where(b => b.MineLevel > 0).Select(b => b.MineLevel).ToList();
                c.Check("mine bosses come first, by floor", floors.SequenceEqual(floors.OrderBy(f => f)) && bosses.TakeWhile(b => b.MineLevel > 0).Count() == floors.Count);
            }
            string pickedBefore = cfg.TestBoss;
            cfg.TestBoss = bosses[0].Id;
            picker.SetNumber(cfg, picker.Stepped(picker.GetNumber(cfg), 1));
            c.CheckEqual("the right arrow picks the next boss", bosses[Math.Min(1, bosses.Count - 1)].Id, cfg.TestBoss);
            c.CheckEqual("the buttons use the pick", cfg.TestBoss, c.S.Combat.ChosenBoss.Id);
            cfg.TestBoss = pickedBefore;

            c.Step("monster health dial: a rock crab at 50%, 200%, then Debug tools off");
            var crab = Add(new StardewValley.Monsters.RockCrab(Vector2.Zero), 8, 0);
            int baseMax = crab.MaxHealth;
            cfg.MonsterHealthPercent = 50;
            yield return Wait.Ticks(10);
            c.CheckEqual("50% halves its max health", CombatDials.ScaledMax(baseMax, 50), crab.MaxHealth);
            c.Check("its health is within its max", crab.Health >= 1 && crab.Health <= crab.MaxHealth, $"{crab.Health}/{crab.MaxHealth}");
            cfg.MonsterHealthPercent = 200;
            yield return Wait.Ticks(10);
            c.CheckEqual("200% doubles it (from its own max, not the 50%)", CombatDials.ScaledMax(baseMax, 200), crab.MaxHealth);
            cfg.DebugTools = false;
            yield return Wait.Ticks(10);
            c.CheckEqual("Debug tools off puts it back", baseMax, crab.MaxHealth);
            cfg.DebugTools = true;
            cfg.MonsterHealthPercent = 100;

            c.Step("health numbers over monsters");
            c.Check("the overlay is on", lab.OverlayOn);
            c.CheckEqual("the label shows health", $"{crab.Health}/{crab.MaxHealth}", CombatLab.LabelFor(crab));
            cfg.ShowMonsterHealth = false;
            c.Check("off hides it", !lab.OverlayOn);
            yield return c.Show("Combat lab: monster health numbers");

            c.Step("monster damage dial: the same hit at 100%, 300% and 0%");
            int Hit(StardewValley.Monsters.Monster m, int damage)
            {
                Unhurt();
                int before = c.Player.health;
                c.Player.takeDamage(damage, true, m);
                return before - c.Player.health;
            }
            cfg.MonsterDamagePercent = 100;
            int at100 = Hit(crab, 20);
            cfg.MonsterDamagePercent = 300;
            int at300 = Hit(crab, 20);
            c.Check("100% hurts", at100 > 0, $"took {at100}");
            c.Check("300% hurts more than 100%", at300 > at100, $"100%: {at100}, 300%: {at300}");
            cfg.MonsterDamagePercent = 0;
            c.CheckEqual("0% takes nothing", 0, Hit(crab, 20));
            c.Check("0% still gives the invincibility frames", c.Player.temporarilyInvincible);
            cfg.MonsterDamagePercent = 100;
            Unhurt();

            c.Step("a boss fight: boss health dial, a blocked hit, the kill and its report");
            StardewValley.Monsters.Monster? boss = null;
            bool real = CombatLab.BaddiesLoaded(c.Helper) && ConsoleBridge.Has("baddies_spawn");
            if (real)
            {
                c.StandAt(c.T(0, 2), Game1.right);
                ConsoleBridge.Run(null, "baddies_spawn", "Mudmaw");
                yield return Wait.Until(() => CombatLab.NearestBoss() != null, "Stardew Baddies spawns Mudmaw", 120);
                boss = CombatLab.NearestBoss();
                if (boss != null)
                    spawned.Add(boss);
            }
            else
            {
                c.Log("Stardew Baddies isn't loaded: a rock crab tagged as a boss stands in for one", StardewModdingAPI.LogLevel.Info);
                boss = Add(new StardewValley.Monsters.RockCrab(Vector2.Zero), 6, 0);
                boss.modData[CombatLab.KeyBoss] = "SelfTestBoss";
            }
            c.Require("there's a boss", boss != null);
            int bossBase = boss!.MaxHealth;
            cfg.BossHealthPercent = 50;
            yield return Wait.Ticks(10);
            c.CheckEqual("boss health 50% halves it", CombatDials.ScaledMax(bossBase, 50), boss.MaxHealth);
            if (boss.modData.ContainsKey(CombatLab.KeyBossMaxHealth))
                c.CheckEqual("the boss bar's max health follows", boss.MaxHealth.ToString(), boss.modData[CombatLab.KeyBossMaxHealth]);
            cfg.MonsterHealthPercent = 200;
            yield return Wait.Ticks(10);
            c.CheckEqual("the monster dial leaves the boss alone", CombatDials.ScaledMax(bossBase, 50), boss.MaxHealth);
            cfg.MonsterHealthPercent = 100;

            boss.Health -= 5;
            yield return Wait.Ticks(3);
            cfg.BossDamagePercent = 0;
            Unhurt();
            int before = c.Player.health;
            c.Player.takeDamage(10, true, boss);
            c.CheckEqual("boss damage 0% takes nothing", before, c.Player.health);
            cfg.BossDamagePercent = 100;
            yield return c.Show("Combat lab: boss fight");

            boss.Health = 0;
            c.Loc.characters.Remove(boss);
            yield return Wait.Ticks(5);
            var rec = lab.Last;
            c.Require("the fight was reported", rec != null);
            c.CheckEqual("the report names the boss", boss.modData[CombatLab.KeyBoss], rec!.BossId);
            c.CheckEqual("it's a win", "Defeated", rec.Result);
            c.Check("it counted the damage dealt", rec.DamageDealt >= 5, $"dealt {rec.DamageDealt}");
            c.Check("it counted the blocked hit", rec.Hits.Any(h => h.Blocked && h.Raw == 10), string.Join(", ", rec.HitBreakdown()));
            c.CheckEqual("it noted the boss health dial", 50, rec.BossHealthPercent);
            if (real)
                c.Check("it read the boss file", rec.File != null && rec.File.Health > 0, "no assets/bosses file with this Id");
            c.Check("fight-log.csv has the fight", File.Exists(lab.CsvPath) && File.ReadAllLines(lab.CsvPath).Length == 2 && File.ReadAllLines(lab.CsvPath)[0] == FightRecord.CsvHeader);

            c.Step("Debug tools off: no dials");
            cfg.DebugTools = false;
            cfg.MonsterDamagePercent = 0;
            c.Check("damage goes through with Debug tools off", Hit(crab, 20) > 0);
        }
        finally
        {
            foreach (var m in spawned)
                c.Loc.characters.Remove(m);
            c.Player.health = health;
            c.Player.temporarilyInvincible = false;
            lab.CsvPath = csv;
            c.Reset();
        }
    }

    private static IEnumerable<object?> KeepItemsScenario(TestContext c)
    {
        var cfg = c.S.Config;
        var scope = new ConfigScope(cfg);
        int money = c.Player.Money;
        var kept = new[] { ("(O)72", 5), ("(O)334", 30), ("(O)388", 99), ("(O)390", 99), ("(O)382", 40), ("(W)4", 1) };
        try
        {
            cfg.KeepItemsOnDeath = true;
            c.Step("carry diamonds, bars, wood, stone, coal and a sword with 10,000g into the mines");
            foreach (var (id, n) in kept)
                c.Give(id, n);
            c.Player.Money = 10_000;
            Game1.enterMine(10);
            yield return Wait.Until(() => Game1.currentLocation is StardewValley.Locations.MineShaft && !Game1.isWarping && !Game1.globalFade && StardewModdingAPI.Context.IsPlayerFree, "arrive on mine level 10");
            yield return Wait.Ticks(5);

            c.Step("faint");
            c.Player.takeDamage(c.Player.maxHealth * 10, true, null);
            yield return Wait.Until(() => Game1.killScreen || c.Player.health <= 0, "the player faints", 300);
            c.Check("the player fainted", Game1.killScreen || c.Player.health <= 0);
            yield return Wait.Until(() =>
            {
                // Click through the "you were found" messages like a player would.
                if (Game1.ticks % 20 == 0 && Game1.activeClickableMenu is StardewValley.Menus.DialogueBox box)
                    box.receiveLeftClick(0, 0);
                return !Game1.killScreen && !Game1.eventUp && Game1.CurrentEvent == null && StardewModdingAPI.Context.IsPlayerFree;
            }, "wake up after fainting", 60 * 90);
            yield return Wait.Ticks(10);
            c.Log($"woke up in {Game1.currentLocation?.Name}; gave back {c.S.KeepItems.LastRestored.Items} items and {c.S.KeepItems.LastRestored.Gold}g");

            foreach (var (id, n) in kept)
                c.CheckEqual($"still carrying {n} x {ItemRegistry.GetData(id)?.DisplayName ?? id}", n, c.Carried(id));
            c.CheckEqual("still has the 10,000g", 10_000, c.Player.Money);
            c.CheckEqual("nothing is left for Marlon to sell back", 0, c.Player.itemsLostLastDeath.Count);
            yield return c.Show("woke up after fainting, everything kept");
        }
        finally
        {
            c.Player.Money = money;
            c.Player.health = c.Player.maxHealth;
            c.Player.stamina = c.Player.MaxStamina;
            scope.Dispose();
            c.ClearBackpack();
        }
        c.Step("back to the scratch room");
        Game1.warpFarmer(TestContext.LocationName, (int)c.ScratchOrigin.X, (int)c.ScratchOrigin.Y + 2, false);
        yield return Wait.Until(() => Game1.currentLocation == c.Scratch && !Game1.isWarping && !Game1.globalFade, "back in the scratch room");
    }

    private static IEnumerable<object?> CreativeScenario(TestContext c)
    {
        var cfg = c.S.Config;
        var scope = new ConfigScope(cfg);
        int money = c.Player.Money;
        string configPath = Path.Combine(c.Helper.DirectoryPath, "config.json");
        byte[]? savedFile = File.Exists(configPath) ? File.ReadAllBytes(configPath) : null;
        try
        {
            c.Step("Creative mode off: no catalogs in the settings menu");
            cfg.CreativeMode = false;
            var menu = c.S.OpenMenu();
            c.Require("settings menu opens", menu != null);
            yield return Wait.Ticks(2);
            c.Check("no catalogs while it's off", !menu!.RowTexts.Any(t => t.StartsWith("Catalog:")));

            c.Step("turn Creative mode on in the menu");
            c.Click(menu, menu.RowOf(nameof(ModConfig.CreativeMode)));
            c.Check("Creative mode is on", cfg.CreativeMode);
            var catalogs = c.S.Catalogs.Catalogs();
            foreach (var cat in catalogs)
                c.Log($"catalog {cat.Name}: {cat.Items.Count} items");
            var baseGame = catalogs.FirstOrDefault(x => x.Name == CreativeCatalogs.BaseGame);
            c.Require("there's a base game catalog", baseGame.Items != null && baseGame.Items.Count > 500, $"{baseGame.Items?.Count ?? 0} items");
            foreach (var cat in catalogs)
                c.Check($"the menu shows the {cat.Name} catalog", menu.RowTexts.Any(t => t.StartsWith($"Catalog: {cat.Name} (")));
            foreach (var m in c.Helper.ModRegistry.GetAll().Where(m => m.Manifest.UniqueID.StartsWith("afterian.") && m.Manifest.UniqueID != "afterian.StardewModMaster"))
                c.Log($"{m.Manifest.Name}: {(catalogs.Any(x => x.ModId == m.Manifest.UniqueID) ? "has a catalog" : "adds no items")}");
            yield return c.Show("Creative mode catalogs");

            c.Step("open the base game catalog");
            string label = menu.RowTexts.First(t => t.StartsWith($"Catalog: {CreativeCatalogs.BaseGame} ("));
            c.Click(menu, menu.ButtonOf(label));
            yield return Wait.Until(() => Game1.activeClickableMenu is StardewValley.Menus.ShopMenu, "the catalog opens", 120);
            var shop = (StardewValley.Menus.ShopMenu)Game1.activeClickableMenu;
            c.Check("it lists the base game's items", shop.forSale.Count > 500, $"{shop.forSale.Count} for sale");
            c.Check("everything is free", shop.itemPriceAndStock.Values.All(v => v.Price == 0));
            yield return c.Show("base game catalog");

            c.Step("take a diamond with no money");
            c.Player.Money = 0;
            var diamond = shop.forSale.FirstOrDefault(s => s.QualifiedItemId == "(O)72");
            c.Require("the catalog has diamonds", diamond != null);
            c.Helper.Reflection.GetMethod(shop, "tryToPurchaseItem").Invoke<bool>(diamond!, null!, 1, 0, 0);
            bool got = shop.heldItem?.QualifiedItemId == "(O)72" || c.Carried("(O)72") > 0;
            c.Check("the player gets the diamond", got, $"held: {shop.heldItem?.QualifiedItemId ?? "nothing"}");
            c.CheckEqual("it cost nothing", 0, c.Player.Money);
            shop.heldItem = null;
            c.CloseMenu();
        }
        finally
        {
            if (Game1.activeClickableMenu != null)
                c.CloseMenu();
            c.Player.Money = money;
            scope.Dispose();
            if (savedFile != null)
                File.WriteAllBytes(configPath, savedFile);
            c.ClearBackpack();
        }
    }

    private static IEnumerable<object?> Report(TestContext c)
    {
        c.Step("write the debug report");
        string path = c.S.Diagnostics.WriteReport();
        c.Require("the report file exists", File.Exists(path), path);
        string text = File.ReadAllText(path);
        c.Check("it names the game and SMAPI versions", text.Contains("SMAPI ") && text.Contains("Game "));
        c.Check("it says whether Steam started the game", text.Contains("Started by Steam:"));
        c.Check("it has the online services status", text.Contains("Online services:"));
        c.Check("it lists Mod Master in the pack", text.Contains("Stardew Mod Master"));
        c.Check("it has the log section", text.Contains("Errors and warnings in the SMAPI log"));
        yield break;
    }
}
