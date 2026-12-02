using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StardewModMaster.Core.Imaging;
using StardewModMaster.Core.Story;

namespace StardewModMaster.Tests;

/// <summary>The game-free parts of test API version 4 (story and cutscene testing).</summary>
public class StoryTests
{
    // ---- Answers

    private static readonly List<(string Key, string Text)> Choices = new() { ("0", "Pet the fur"), ("SA_Ask", "Ask about it, quietly"), ("2", "Leave") };

    [Fact]
    public void Answers_parse_numbers_text_keys_and_any_in_order()
    {
        var q = AnswerQueue.Parse("2, ~FUR,#SA_Ask,*");
        Assert.Equal(4, q.Remaining);
        Assert.Equal(1, q.Next()!.Pick(Choices));
        Assert.Equal(0, q.Next()!.Pick(Choices));
        Assert.Equal(1, q.Next()!.Pick(Choices));
        Assert.Equal(0, q.Next()!.Pick(Choices));
        Assert.Null(q.Next());
    }

    [Fact]
    public void Answers_keep_escaped_commas_inside_text()
    {
        var q = AnswerQueue.Parse(@"~about it\, quietly,3");
        var first = q.Next()!;
        Assert.Equal(AnswerKind.Text, first.Kind);
        Assert.Equal("about it, quietly", first.Text);
        Assert.Equal(1, first.Pick(Choices));
        Assert.Equal(2, q.Next()!.Pick(Choices));
    }

    [Fact]
    public void Answers_that_match_nothing_pick_minus_one()
    {
        Assert.Equal(-1, AnswerQueue.Parse("4").Next()!.Pick(Choices));
        Assert.Equal(-1, AnswerQueue.Parse("~feather").Next()!.Pick(Choices));
        Assert.Equal(-1, AnswerQueue.Parse("#Nope").Next()!.Pick(Choices));
    }

    [Fact]
    public void Answers_empty_string_is_an_empty_queue()
    {
        Assert.Equal(0, AnswerQueue.Parse("").Remaining);
        Assert.Equal(0, AnswerQueue.Parse("  ").Remaining);
    }

    [Theory]
    [InlineData("2,,1")]
    [InlineData("~")]
    [InlineData("#")]
    [InlineData("0")]
    [InlineData("fur")]
    [InlineData("2,")]
    public void Answers_refuse_bad_items(string answers)
    {
        var e = Assert.Throws<FormatException>(() => AnswerQueue.Parse(answers));
        Assert.Contains("answer", e.Message);
    }

    // ---- Progress and ExpectProgress

    private static ProgressSnapshot Snap(Action<ProgressSnapshot>? fill = null)
    {
        var s = new ProgressSnapshot();
        fill?.Invoke(s);
        return s;
    }

    [Fact]
    public void Diff_finds_every_kind_of_change()
    {
        var before = Snap(s =>
        {
            s.Sets["mail"].Add("old");
            s.Quests["5"] = false;
            s.Quests["9"] = false;
            s.Friendship["Abigail"] = 100;
            s.ModData["k"] = "1";
            s.ModData["gone"] = "x";
            s.Items["(O)388"] = 5;
        });
        var after = Snap(s =>
        {
            s.Sets["event"].Add("E1");
            s.Quests["5"] = true;
            s.Quests["12"] = false;
            s.Friendship["Abigail"] = 180;
            s.ModData["k"] = "2";
            s.ModData["new"] = "y";
            s.Items["(O)388"] = 3;
            s.Items["(O)24"] = 1;
        });
        var d = ProgressSnapshot.Diff(before, after, 40, "E1").Select(ProgressExpectation.Describe).ToList();
        Assert.Contains("+event E1", d);
        Assert.Contains("-mail old", d);
        Assert.Contains("quest 5 completed", d);
        Assert.Contains("+quest 12", d);
        Assert.Contains("-quest 9", d);
        Assert.Contains("friendship Abigail +80", d);
        Assert.Contains("~modData k", d);
        Assert.Contains("+modData new", d);
        Assert.Contains("-modData gone", d);
        Assert.Contains("-item (O)388 2", d);
        Assert.Contains("+item (O)24 1", d);
        Assert.Equal(11, d.Count);
    }

