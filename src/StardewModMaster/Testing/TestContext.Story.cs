using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModMaster.Core.Story;
using StardewValley;
using StardewValley.Quests;

namespace StardewModMaster.Testing;

/// <summary>
/// Story progress (test API version 4, group A): keep and put back the player's progress, list exactly what changed,
/// and check it. Also the restore list every v4 member uses: whatever a scenario changes is put back when it ends,
/// however it ends, newest change first.
/// </summary>
internal sealed partial class TestContext
{
    public const string ModMasterId = "afterian.StardewModMaster";

    private readonly List<(string What, Action Undo)> undo = new();
    private StoryWatch? story;
    private bool keepingProgress;

    /// <summary>The scenario's story log (events, conversations and progress), started when the scenario starts.</summary>
    public StoryWatch Story
    {
        get
        {
            if (story == null)
            {
                story = new StoryWatch();
                EventWatch.Watch = story;
            }
            return story;
        }
    }

    /// <summary>The calling mod's unique ID, for {mod} in ExpectProgress.</summary>
    public string ModId => ScenarioMod.Length > 0 ? ScenarioMod : ModMasterId;

    /// <summary>The runner calls this as each scenario starts: a fresh story log with the progress baseline now.</summary>
    public void BeginScenario()
    {
        story = null;
        keepingProgress = false;
        _ = Story;
    }

    /// <summary>Remembers how to put something back when the scenario ends (newest first).</summary>
    public void OnEnd(string what, Action action) => undo.Add((what, action));

    /// <summary>Puts back everything the v4 members changed, newest first; a step that fails is logged and the rest still run.</summary>
    private void RestoreStory()
    {
        StopRecording("the scenario ended");
        if (Game1.eventUp && Game1.CurrentEvent is { } leftover && !leftover.isFestival)
        {
            try
            {
                Log($"an event was still up at the end ({leftover.id}): skipping it", LogLevel.Debug);
                leftover.skipEvent();
            }
            catch (Exception e)
            {
                Log($"couldn't skip the leftover event: {e.Message}", LogLevel.Warn);
            }
        }
        story?.Close();
        for (int i = undo.Count - 1; i >= 0; i--)
        {
            var (what, action) = undo[i];
            try
            {
                action();
                Log($"put back: {what}");
            }
            catch (Exception e)
            {
                Log($"couldn't put back {what}: {e.Message}", LogLevel.Warn);
            }
        }
        undo.Clear();
        keepingProgress = false;
        story = null;
        EventWatch.Watch = null;
    }

    /// <summary>The v4 members act on Game1.player: a farmhand can't move the world.</summary>
    private void RequireHost(string member)
    {
        if (!Context.IsMainPlayer)
            Skip($"{member} needs the host");
    }

    /// <summary>A v4 check: adds the event that's up (id, command index and text) to a failure's detail.</summary>
    public bool StoryCheck(string name, bool passed, string detail = "")
    {
        if (!passed)
            detail = (detail.Length > 0 ? detail + "; " : "") + EventNow();
        return Check(name, passed, detail);
    }

    public void StoryRequire(string name, bool passed, string detail = "")
    {
        if (!StoryCheck(name, passed, detail))
            throw new ScenarioAbort($"stopped after failed check '{name}'");
    }

    /// <summary>"event 123 at command 7 (speak Abigail ...)", or "no event up".</summary>
    public static string EventNow()
    {
        var ev = Game1.CurrentEvent;
        if (ev == null || !Game1.eventUp)
            return "no event up";
        return $"event {ev.id} at command {ev.CurrentCommand} ({ev.GetCurrentCommand()})";
    }

    // ---- KeepProgress

