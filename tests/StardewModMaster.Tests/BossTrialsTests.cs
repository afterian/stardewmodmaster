using StardewModMaster.Core;

namespace StardewModMaster.Tests;

/// <summary>The boss trial plan, against copies of Stardew Baddies' boss files (Fixtures/; refresh them when bosses change).</summary>
public class BossTrialsTests
{
    private static BossSheet Load(string file)
        => BossSheet.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file)))
           ?? throw new InvalidOperationException(file + " didn't parse");

    private static BossSheet Moose => Load("bartholomew.json");
    private static BossSheet Mudmaw => Load("mudmaw.json");
    private static BossSheet Tide => Load("tidebeast.json");
    private static BossSheet Guest => Load("guest.json");

    private static IEnumerable<string> AllFiles => Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "*.json").Select(Path.GetFileName)!;

    [Fact]
    public void Boss_files_parse_with_defaults_filled_in()
    {
        var m = Moose;
        Assert.Equal("Bartholomew", m.Id);
        Assert.Equal(8, m.Attacks.Count);
        Assert.Equal("Line", m.Attack("antler-charge")!.Zone.Shape);
        Assert.Equal(1.25, m.Phases[0].Roar.RecoveryDamageTaken); // a default
        Assert.NotNull(m.World);
        Assert.NotNull(m.Lure);
        Assert.Equal("Bartholomew", m.ShortName);
    }

    [Fact]
    public void Baddies_api_json_with_enum_names_parses()
    {
        var s = BossSheet.Parse("""{"Id":"X","Name":"X","Health":10,"Attacks":[{"Id":"a","Zone":{"Shape":"Ring","Radius":3}}]}""");
        Assert.Equal("Ring", s!.Attacks[0].Zone.Shape);
        Assert.Null(BossSheet.Parse("not json"));
        Assert.Null(BossSheet.Parse("{}"));
    }

    [Fact]
    public void Every_attack_is_hit_and_dodged_in_the_first_act_it_comes_in()
    {
        var plan = BossTrialPlan.For(Moose);
        foreach (var a in Moose.Attacks.Where(a => !a.FollowUpOnly && a.ForceAtHealth <= 0))
        {
            Assert.Contains(new Trial(TrialKind.Hit, a.FromPhase, a.Id), plan);
            Assert.Contains(new Trial(TrialKind.Dodge, a.FromPhase, a.Id), plan);
        }
        // The plain charge stops after Act 1, so it isn't played again.
        Assert.DoesNotContain(plan, t => t.Attack == "antler-charge" && t.Kind == TrialKind.Hit && t.Phase > 0);
    }

    [Fact]
    public void The_belly_flop_is_played_again_in_act_2_where_it_starts_to_slow()
    {
        var plan = BossTrialPlan.For(Moose);
        Assert.Contains(new Trial(TrialKind.Hit, 1, "belly-flop"), plan);
        Assert.True(Moose.Attack("belly-flop")!.SlowsIn(1));
        Assert.False(Moose.Attack("belly-flop")!.SlowsIn(0));
    }

    [Fact]
    public void Acts_come_in_order_with_their_roars_rest_and_finisher()
    {
        var plan = BossTrialPlan.For(Moose);
        int act2 = plan.IndexOf(new Trial(TrialKind.PhaseChange, 1));
        int act3 = plan.IndexOf(new Trial(TrialKind.PhaseChange, 2));
        Assert.True(act2 > 0 && act3 > act2);
        Assert.True(plan.FindIndex(t => t.Phase == 1) >= act2);
        Assert.Contains(new Trial(TrialKind.Rest, 2), plan);
        int finisher = plan.IndexOf(new Trial(TrialKind.Finisher, 2, "big-flop"));
        Assert.True(finisher > act3);
        Assert.Equal(TrialKind.Death, plan[^1].Kind);
        Assert.Equal(TrialKind.Wake, plan[0].Kind);
    }

    [Fact]
    public void Tricks_are_played_once_each()
    {
        var plan = BossTrialPlan.For(Moose);
        Assert.Single(plan, t => t.Kind == TrialKind.StuckTree);
        Assert.Equal("antler-charge", plan.Single(t => t.Kind == TrialKind.StuckTree).Attack);
        Assert.Single(plan, t => t.Kind == TrialKind.Lure);
        Assert.Single(plan, t => t.Kind == TrialKind.Snare);
        Assert.Equal(1, plan.Single(t => t.Kind == TrialKind.LureKit).Phase);
        Assert.Single(plan, t => t.Kind == TrialKind.Stagger);
    }

    [Fact]
    public void Parts_break_last_then_their_effects_are_checked()
    {
        var plan = BossTrialPlan.For(Moose);
        var breaks = plan.Where(t => t.Kind == TrialKind.PartBreak).ToList();
        Assert.Equal(new[] { "antler-left", "antler-right", "nest" }, breaks.Select(t => t.Part));
        Assert.Equal("antler-charge", breaks[0].Attack);
        Assert.Equal("belly-flop", breaks[2].Attack);
        Assert.Contains(new Trial(TrialKind.Weakened, 2, "antler-charge", "antlers"), plan);
        Assert.Contains(new Trial(TrialKind.NoSummon, 2, "bellow", "nest"), plan);
        Assert.Contains(plan, t => t.Kind == TrialKind.Gating && t.Part != null && t.Part.Contains("antlers"));
        Assert.True(plan.IndexOf(breaks[0]) > plan.IndexOf(new Trial(TrialKind.Rest, 2)));
    }

    [Fact]
    public void Mudmaw_gets_its_two_attacks_its_roar_and_no_world_tricks()
    {
        var plan = BossTrialPlan.For(Mudmaw);
        Assert.Contains(new Trial(TrialKind.Hit, 0, "belly-flop"), plan);
        Assert.Contains(new Trial(TrialKind.Dodge, 0, "mud-spit"), plan);
        Assert.Contains(new Trial(TrialKind.PhaseChange, 1), plan);
        Assert.DoesNotContain(plan, t => t.Kind is TrialKind.Snare or TrialKind.Lure or TrialKind.StuckTree or TrialKind.PartBreak or TrialKind.Rest);
        Assert.Equal(TrialKind.Death, plan[^1].Kind);
    }

    [Fact]
    public void Working_health_stays_inside_the_act_and_above_the_finisher()
    {
        var m = Moose;
        for (int p = 0; p <= m.Phases.Count; p++)
        {
            double h = m.WorkingHealth(p);
            Assert.InRange(h, m.PhaseBottom(p) + 0.001, m.PhaseTop(p) - 0.001);
            Assert.True(h > 0.1 + 0.02, $"act {p + 1}: {h}");
        }
    }

    [Fact]
    public void Gating_matches_the_acts()
    {
        var none = new HashSet<string>();
        var act1 = BossTrialPlan.Expected(Moose, 0, none);
        Assert.True(act1["antler-charge"]);
        Assert.False(act1["double-charge"]);
        Assert.False(act1.ContainsKey("charge-back")); // follow-up only
        var act2 = BossTrialPlan.Expected(Moose, 1, none);
        Assert.False(act2["antler-charge"]);
        Assert.True(act2["antler-sweep"]);
        var act2NoAntlers = BossTrialPlan.Expected(Moose, 1, new HashSet<string> { "antlers" });
        Assert.False(act2NoAntlers["antler-sweep"]);
    }

    [Fact]
    public void Chains_follow_the_double_charge_into_the_charge_back()
    {
        Assert.Equal(new[] { "double-charge", "charge-back" }, Moose.Chain(Moose.Attack("double-charge")!).Select(a => a.Id));
        Assert.Single(Moose.Chain(Moose.Attack("bellow")!));
    }

    [Fact]
    public void Strike_lines_parse()
    {
        var s = StrikeEvent.Parse("strike:antler-charge:tiles=27:hit=1:damage=25:slow=0:knockback=10:stuck=4,5");
        Assert.Equal(new StrikeEvent("antler-charge", 27, 1, 25, 0, 10, "4,5"), s);
        Assert.Null(StrikeEvent.Parse("attack-start:x"));
    }

    [Fact]
    public void Normal_damage_rounds_like_baddies()
    {
        var charge = Moose.Attack("antler-charge")!;
        Assert.Equal(25, charge.NormalDamage(false));
        Assert.Equal(15, charge.NormalDamage(true));
        Assert.Equal(0, Moose.Phases[0].Roar.NormalDamage(false));
    }

    [Fact]
    public void Every_boss_file_parses_and_gets_a_full_plan()
    {
        Assert.True(AllFiles.Count() >= 15);
        foreach (string file in AllFiles)
        {
            var b = Load(file);
            var plan = BossTrialPlan.For(b);
            Assert.Equal(TrialKind.Wake, plan[0].Kind);
            Assert.Equal(TrialKind.Death, plan[^1].Kind);
            for (int p = 1; p <= b.Phases.Count; p++)
                Assert.Contains(new Trial(TrialKind.PhaseChange, p), plan);
            foreach (var a in b.Attacks.Where(a => !a.FollowUpOnly && a.ForceAtHealth <= 0))
                Assert.Contains(plan, t => t.Kind == TrialKind.Hit && t.Attack == a.Id);
            // Only world bosses charge into trees (mine floors have none to hit).
            if (b.World == null)
                Assert.DoesNotContain(plan, t => t.Kind is TrialKind.StuckTree or TrialKind.Snare);
            Assert.Equal(plan.Count, plan.Distinct().Count());
        }
    }

    [Fact]
    public void The_tide_boss_gets_a_tide_trial_and_breaks_its_sea_star_while_stranded()
    {
        var plan = BossTrialPlan.For(Tide);
        Assert.Contains(new Trial(TrialKind.Tide, 0), plan);
        Assert.Contains(new Trial(TrialKind.PartBreak, 3, BossTrialPlan.Stranded, "sea-star"), plan);
        Assert.Contains(new Trial(TrialKind.PartBreak, 3, "tentacle-burst", "tentacle-upper-left"), plan);
        Assert.Contains(new Trial(TrialKind.Fewer, 3, "tentacle-burst", "tentacles"), plan);
        Assert.Equal("(O)145", Tide.Lure!.Bait());
        Assert.False(Tide.Lure.Walk);
        Assert.False(Tide.Attack("grab")!.Pushes);
    }

    [Fact]
    public void Tide_attacks_follow_the_tide_in_gating()
    {
        var none = new HashSet<string>();
        Assert.False(BossTrialPlan.Expected(Tide, 1, none, new[] { "high-tide" })["gaze-beam"]);
        Assert.True(BossTrialPlan.Expected(Tide, 1, none, new[] { "low-tide" })["gaze-beam"]);
        Assert.True(BossTrialPlan.Expected(Tide, 2, none, new[] { "high-tide" })["ink-wave"]);
        Assert.False(BossTrialPlan.Expected(Tide, 2, none, new[] { "low-tide" })["ink-wave"]);
    }

    [Fact]
    public void The_guest_rests_in_act_1_and_its_stares_need_the_eyes()
    {
        var plan = BossTrialPlan.For(Guest);
        Assert.Contains(new Trial(TrialKind.Rest, 0), plan);
        Assert.Contains(new Trial(TrialKind.Hit, 1, "double-stare"), plan); // and its stare from behind
        Assert.Equal(new[] { "double-stare", "stare-behind" }, Guest.Chain(Guest.Attack("double-stare")!).Select(a => a.Id));
        Assert.Equal("(O)60", Guest.Lure!.Bait());
        Assert.False(Guest.Attack("stare")!.Pushes);
        Assert.True(Guest.Attack("pull")!.HasSafeTiles);
        var broken = new HashSet<string> { "eyes" };
        Assert.True(BossTrialPlan.Expected(Guest, 0, new HashSet<string>())["stare"]);
        Assert.False(BossTrialPlan.Expected(Guest, 0, new HashSet<string>())["slow-stare-blind"]);
        Assert.False(BossTrialPlan.Expected(Guest, 0, broken)["stare"]);
        Assert.True(BossTrialPlan.Expected(Guest, 0, broken)["slow-stare-blind"]);
    }
}