    [Fact]
    public void Log_samples_mark_and_stamps_how_the_event_ended()
    {
        var log = new ProgressLog(Snap());
        log.Sample(Snap(s => s.Sets["mail"].Add("A")), 10, "E1");
        log.Ended("E1", "skipped");
        Assert.Equal("skipped", log.SinceBaseline.Single().How);
        Assert.Contains("\"how\":\"skipped\"", ProgressLog.ToJson(log.SinceBaseline));
        log.Mark(Snap(s => s.Sets["mail"].Add("A")), 11);
        Assert.Empty(log.SinceBaseline);
        Assert.Equal("[]", ProgressLog.ToJson(log.SinceBaseline));
    }

    [Fact]
    public void Net_cancels_a_flag_added_then_removed_and_sums_friendship()
    {
        var list = new List<ProgressChange>
        {
            new("mail", "A", "added", 1, ""),
            new("mail", "A", "removed", 2, ""),
            new("friendship", "Lewis", "+50", 1, "") { From = "0", To = "50" },
            new("friendship", "Lewis", "+30", 2, "") { From = "50", To = "80" },
            new("quest", "7", "added", 1, ""),
            new("quest", "7", "completed", 2, ""),
        };
        var net = ProgressLog.Net(list).Select(ProgressExpectation.Describe).ToList();
        Assert.Equal(new[] { "friendship Lewis +80", "quest 7 completed" }, net);
    }

    private static List<ProgressChange> Story() => new()
    {
        new("event", "afterian.StardewAlchemy_E1_AbigailRoom", "added", 5, "x"),
        new("mail", "afterian.StardewAlchemy_F1_GotNotebook", "added", 6, "x"),
        new("mail", "ccDoorUnlock", "added", 6, ""),
        new("mailTomorrow", "afterian.StardewAlchemy_Letter", "added", 7, ""),
        new("quest", "afterian.StardewAlchemy_Q1", "completed", 7, ""),
        new("friendship", "Abigail", "+80", 8, "") { From = "0", To = "80" },
        new("item", "(O)afterian.StardewAlchemy_GreyFurTuft", "+1", 9, "") { From = "0", To = "1" },
        new("modData", "afterian.StardewAlchemy/step", "added", 9, "") { To = "2" },
    };

    private const string Mod = "afterian.StardewAlchemy";

    [Fact]
    public void Expect_every_form_with_mod_expansion_and_prefix()
    {
        var v = ProgressExpectation.Check(
            "+event {mod}_E1_AbigailRoom, +mail {mod}_F1_GotNotebook, +mailTomorrow {mod}_Letter, quest {mod}_Q1 completed, friendship Abigail +80, +item (O){mod}_GreyFurTuft, +modData {mod}/step",
            "{mod}", Mod, Story());
        Assert.True(v.Passed, v.Detail);
    }

    [Fact]
    public void Expect_at_least_friendship()
    {
        Assert.True(ProgressExpectation.Check("friendship Abigail >= +50", "nothing-matches", Mod, Story()).Passed);
        Assert.False(ProgressExpectation.Check("friendship Abigail >= +100", "nothing-matches", Mod, Story()).Passed);
    }

    [Fact]
    public void Expect_without_a_prefix_counts_every_change()
    {
        var v = ProgressExpectation.Check("+event {mod}_E1_AbigailRoom", "", Mod, Story());
        Assert.False(v.Passed);
        Assert.Contains("+mail ccDoorUnlock", v.Unexpected);
        Assert.Contains("friendship Abigail +80", v.Unexpected);
        Assert.Contains("unexpected:", v.Detail);
    }

    [Fact]
    public void Expect_lists_missing_and_unexpected()
    {
        var v = ProgressExpectation.Check("+event {mod}_E1_AbigailRoom, +mail {mod}_Nope", "{mod}_", Mod, Story());
        Assert.False(v.Passed);
        Assert.Equal(new[] { "+mail afterian.StardewAlchemy_Nope" }, v.Missing);
        Assert.Contains("+mail afterian.StardewAlchemy_F1_GotNotebook", v.Unexpected);
        Assert.StartsWith("missing: +mail afterian.StardewAlchemy_Nope; unexpected: ", v.Detail);
    }

    [Fact]
    public void Expect_empty_means_nothing_changed()
    {
        Assert.True(ProgressExpectation.Check("", "", Mod, new List<ProgressChange>()).Passed);
        Assert.False(ProgressExpectation.Check("", "", Mod, Story()).Passed);
        Assert.True(ProgressExpectation.Check("", "zzz", Mod, Story()).Passed);
    }