    public void KeepProgress(bool auto = false)
    {
        RequireHost("KeepProgress");
        if (keepingProgress)
        {
            if (!auto)
                Log("KeepProgress already on");
            return;
        }
        keepingProgress = true;
        var p = Player;
        var events = p.eventsSeen.ToList();
        var mail = p.mailReceived.ToList();
        var mailbox = p.mailbox.ToList();
        var tomorrow = p.mailForTomorrow.ToList();
        var answered = p.dialogueQuestionsAnswered.ToList();
        var triggers = p.triggerActionsRun.ToList();
        var topics = p.activeDialogueEvents.Pairs.Select(kv => (kv.Key, kv.Value)).ToList();
        var quests = p.questLog.Select(q => (Quest: q, Done: q?.completed.Value ?? false)).ToList();
        var friends = p.friendshipData.Pairs.Select(kv => (kv.Key, Copy(kv.Value))).ToList();
        var modData = p.modData.Pairs.Select(kv => (kv.Key, kv.Value)).ToList();
        Step(auto ? "keep the player's progress (put back when the scenario ends)" : "KeepProgress: events, mail, quests, friendship, topics, answers, triggers and modData are put back when the scenario ends");
        OnEnd("the player's progress", () =>
        {
            void Set(ICollection<string> target, List<string> saved)
            {
                target.Clear();
                foreach (string s in saved)
                    target.Add(s);
            }
            Set(p.eventsSeen, events);
            Set(p.mailReceived, mail);
            p.mailbox.Clear();
            foreach (string m in mailbox)
                p.mailbox.Add(m);
            Set(p.mailForTomorrow, tomorrow);
            Set(p.dialogueQuestionsAnswered, answered);
            Set(p.triggerActionsRun, triggers);
            p.activeDialogueEvents.Clear();
            foreach (var (k, v) in topics)
                p.activeDialogueEvents[k] = v;
            p.questLog.Clear();
            foreach (var (q, done) in quests)
            {
                if (q == null)
                    continue;
                q.completed.Value = done;
                p.questLog.Add(q);
            }
            foreach (string name in p.friendshipData.Keys.ToList())
            {
                if (!friends.Any(f => f.Key == name))
                    p.friendshipData.Remove(name);
            }
            foreach (var (name, f) in friends)
                p.friendshipData[name] = Copy(f);
            p.modData.Clear();
            foreach (var (k, v) in modData)
                p.modData[k] = v;
        });
    }

    private static Friendship Copy(Friendship f) => new()
    {
        Points = f.Points,
        GiftsThisWeek = f.GiftsThisWeek,
        GiftsToday = f.GiftsToday,
        LastGiftDate = f.LastGiftDate,
        TalkedToToday = f.TalkedToToday,
        ProposalRejected = f.ProposalRejected,
        WeddingDate = f.WeddingDate,
        NextBirthingDate = f.NextBirthingDate,
        Status = f.Status,
        Proposer = f.Proposer,
        RoommateMarriage = f.RoommateMarriage,
    };

    // ---- ProgressChanges, MarkProgress, ExpectProgress

    public string ProgressChanges()
    {
        Story.Progress.Sample(StoryWatch.Snapshot(), StoryWatch.Tick, Story.During);
        return ProgressLog.ToJson(Story.Progress.SinceBaseline);
    }

    public void MarkProgress()
    {
        Story.Progress.Mark(StoryWatch.Snapshot(), StoryWatch.Tick);
        Step("mark progress: changes are counted from here");
    }

    public bool ExpectProgress(string expected, string prefix)
    {
        expected ??= "";
        prefix ??= "";
        string json = ProgressChanges();
        var verdict = ProgressExpectation.Check(expected, prefix, ModId, Story.Progress.SinceBaseline);
        string name = $"progress: {(expected.Trim().Length == 0 ? "nothing changed" : ProgressExpectation.Expand(expected, ModId))}{(prefix.Length > 0 ? $" (keys starting {ProgressExpectation.Expand(prefix, ModId)})" : "")}";
        return StoryCheck(name, verdict.Passed, verdict.Passed ? "" : verdict.Detail + "; changes: " + json);
    }
}
