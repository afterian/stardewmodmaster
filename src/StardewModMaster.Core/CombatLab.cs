using System.Globalization;

namespace StardewModMaster.Core;

/// <summary>The Combat lab's dial maths (health and damage percentages), kept here so it's tested without the game.</summary>
public static class CombatDials
{
    /// <summary>Max health for a monster whose own max health is <paramref name="baseMax"/>, at a dial of <paramref name="percent"/>.</summary>
    public static int ScaledMax(int baseMax, int percent) => Math.Max(1, (int)Math.Round(baseMax * percent / 100.0, MidpointRounding.AwayFromZero));

    /// <summary>Current health after max health changes, keeping the same fraction (never 0: that would kill it).</summary>
    public static int Rescaled(int health, int oldMax, int newMax)
    {
        if (oldMax <= 0)
            return Math.Max(1, newMax);
        double fraction = Math.Clamp(health / (double)oldMax, 0, 1);
        return Math.Clamp((int)Math.Round(newMax * fraction, MidpointRounding.AwayFromZero), 1, Math.Max(1, newMax));
    }

    /// <summary>A hit's damage at a dial; 0% means no damage, anything else at least 1.</summary>
    public static int ScaledDamage(int damage, int percent)
    {
        if (percent <= 0 || damage <= 0)
            return 0;
        return Math.Max(1, (int)Math.Round(damage * percent / 100.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>A value in a boss file that would give, at 100%, what the dial gives now.</summary>
    public static int BakedIn(int fileValue, int percent) => fileValue <= 0 ? fileValue : Math.Max(1, (int)Math.Round(fileValue * percent / 100.0, MidpointRounding.AwayFromZero));
}

/// <summary>One hit a player took during a boss fight.</summary>
public sealed record FightHit(double AtSeconds, string Source, int Raw, int Taken, bool Blocked);

/// <summary>The numbers in a boss file (so a report can say what to write there).</summary>
public sealed record BossFileValues(string File, int Health, int ContactDamage, IReadOnlyDictionary<string, int> AttackDamage, int MineLevel = 0, double WakeRangeTiles = 0, string Id = "", string Name = "", string WorldLocation = "");

/// <summary>Everything one boss fight recorded, and the report built from it.</summary>
public sealed class FightRecord
{
    public string BossId { get; init; } = "";
    public string BossName { get; init; } = "";
    public string Location { get; init; } = "";
    public string Difficulty { get; init; } = "?";
    public int BossHealthPercent { get; init; } = 100;
    public int BossDamagePercent { get; init; } = 100;
    public int MonsterDamagePercent { get; init; } = 100;
    public int BossMaxHealth { get; set; }
    public int PlayerMaxHealth { get; init; }
    public string Weapon { get; init; } = "";
    public double Seconds { get; set; }
    public int DamageDealt { get; set; }
    public int HitsLanded { get; set; }
    public int Fainted { get; set; }
    public string Result { get; set; } = "";
    public List<FightHit> Hits { get; } = new();
    public BossFileValues? File { get; set; }

    public int DamageTaken => Hits.Sum(h => h.Taken);

    public static string Clock(double seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";

    /// <summary>Hits per source: "belly-flop 3x (54)".</summary>
    public IEnumerable<string> HitBreakdown() => Hits
        .GroupBy(h => h.Source)
        .OrderByDescending(g => g.Sum(h => h.Raw))
        .Select(g => $"{g.Key} {g.Count()}x ({(g.All(h => h.Blocked) ? g.Sum(h => h.Raw) + " blocked" : g.Sum(h => h.Taken).ToString())})");

    /// <summary>A short line for the HUD.</summary>
    public string Headline() =>
        $"{BossName}: {Result} in {Clock(Seconds)}. You dealt {DamageDealt}, took {DamageTaken} in {Hits.Count} hit(s).";

    /// <summary>The full report, a few lines (console and the on-screen box).</summary>
    public List<string> Lines()
    {
        var lines = new List<string>
        {
            Headline(),
            $"Difficulty {Difficulty}; dials: boss health {BossHealthPercent}%, boss damage {BossDamagePercent}%, monster damage {MonsterDamagePercent}%.",
            $"Boss health {BossMaxHealth}; {HitsLanded} hit(s) landed, {(HitsLanded > 0 ? DamageDealt / HitsLanded : 0)} per hit{(Seconds > 1 ? $", {DamageDealt / Seconds:0.#} per second" : "")}. Weapon: {(Weapon.Length > 0 ? Weapon : "none")}.",
            Hits.Count == 0
                ? $"You took no hits (health {PlayerMaxHealth})."
                : $"Hits taken: {string.Join(", ", HitBreakdown())}. Biggest {Hits.Max(h => h.Taken)} of your {PlayerMaxHealth} health.{(Fainted > 0 ? " You fainted." : "")}",
        };
        if (File != null && (BossHealthPercent != 100 || BossDamagePercent != 100))
        {
            var parts = new List<string>();
            if (BossHealthPercent != 100)
                parts.Add($"Health {File.Health} -> {CombatDials.BakedIn(File.Health, BossHealthPercent)}");
            if (BossDamagePercent != 100)
            {
                parts.Add($"ContactDamage {File.ContactDamage} -> {CombatDials.BakedIn(File.ContactDamage, BossDamagePercent)}");
                foreach (var (attack, dmg) in File.AttackDamage.Where(a => a.Value > 0))
                    parts.Add($"{attack} Damage {dmg} -> {CombatDials.BakedIn(dmg, BossDamagePercent)}");
            }
            lines.Add($"To make these dials the default, in {File.File}: {string.Join("; ", parts)}.");
        }
        return lines;
    }

    public const string CsvHeader = "when,boss,location,result,seconds,difficulty,boss_health_pct,boss_damage_pct,monster_damage_pct,boss_max_health,damage_dealt,hits_landed,damage_taken,hits_taken,biggest_hit,player_max_health,fainted,weapon,hits_by_source";

    public string CsvLine(DateTime when)
    {
        string[] cells =
        {
            when.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), BossName, Location, Result,
            Seconds.ToString("0.0", CultureInfo.InvariantCulture), Difficulty,
            BossHealthPercent.ToString(), BossDamagePercent.ToString(), MonsterDamagePercent.ToString(), BossMaxHealth.ToString(),
            DamageDealt.ToString(), HitsLanded.ToString(), DamageTaken.ToString(), Hits.Count.ToString(),
            (Hits.Count > 0 ? Hits.Max(h => h.Taken) : 0).ToString(), PlayerMaxHealth.ToString(), Fainted.ToString(), Weapon,
            string.Join("; ", HitBreakdown()),
        };
        return string.Join(",", cells.Select(Csv));
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// The fight as JSON for play-tests (the test API's FightJson): boss, result, seconds, damage dealt, dials, every hit,
    /// and hits grouped by attack with raw and taken damage. <see cref="FromJson"/> reads it back.
    /// </summary>
    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(new FightJsonData
    {
        BossId = BossId,
        BossName = BossName,
        Location = Location,
        Difficulty = Difficulty,
        Result = Result,
        Seconds = Math.Round(Seconds, 2),
        BossMaxHealth = BossMaxHealth,
        PlayerMaxHealth = PlayerMaxHealth,
        Weapon = Weapon,
        DamageDealt = DamageDealt,
        HitsLanded = HitsLanded,
        DamageTaken = DamageTaken,
        Fainted = Fainted,
        Dials = new FightJsonDials { BossHealth = BossHealthPercent, BossDamage = BossDamagePercent, MonsterDamage = MonsterDamagePercent },
        HitsByAttack = Hits.GroupBy(h => h.Source).Select(g => new FightJsonAttack
        {
            Attack = g.Key,
            Count = g.Count(),
            Raw = g.Sum(h => h.Raw),
            Taken = g.Sum(h => h.Taken),
            Blocked = g.Count(h => h.Blocked),
        }).OrderByDescending(a => a.Raw).ToList(),
        Hits = Hits.Select(h => new FightJsonHit { AtSeconds = Math.Round(h.AtSeconds, 2), Source = h.Source, Raw = h.Raw, Taken = h.Taken, Blocked = h.Blocked }).ToList(),
    }, JsonOptions);

    /// <summary>Reads <see cref="ToJson"/> back. Null if it isn't a fight.</summary>
    public static FightRecord? FromJson(string json)
    {
        try
        {
            var d = System.Text.Json.JsonSerializer.Deserialize<FightJsonData>(json, JsonOptions);
            if (d == null)
                return null;
            var r = new FightRecord
            {
                BossId = d.BossId,
                BossName = d.BossName,
                Location = d.Location,
                Difficulty = d.Difficulty,
                BossHealthPercent = d.Dials.BossHealth,
                BossDamagePercent = d.Dials.BossDamage,
                MonsterDamagePercent = d.Dials.MonsterDamage,
                PlayerMaxHealth = d.PlayerMaxHealth,
                Weapon = d.Weapon,
                BossMaxHealth = d.BossMaxHealth,
                Seconds = d.Seconds,
                DamageDealt = d.DamageDealt,
                HitsLanded = d.HitsLanded,
                Fainted = d.Fainted,
                Result = d.Result,
            };
            r.Hits.AddRange(d.Hits.Select(h => new FightHit(h.AtSeconds, h.Source, h.Raw, h.Taken, h.Blocked)));
            return r;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private sealed class FightJsonData
    {
        public string BossId { get; set; } = "";
        public string BossName { get; set; } = "";
        public string Location { get; set; } = "";
        public string Difficulty { get; set; } = "?";
        public string Result { get; set; } = "";
        public double Seconds { get; set; }
        public int BossMaxHealth { get; set; }
        public int PlayerMaxHealth { get; set; }
        public string Weapon { get; set; } = "";
        public int DamageDealt { get; set; }
        public int HitsLanded { get; set; }
        public int DamageTaken { get; set; }
        public int Fainted { get; set; }
        public FightJsonDials Dials { get; set; } = new();
        public List<FightJsonAttack> HitsByAttack { get; set; } = new();
        public List<FightJsonHit> Hits { get; set; } = new();
    }

    private sealed class FightJsonDials
    {
        public int BossHealth { get; set; } = 100;
        public int BossDamage { get; set; } = 100;
        public int MonsterDamage { get; set; } = 100;
    }

    private sealed class FightJsonAttack
    {
        public string Attack { get; set; } = "";
        public int Count { get; set; }
        public int Raw { get; set; }
        public int Taken { get; set; }
        public int Blocked { get; set; }
    }

    private sealed class FightJsonHit
    {
        public double AtSeconds { get; set; }
        public string Source { get; set; } = "";
        public int Raw { get; set; }
        public int Taken { get; set; }
        public bool Blocked { get; set; }
    }

    private static string Csv(string cell) =>
        cell.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
}

/// <summary>Reads the numbers a report needs out of a boss file (JSON with // comments), without a JSON library.</summary>
public static class BossFileReader
{
    public static BossFileValues? Read(string fileName, string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            var root = doc.RootElement;
            int Int(System.Text.Json.JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
            var attacks = new Dictionary<string, int>();
            if (root.TryGetProperty("Attacks", out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var a in list.EnumerateArray())
                    if (a.TryGetProperty("Id", out var id) && id.GetString() is { } name)
                        attacks[name] = Int(a, "Damage");
            double wake = root.TryGetProperty("WakeRangeTiles", out var w) && w.TryGetDouble(out double wv) ? wv : 0;
            string Str(System.Text.Json.JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
            string world = root.TryGetProperty("World", out var wd) && wd.ValueKind == System.Text.Json.JsonValueKind.Object ? Str(wd, "Location") : "";
            if (world.Length == 0 && root.TryGetProperty("World", out var w2) && w2.ValueKind == System.Text.Json.JsonValueKind.Object)
                world = "?";
            return new BossFileValues(fileName, Int(root, "Health"), Int(root, "ContactDamage"), attacks, Int(root, "MineLevel"), wake,
                Str(root, "Id"), Str(root, "Name"), world);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The "Id" of a boss file, or null.</summary>
    public static string? IdOf(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions
            {
                CommentHandling = System.Text.Json.JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            return doc.RootElement.TryGetProperty("Id", out var id) ? id.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

/// <summary>One boss the Combat lab can fight: its Id and how the picker shows it.</summary>
public sealed record TestBoss(string Id, string Label, int MineLevel, string WorldLocation, string Mod = "")
{
    public bool IsWorld => MineLevel <= 0 && WorldLocation.Length > 0 && Mod.Length == 0;

    /// <summary>A boss fight another mod added through the test API (the Hollow Wolf from Stardew Alchemy): that mod starts it.</summary>
    public bool FromMod => Mod.Length > 0;
}

/// <summary>
/// The Combat lab's boss picker: every boss Stardew Baddies has a file for, mine bosses by floor, then world bosses,
/// then the boss fights other mods add through the test API (<see cref="AddFromMod"/>). Filled from Baddies'
/// assets/bosses folder when the game starts; until then (or without Baddies) Mudmaw and the mods' bosses.
/// </summary>
public static class TestBosses
{
    private static readonly TestBoss Default = new("Mudmaw", "Floor 10: Mudmaw", 10, "");
    private static List<TestBoss> baddies = new() { Default };
    private static readonly List<TestBoss> fromMods = new();
    private static List<TestBoss> all = new() { Default };

    public static IReadOnlyList<TestBoss> All => all;

    public static IReadOnlyList<string> Labels => all.Select(b => b.Label).ToList();

    /// <summary>Replaces the list (bosses without an Id are left out; an empty list keeps Mudmaw).</summary>
    public static void Set(IEnumerable<BossFileValues> files)
    {
        var list = files.Where(f => f.Id.Length > 0)
            .GroupBy(f => f.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .Select(f => new TestBoss(f.Id, LabelFor(f), f.MineLevel, f.WorldLocation))
            .OrderBy(b => b.MineLevel > 0 ? 0 : b.WorldLocation.Length > 0 ? 1 : 2)
            .ThenBy(b => b.MineLevel)
            .ThenBy(b => b.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
        baddies = list.Count > 0 ? list : new List<TestBoss> { Default };
        all = baddies.Concat(fromMods).ToList();
    }

    /// <summary>
    /// Adds (or renames) a boss fight from another mod, at the end of the list as "Name (Mod)". <paramref name="id"/>
    /// should be the mod's own ("alchemy:hollow-wolf"). Returns the entry.
    /// </summary>
    public static TestBoss AddFromMod(string id, string name, string modName)
    {
        var boss = new TestBoss(id, $"{name} ({modName})", 0, "", modName);
        fromMods.RemoveAll(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase));
        fromMods.Add(boss);
        all = baddies.Concat(fromMods).ToList();
        return boss;
    }

    /// <summary>Tests only: forgets the mods' bosses.</summary>
    public static void ClearModsForTests()
    {
        fromMods.Clear();
        all = baddies.ToList();
    }

    public static string LabelFor(BossFileValues f)
    {
        string name = f.Name.Length > 0 ? ShortName(f.Name) : f.Id;
        if (f.MineLevel > 0)
            return $"Floor {f.MineLevel}: {name}";
        if (f.WorldLocation.Length > 0)
            return $"World: {name}";
        return name;
    }

    /// <summary>"Mudmaw, the Bog Slime" -> "Mudmaw"; "Bartholomew, the Unreasonably Large Moose" -> "Bartholomew".</summary>
    public static string ShortName(string name)
    {
        int comma = name.IndexOf(',');
        return comma > 0 ? name[..comma].Trim() : name.Trim();
    }

    /// <summary>Where a boss Id sits in the list; 0 when it isn't there.</summary>
    public static int IndexOf(string? id)
    {
        int i = all.FindIndex(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase));
        return Math.Max(0, i);
    }

    public static string IdAt(int index) => all[Math.Clamp(index, 0, all.Count - 1)].Id;

    public static TestBoss Find(string? id) => all[IndexOf(id)];
}