    [Theory]
    [InlineData("event E1")]
    [InlineData("+banana E1")]
    [InlineData("friendship Abigail 80")]
    [InlineData("+event")]
    [InlineData("~mail A")]
    [InlineData("+item (O)1 lots")]
    public void Expect_refuses_unreadable_items(string item)
    {
        var v = ProgressExpectation.Check(item, "", Mod, new List<ProgressChange>());
        Assert.False(v.Passed);
        Assert.StartsWith($"can't read \"{item}\"", v.Detail);
        Assert.Contains("+event <key>", v.Detail);
    }

    // ---- Dates and the clock

    [Theory]
    [InlineData("spring", 1, 1, 1)]
    [InlineData("winter", 28, 1, 112)]
    [InlineData("Spring", 1, 2, 113)]
    [InlineData("fall", 14, 3, 2 * 112 + 2 * 28 + 14)]
    public void DaysPlayed_matches_the_game(string season, int day, int year, int expected) =>
        Assert.Equal(expected, StoryTime.DaysPlayed(season, day, year));

    [Theory]
    [InlineData("spring", 0, 1)]
    [InlineData("spring", 29, 1)]
    [InlineData("autumn", 1, 1)]
    [InlineData("spring", 1, 0)]
    public void DaysPlayed_refuses_bad_dates(string season, int day, int year)
    {
        var e = Assert.Throws<ArgumentException>(() => StoryTime.DaysPlayed(season, day, year));
        Assert.True(e.Message.Contains("spring, summer, fall, winter") || e.Message.Contains("1 to 28") || e.Message.Contains("1 or more"), e.Message);
    }

    [Theory]
    [InlineData(600, true)]
    [InlineData(2600, true)]
    [InlineData(1350, true)]
    [InlineData(590, false)]
    [InlineData(2610, false)]
    [InlineData(1365, false)]
    [InlineData(1360, false)]
    public void Clock_validation(int time, bool ok)
    {
        Assert.Equal(ok, StoryTime.IsValidClock(time));
        if (!ok)
            Assert.Throws<ArgumentException>(() => StoryTime.CheckClock(time));
    }

    [Fact]
    public void Ten_minute_steps_from_noon_to_8_pm_are_48() => Assert.Equal(48, StoryTime.TenMinuteSteps(1200, 2000));

    [Fact]
    public void Weather_names()
    {
        Assert.Equal("greenrain", StoryTime.Weather("Green Rain"));
        Assert.Equal("sun", StoryTime.Weather("sunny"));
        var e = Assert.Throws<ArgumentException>(() => StoryTime.Weather("fog"));
        Assert.Contains("sun, rain, storm, snow, wind, greenrain", e.Message);
    }

    // ---- Map grid

    [Fact]
    public void Grid_encodes_each_tile_with_warps_beating_doors_beating_water()
    {
        var tiles = new MapTile[3, 2];
        tiles[0, 0] = MapTile.Walkable;
        tiles[1, 0] = MapTile.Blocked;
        tiles[2, 0] = MapTile.Water;
        tiles[0, 1] = MapTile.Walkable | MapTile.Warp;
        tiles[1, 1] = MapTile.Door | MapTile.Water;
        tiles[2, 1] = MapTile.Warp | MapTile.Door;
        Assert.Equal(new[] { ".#~", "WDW" }, MapGrid.Encode(tiles));
        string json = MapGrid.ToJson("Test", tiles, new[] { new MapWarp(0, 1, "Farm", 5, 6) }, new[] { (1, 1, "Shop") }, new[] { new MapAction(2, 0, "Action", "Mailbox") }, "exports/maps/test.map.png");
        Assert.Contains("\"width\": 3", json);
        Assert.Contains("\"tileSize\": 16", json);
        Assert.Contains("\"target\": \"Farm\"", json);
        Assert.Contains("\"value\": \"Mailbox\"", json);
    }

    // ---- Flipbook

    private static List<FlipbookFrame> Frames(int n, long bytes) =>
        Enumerable.Range(0, n).Select(i => new FlipbookFrame(i * 6, i / 10, "move farmer 0 1 2", "", "", bytes)).ToList();

    [Fact]
    public void Flipbook_keeps_every_frame_when_they_fit()
    {
        var frames = Frames(100, 20_000);
        var plan = Flipbook.Plan(frames, 20_000);
        Assert.Equal(100, plan.Kept.Count);
        Assert.Equal(1, plan.Stride);
        Assert.Equal(10, plan.EffectiveFps, 1);
    }

