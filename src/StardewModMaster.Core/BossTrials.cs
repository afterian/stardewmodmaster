using System.Text.Json;
using System.Text.Json.Serialization;

namespace StardewModMaster.Core;

// The boss trials: the play-tester's testing ground for Stardew Baddies' bosses. Baddies hands over each boss's data
// (its API's GetBossJson: the boss file with every default filled in); the plan below turns it into an ordered list of
// trials that walks the boss through every act and mechanic, and the game side (Testing/BossTrials.cs) plays them.
// Kept here, without the game, so `dotnet test` checks the plan.

/// <summary>The parts of a Stardew Baddies boss the trials use (names match its BossDef).</summary>
public sealed class BossSheet
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int MineLevel { get; set; }
    public int Health { get; set; }
    public int ContactDamage { get; set; }
    public double MoveSpeed { get; set; } = 2;
    public double WakeRangeTiles { get; set; } = 6;
    public int WakeMs { get; set; } = 1200;
    public int GapMs { get; set; } = 1000;
    public double Poise { get; set; } = 12;
    public int StaggerMs { get; set; } = 2500;
    public double StaggerDamageTaken { get; set; } = 1.5;
    public double HitWidth { get; set; }
    public double HitHeight { get; set; }
    public double ArenaRadius { get; set; }
    public List<MemberSheet> Members { get; set; } = new();
    public int RestEvery { get; set; }
    public int RestMs { get; set; } = 3000;
    public double RestDamageTaken { get; set; } = 1.25;
    public int AddHealth { get; set; } = 24;
    public TideSheet? Tide { get; set; }
    public List<PartSheet> Parts { get; set; } = new();
    public WorldSheet? World { get; set; }
    public LureSheet? Lure { get; set; }
    public List<PhaseSheet> Phases { get; set; } = new();
    public List<AttackSheet> Attacks { get; set; } = new();
    public List<DropSheet> Drops { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Reads Baddies' boss JSON (its API or a boss file). Null if it isn't one.</summary>
    public static BossSheet? Parse(string json)
    {
        try
        {
            var sheet = JsonSerializer.Deserialize<BossSheet>(json, Options);
            return sheet == null || string.IsNullOrWhiteSpace(sheet.Id) ? null : sheet;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"Bartholomew" for "Bartholomew, the Unreasonably Large Moose" (what Baddies' messages say).</summary>
    public string ShortName => Name.Split(',')[0];

    public AttackSheet? Attack(string id) => Attacks.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Phases in the order they start (highest health first).</summary>
    public List<PhaseSheet> PhasesInOrder => Phases.OrderByDescending(p => p.AtHealth).ToList();

    /// <summary>Health fraction at the top of a phase (0 = the start).</summary>
    public double PhaseTop(int phase) => phase <= 0 ? 1 : PhasesInOrder[phase - 1].AtHealth;

    /// <summary>Health fraction at the bottom of a phase.</summary>
    public double PhaseBottom(int phase) => phase >= Phases.Count ? 0 : PhasesInOrder[phase].AtHealth;

    /// <summary>
    /// A safe health fraction for working in a phase: a quarter of the way down it, and above any finisher that phase
    /// can force, so trials never cross into the next phase or set off the finisher by accident.
    /// </summary>
    public double WorkingHealth(int phase)
    {
        double top = PhaseTop(phase), bottom = PhaseBottom(phase);
        double h = top - (top - bottom) * 0.25;
        foreach (var a in Attacks.Where(a => a.ForceAtHealth > 0 && a.ForceAtHealth < top))
            h = Math.Max(h, Math.Min(top - 0.01, a.ForceAtHealth + (top - a.ForceAtHealth) / 2));
        return h;
    }

    /// <summary>
    /// True when the attack may come in this phase. With no broken groups given, parts are ignored (the plan tests every
    /// attack); with no conditions given, its When is ignored (the plan forces attacks whatever the tide).
    /// </summary>
    public bool AvailableIn(AttackSheet a, int phase, ISet<string>? brokenGroups = null, ICollection<string>? conditions = null)
        => !a.FollowUpOnly && phase >= a.FromPhase && phase <= a.UntilPhase
           && (a.NeedsPart == null || brokenGroups == null || !brokenGroups.Contains(a.NeedsPart))
           && (a.NeedsBroken == null || brokenGroups == null || brokenGroups.Contains(a.NeedsBroken))
           && (string.IsNullOrEmpty(a.When) || conditions == null || conditions.Contains(a.When, StringComparer.OrdinalIgnoreCase));

    /// <summary>The group a part breaks with (its own id when it has none).</summary>
    public static string GroupOf(PartSheet p) => string.IsNullOrEmpty(p.Group) ? p.Id : p.Group;

    /// <summary>True when the boss has a tide, so low tide strands it (a hold that can expose parts).</summary>
    public bool Strands => Tide != null;

    /// <summary>The attacks a forced attack chains into (a double charge's charge back), first one included.</summary>
    public List<AttackSheet> Chain(AttackSheet first)
    {
        var chain = new List<AttackSheet> { first };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { first.Id };
        var a = first;
        while (a.FollowUp != null && Attack(a.FollowUp) is { } next && seen.Add(next.Id))
        {
            chain.Add(next);
            a = next;
        }
        return chain;
    }

    /// <summary>Half the boss's hit box width in tiles (the vanilla slime box is about a tile).</summary>
    public double BodyRadiusTiles => HitWidth > 0 ? HitWidth / 2 : 0.6;
}

public sealed class ZoneSheet
{
    /// <summary>Circle, Ring, Line, Cross, Cone, Arc, Rays, Lanes, Bar (kept as text, so new shapes still read).</summary>
    public string Shape { get; set; } = "Circle";
    public int Radius { get; set; }
    public int InnerRadius { get; set; }
    public int Length { get; set; }
    public int Width { get; set; } = 1;
    public int Offset { get; set; }
    public bool Tracks { get; set; }
    public int Count { get; set; } = 1;
    public int Spread { get; set; } = 2;
    public bool OnSelf { get; set; }
    public int Rays { get; set; } = 4;
    public int Gap { get; set; }
    public bool Hidden { get; set; }
}

public sealed class AttackSheet
{
    public string Id { get; set; } = "";
    public int WindupMs { get; set; }
    public int TrackMs { get; set; }
    public int HoldMs { get; set; }
    public int StrikeMs { get; set; }
    public int RecoveryMs { get; set; }
    public ZoneSheet Zone { get; set; } = new();
    public int Damage { get; set; }
    public int Knockback { get; set; }
    public bool Dash { get; set; }
    public string? WeakenedWithout { get; set; }
    public double WeakenedDamage { get; set; } = 0.5;
    public int SummonAdds { get; set; }
    public string? SummonNeedsPart { get; set; }
    public int FromPhase { get; set; }
    public int UntilPhase { get; set; } = 99;
    public string? NeedsPart { get; set; }
    public string? FollowUp { get; set; }
    public bool FollowUpOnly { get; set; }
    public double ForceAtHealth { get; set; }
    public bool OpenDuringHold { get; set; }
    public int SlowMs { get; set; }
    public int SlowFromPhase { get; set; }
    public int Patches { get; set; }
    public int PatchMs { get; set; } = 6000;
    public double RecoveryDamageTaken { get; set; } = 1.25;
    public bool Shielded { get; set; }
    public double Teleport { get; set; }
    public string? Lead { get; set; }
    public string? Axis { get; set; }
    public string? When { get; set; }
    public string? NeedsBroken { get; set; }
    public string? FewerWith { get; set; }
    public bool MoveToZone { get; set; }
    public bool Dive { get; set; }
    public bool Grab { get; set; }
    public int GrabMs { get; set; } = 4000;
    public bool Gaze { get; set; }
    public bool GazeFromBehind { get; set; }
    public int FreezeMs { get; set; } = 1500;
    public double Pull { get; set; }
    public int SafeSpots { get; set; }
    public int Rocks { get; set; }
    public int Decoys { get; set; }
    public bool AimRandom { get; set; }
    public int RestAfterMs { get; set; }
    public double MinRange { get; set; }

    /// <summary>True when a hit in <paramref name="phase"/> slows the player.</summary>
    public bool SlowsIn(int phase) => SlowMs > 0 && phase >= SlowFromPhase;

    /// <summary>Damage a hit should do at Normal difficulty (the trials play at Normal), with its part group broken or not.</summary>
    public int NormalDamage(bool weakened) => Damage <= 0 ? 0 : Math.Max(1, (int)Math.Round(Damage * (weakened ? WeakenedDamage : 1)));

    /// <summary>Pushes players (a zero-damage attack always pushes), unless it stares or grabs instead.</summary>
    public bool Pushes => !Gaze && !Grab && (Knockback > 0 || Damage <= 0);

    /// <summary>The player's way out is a safe tile inside the zone (a glowing ring, a rock's shadow), not leaving it.</summary>
    public bool HasSafeTiles => SafeSpots > 0 || Rocks > 0;
}

public sealed class PhaseSheet
{
    public double AtHealth { get; set; } = 0.5;
    public AttackSheet Roar { get; set; } = new() { Id = "phase-roar" };
    public int Adds { get; set; }
    public double PaceScale { get; set; } = 1;
    public int RestEvery { get; set; }
    public int RestMs { get; set; } = 3000;
    public string Message { get; set; } = "";
}

public sealed class PartSheet
{
    public string Id { get; set; } = "";
    public string Group { get; set; } = "";
    public int Hits { get; set; } = 6;
    public List<string> ExposedDuring { get; set; } = new();
    public string? Drop { get; set; }
    public int FlinchMs { get; set; } = 1500;
}

public sealed class WorldSheet
{
    public string Location { get; set; } = "Forest";
    public int TileX { get; set; }
    public int TileY { get; set; }
}

public sealed class LureSheet
{
    public List<int> Categories { get; set; } = new();
    public List<string> Items { get; set; } = new();
    public double RangeTiles { get; set; } = 10;
    public int SniffMs { get; set; } = 900;
    public int EatMs { get; set; } = 5000;
    public double DamageTaken { get; set; } = 1.25;
    public bool Walk { get; set; } = true;
    public string Message { get; set; } = "{0} smells something tasty...";

    /// <summary>An everyday item that works as bait: an apple for fruit, a sunfish for fish, an emerald for gems ...</summary>
    public string? Bait()
    {
        foreach (int cat in Categories)
            if (CategoryBait.TryGetValue(cat, out string? id))
                return id;
        return Items.FirstOrDefault();
    }

    private static readonly Dictionary<int, string> CategoryBait = new()
    {
        [-79] = "(O)613", // apple
        [-75] = "(O)24",  // parsnip
        [-4] = "(O)145",  // sunfish
        [-2] = "(O)60",   // emerald
        [-12] = "(O)330", // clay
        [-81] = "(O)16",  // wild horseradish
        [-5] = "(O)176",  // egg
        [-6] = "(O)184",  // milk
    };
}

public sealed class MemberSheet
{
    public string Id { get; set; } = "";
    public double Offset { get; set; }
}

public sealed class TideSheet
{
    public List<int> CycleMs { get; set; } = new() { 40000 };
    public double LowShare { get; set; } = 0.4;
    public int WarnMs { get; set; } = 3000;
    public List<int> StrandMs { get; set; } = new() { 2500 };
    public double StrandDamageTaken { get; set; } = 1.5;
    public double HighDamageTaken { get; set; } = 0.5;

    /// <summary>A per-phase value (the last one repeats), as Baddies' TideClock reads it.</summary>
    public static int ForPhase(List<int> values, int phase, int fallback)
        => values.Count == 0 ? fallback : values[Math.Clamp(phase, 0, values.Count - 1)];
}

public sealed class DropSheet
{
    public string ItemId { get; set; } = "";
    public int Min { get; set; } = 1;
    public int Max { get; set; } = 1;
    public double Chance { get; set; } = 1;
}

/// <summary>What a trial does.</summary>
public enum TrialKind
{
    /// <summary>Asleep and harmless far away; wakes when a player comes close; then its body hurts on contact.</summary>
    Wake,
    /// <summary>Which attacks the boss would pick in this phase.</summary>
    Gating,
    /// <summary>The attack (and its follow-ups) hits a player standing in its locked zone: damage, push, slow, patches, adds, dash, recovery bonus.</summary>
    Hit,
    /// <summary>The same attack misses a player who stepped out of the zone once it locked.</summary>
    Dodge,
    /// <summary>Enough quick hits during a windup stagger the boss: the attack is cancelled and it takes bonus damage.</summary>
    Stagger,
    /// <summary>A charge into a tree stops at the tree (the player behind it is safe) and jams the boss there.</summary>
    StuckTree,
    /// <summary>Fruit on the ground: it sniffs, walks over and eats it, open the whole time; once per act.</summary>
    Lure,
    /// <summary>A Smelly Lure put down from the Hunter's kit does the same.</summary>
    LureKit,
    /// <summary>A Snare from the Hunter's kit holds it when it walks over it; once per act.</summary>
    Snare,
    /// <summary>Health below the threshold: the roar (it can't be hurt), its adds and message, the new phase.</summary>
    PhaseChange,
    /// <summary>A tired act: it sits down after every so many attacks.</summary>
    Rest,
    /// <summary>A part breaks after enough hits while it's exposed (not before): flinch and its drop.</summary>
    PartBreak,
    /// <summary>With its part group broken, the attack that needs them is weaker.</summary>
    Weakened,
    /// <summary>With the part broken, the attack summons nothing.</summary>
    NoSummon,
    /// <summary>A finisher comes on its own at its health, once.</summary>
    Finisher,
    /// <summary>The tide goes out (it's stranded, open) and comes back in (its body out of reach); attacks follow the tide.</summary>
    Tide,
    /// <summary>With parts of a group broken, the attack's zone has fewer pieces (one ray per open eye).</summary>
    Fewer,
    /// <summary>The kill: drops, kill record, rewards, the fight report (and a mine boss's chest).</summary>
    Death,
}

/// <summary>One step of a boss's trials.</summary>
public sealed record Trial(TrialKind Kind, int Phase, string? Attack = null, string? Part = null)
{
    /// <summary>"Act 2 / antler-sweep / hits" for the report.</summary>
    public string Title
    {
        get
        {
            string what = Kind switch
            {
                TrialKind.Wake => "wakes up",
                TrialKind.Gating => "picks only this act's attacks",
                TrialKind.Hit => $"{Attack} hits a player in its zone",
                TrialKind.Dodge => $"{Attack} misses a player who stepped out",
                TrialKind.Stagger => "staggers after quick hits",
                TrialKind.StuckTree => $"{Attack} into a tree gets stuck",
                TrialKind.Lure => "is lured by fruit, once per act",
                TrialKind.LureKit => "is lured by a Smelly Lure",
                TrialKind.Snare => "is caught by a Snare, once per act",
                TrialKind.PhaseChange => "roars into the act",
                TrialKind.Rest => "rests between attacks",
                TrialKind.PartBreak => $"{Part} breaks",
                TrialKind.Weakened => $"{Attack} is weaker without {Part}",
                TrialKind.NoSummon => $"{Attack} summons nothing without the {Part}",
                TrialKind.Finisher => $"{Attack} comes at its health, once",
                TrialKind.Tide => "the tide goes out and comes back in",
                TrialKind.Fewer => $"{Attack} has fewer pieces without its {Part}",
                TrialKind.Death => "dies and drops its rewards",
                _ => Kind.ToString(),
            };
            return $"Act {Phase + 1} / {what}";
        }
    }
}

/// <summary>Turns a boss's data into the ordered list of trials that walks it through every act and mechanic.</summary>
public static class BossTrialPlan
{
    public static List<Trial> For(BossSheet b)
    {
        var plan = new List<Trial> { new(TrialKind.Wake, 0) };
        int last = b.Phases.Count;
        var tested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool stuckTried = false;
        foreach (int p in Enumerable.Range(0, last + 1))
        {
            if (p > 0)
                plan.Add(new(TrialKind.PhaseChange, p));
            plan.Add(new(TrialKind.Gating, p));

            foreach (var a in b.Attacks.Where(a => a.ForceAtHealth <= 0 && b.AvailableIn(a, p)))
            {
                bool first = tested.Add(a.Id);
                // An attack that changes in a later act (the splashes that slow from Act 2) is played again there.
                bool changed = !first && a.SlowMs > 0 && a.SlowFromPhase == p;
                if (first || changed)
                    plan.Add(new(TrialKind.Hit, p, a.Id));
                if (first)
                    plan.Add(new(TrialKind.Dodge, p, a.Id));
            }

            if (p == 0)
                plan.Add(new(TrialKind.Stagger, 0));
            if (!stuckTried && b.World != null && b.Attacks.FirstOrDefault(a => a.Dash && b.AvailableIn(a, p)) is { } dash)
            {
                stuckTried = true;
                plan.Add(new(TrialKind.StuckTree, p, dash.Id));
            }
            if (b.Lure != null && p == 0)
                plan.Add(new(TrialKind.Lure, p));
            if (b.Lure is { Items.Count: > 0 } && p == Math.Min(1, last))
                plan.Add(new(TrialKind.LureKit, p));
            if (b.World != null && b.MoveSpeed > 0 && p == 0)
                plan.Add(new(TrialKind.Snare, p));
            if (p == 0 ? b.RestEvery > 0 : b.PhasesInOrder[p - 1].RestEvery > 0)
                plan.Add(new(TrialKind.Rest, p));
            if (b.Tide != null && p == 0)
                plan.Add(new(TrialKind.Tide, p));

            if (p == last)
            {
                // Parts last: breaking them changes the attacks (weaker, gone), so everything else is tested first.
                var broken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var part in b.Parts)
                {
                    if (ExposerOf(b, part) == null)
                        continue;
                    plan.Add(new(TrialKind.PartBreak, p, ExposerOf(b, part), part.Id));
                    var group = BossSheet.GroupOf(part);
                    var inGroup = b.Parts.Where(x => BossSheet.GroupOf(x).Equals(group, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (inGroup.Count > 1 && inGroup[0] == part)
                        foreach (var a in b.Attacks.Where(a => group.Equals(a.FewerWith, StringComparison.OrdinalIgnoreCase) && b.AvailableIn(a, p)).Take(1))
                            plan.Add(new(TrialKind.Fewer, p, a.Id, group));
                    if (inGroup.Last() != part)
                        continue;
                    broken.Add(group);
                    foreach (var a in b.Attacks.Where(a => a.Damage > 0 && group.Equals(a.WeakenedWithout, StringComparison.OrdinalIgnoreCase)).Take(1))
                        plan.Add(new(TrialKind.Weakened, p, a.Id, group));
                    foreach (var a in b.Attacks.Where(a => a.SummonAdds > 0 && part.Id.Equals(a.SummonNeedsPart, StringComparison.OrdinalIgnoreCase)).Take(1))
                        plan.Add(new(TrialKind.NoSummon, p, a.Id, part.Id));
                }
                if (broken.Count > 0 && b.Attacks.Any(a => a.NeedsPart != null && broken.Contains(a.NeedsPart) || a.NeedsBroken != null && broken.Contains(a.NeedsBroken)))
                    plan.Add(new(TrialKind.Gating, p, Part: string.Join(",", broken)));
            }

            foreach (var a in b.Attacks.Where(a => a.ForceAtHealth > 0 && a.ForceAtHealth < b.PhaseTop(p) && a.ForceAtHealth > b.PhaseBottom(p)))
                plan.Add(new(TrialKind.Finisher, p, a.Id));
        }
        plan.Add(new(TrialKind.Death, last));
        return plan;
    }

    /// <summary>
    /// What exposes the part for the trials: an attack's recovery, or the tide's stranding ("stranded"). Null when only
    /// something else does (a lure's eating), which the part trials don't use.
    /// </summary>
    public static string? ExposerOf(BossSheet b, PartSheet part)
        => part.ExposedDuring.FirstOrDefault(id => b.Attack(id) != null)
           ?? (b.Strands && part.ExposedDuring.Contains(Stranded, StringComparer.OrdinalIgnoreCase) ? Stranded : null);

    public const string Stranded = "stranded";

    /// <summary>Which attacks the boss should pick on its own in a phase, given the groups broken so far and what's true now (the tide).</summary>
    public static Dictionary<string, bool> Expected(BossSheet b, int phase, ISet<string> brokenGroups, ICollection<string>? conditions = null)
        => b.Attacks.Where(a => !a.FollowUpOnly).ToDictionary(a => a.Id, a => b.AvailableIn(a, phase, brokenGroups, conditions ?? Array.Empty<string>()));
}

/// <summary>A strike as Stardew Baddies logs it: "strike:belly-flop:tiles=9:hit=1:damage=20:slow=0:knockback=0:stuck=".</summary>
public sealed record StrikeEvent(string Attack, int Tiles, int Hit, int Damage, int SlowMs, int Knockback, string Stuck)
{
    public static StrikeEvent? Parse(string line)
    {
        var parts = line.Split(':');
        if (parts.Length < 2 || parts[0] != "strike")
            return null;
        var values = new Dictionary<string, string>();
        foreach (string p in parts.Skip(2))
        {
            int eq = p.IndexOf('=');
            if (eq > 0)
                values[p[..eq]] = p[(eq + 1)..];
        }
        int I(string k) => values.TryGetValue(k, out var v) && int.TryParse(v, out int n) ? n : 0;
        return new StrikeEvent(parts[1], I("tiles"), I("hit"), I("damage"), I("slow"), I("knockback"), values.TryGetValue("stuck", out var s) ? s : "");
    }
}