    [Theory]
    [InlineData(400, 60_000)]
    [InlineData(2000, 40_000)]
    [InlineData(2000, 400_000)]
    public void Flipbook_drops_frames_to_stay_within_15_MB(int count, long bytes)
    {
        var frames = Frames(count, bytes);
        var plan = Flipbook.Plan(frames, 20_000);
        Assert.True(plan.EstimatedBytes <= Flipbook.MaxBytes || plan.Kept.Count == 1, $"{plan.EstimatedBytes} bytes");
        Assert.True(plan.Stride > 1);
        Assert.Equal(Math.Round(10.0 / plan.Stride, 1), Math.Round(plan.EffectiveFps, 1));

        // The real page: write it and measure.
        using var ms = new MemoryStream();
        var jpeg = new byte[bytes];
        Flipbook.WriteHtml(ms, "test", frames, plan.Kept, _ => jpeg, "{\"events\":[]}", plan.EffectiveFps);
        Assert.True(ms.Length <= Flipbook.MaxBytes, $"{ms.Length} bytes");
    }

    [Fact]
    public void Flipbook_page_makes_no_outside_requests()
    {
        var frames = Frames(3, 10);
        using var ms = new MemoryStream();
        Flipbook.WriteHtml(ms, "bus <stop>", frames, new[] { 0, 1, 2 }, _ => new byte[] { 1, 2, 3 }, "{\"line\":\"</script>\"}", 10);
        string html = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        Assert.DoesNotContain("http", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("data:image/jpeg;base64,AQID", html);
        Assert.Contains("bus &lt;stop&gt;", html);
        Assert.Equal(1, html.Split("</script>").Length - 1);
        Assert.Contains("width=device-width", html);
    }

    [Fact]
    public void Contact_sheet_is_at_most_48_frames_six_across()
    {
        var thumb = PixelImage.Filled(40, 20, PixelImage.Pack(200, 0, 0));
        var frames = Enumerable.Range(0, 100).Select(i => (thumb, $"{i / 10.0:0.0}s #{i}")).ToList();
        var sheet = Flipbook.ContactSheet(frames);
        Assert.Equal(6 * 44 + 4, sheet.Width);
        Assert.Equal(8 * (20 + 9 + 4) + 4, sheet.Height);
        Assert.Equal(48, Flipbook.Spaced(100, 48).Count);
        Assert.Equal(0, Flipbook.Spaced(100, 48)[0]);
        Assert.Equal(99, Flipbook.Spaced(100, 48)[^1]);
    }

    // ---- JPEG

    [Fact]
    public void Jpeg_writes_a_baseline_file()
    {
        var img = new PixelImage(37, 21);
        for (int y = 0; y < img.Height; y++)
            for (int x = 0; x < img.Width; x++)
                img[x, y] = PixelImage.Pack((byte)(x * 7), (byte)(y * 12), (byte)((x + y) * 3));
        var bytes = Jpeg.Encode(img);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, bytes[..2]);
        Assert.Equal(new byte[] { 0xFF, 0xD9 }, bytes[^2..]);
        Assert.True(bytes.Length < 37 * 21 * 3);
        string dir = Environment.GetEnvironmentVariable("SMM_JPEG_OUT") ?? "";
        if (dir.Length > 0)
            File.WriteAllBytes(Path.Combine(dir, "test.jpg"), bytes);
    }

    // ---- Cutscene files

    [Fact]
    public void Cutscene_file_one_command_per_line_with_options()
    {
        var s = CutsceneScript.Parse("# location: BusStop\n# answers: 2,~fur\n# just a note\n\nnone\n10 10\nfarmer 10 12 0\n\nspeak Abigail \"Hi/there\"\r\nend\n");
        Assert.Equal("BusStop", s.Location);
        Assert.Equal("2,~fur", s.Answers);
        Assert.Equal("none/10 10/farmer 10 12 0/speak Abigail \"Hi/there\"/end", s.Script);
    }

    [Fact]
    public void Cutscene_file_single_line()
    {
        var s = CutsceneScript.Parse("none/10 10/farmer 10 12 0/pause 100/end");
        Assert.Null(s.Location);
        Assert.Equal("", s.Answers);
        Assert.Equal(5, s.Commands.Count);
        Assert.Equal("pause 100", s.Commands[3]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# location: Town\n\n")]
    [InlineData("none/10 10/farmer 1 1 0")]
    public void Cutscene_file_refuses_no_script(string text) => Assert.Throws<FormatException>(() => CutsceneScript.Parse(text));
}
