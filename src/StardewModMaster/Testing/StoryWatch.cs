using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StardewModdingAPI;
using StardewModMaster.Core.Story;
using StardewValley;
using StardewValley.Menus;

namespace StardewModMaster.Testing;

/// <summary>
/// What happened in one scenario's (or one cutscene lab play's) events and conversations, for StoryLog (test API v4):
/// each event's commands, lines, questions and script errors, and how it ended; each conversation's lines. Also keeps
/// the player's progress log (ProgressChanges), sampled every tick and when an event ends. Fed by <see cref="EventWatch"/>.
/// </summary>
internal sealed class StoryWatch
{
    private readonly List<StoryEntry> entries = new();
    private StoryEntry? current;
    private StoryEntry? talk;
    private Event? currentEvent;
    private string lastLine = "";
    private DialogueBox? lastBox;
    private DialogueBox? lastQuestionBox;

    public StoryWatch()
    {
        Progress = new ProgressLog(Snapshot());
    }

    /// <summary>The player's progress changes in this scenario.</summary>
    public ProgressLog Progress { get; }

    /// <summary>Called for each recorded command line, frame by frame (the recorder reads the latest).</summary>
    public string LastCommand { get; private set; } = "";

    public int LastCommandIndex { get; private set; } = -1;

    /// <summary>Sounds played since the recorder last asked (playSound commands).</summary>
    public List<string> RecentSounds { get; } = new();

    /// <summary>The event entry being played now (null between events).</summary>
    public StoryEntry? Current => current;

    public IReadOnlyList<StoryEntry> Entries => entries;

    public static long Tick => Game1.ticks;

    /// <summary>The id of the event up now ("" if none).</summary>
    public string During => currentEvent?.id ?? "";

    /// <summary>A copy of the player's story progress now.</summary>
    public static ProgressSnapshot Snapshot()
    {
        var s = new ProgressSnapshot();
        var p = Game1.player;
        if (p == null)
            return s;
        s.Sets["event"].UnionWith(p.eventsSeen);
        s.Sets["mail"].UnionWith(p.mailReceived);
        s.Sets["mailbox"].UnionWith(p.mailbox);
        s.Sets["mailTomorrow"].UnionWith(p.mailForTomorrow);
        s.Sets["dialogueEvent"].UnionWith(p.activeDialogueEvents.Keys);
        s.Sets["answered"].UnionWith(p.dialogueQuestionsAnswered);
        s.Sets["trigger"].UnionWith(p.triggerActionsRun);
        foreach (var q in p.questLog)
        {
            if (q != null)
                s.Quests[q.id.Value ?? ""] = q.completed.Value;
        }
        foreach (var (name, f) in p.friendshipData.Pairs)
            s.Friendship[name] = f?.Points ?? 0;
        foreach (var (key, value) in p.modData.Pairs)
            s.ModData[key] = value;
        foreach (var item in p.Items)
        {
            if (item != null)
                s.Items[item.QualifiedItemId] = (s.Items.TryGetValue(item.QualifiedItemId, out int n) ? n : 0) + item.Stack;
        }
        return s;
    }

    // ---- Every tick (EventWatch)

    public void Update()
    {
        var ev = Game1.CurrentEvent;
        if (currentEvent != null && ev != currentEvent)
            EndEvent(currentEvent.skipped ? "skipped" : current?.Finished == true ? "finished" : "interrupted");
        if (ev != null && ev != currentEvent && Game1.eventUp)
            StartEvent(ev);
        WatchDialogue();
        Progress.Sample(Snapshot(), Tick, During);
    }

    private void StartEvent(Event ev)
    {
        currentEvent = ev;
        current = new StoryEntry("event", ev.id ?? "", Game1.currentLocation?.NameOrUniqueName ?? "", Tick);
        entries.Add(current);
        LastCommandIndex = -1;
    }

    private void EndEvent(string how)
    {
        if (current != null)
        {
            if (current.Error)
                how = "error";
            current.How = how;
            current.EndTick = Tick;
            Progress.Sample(Snapshot(), Tick, current.Id);
            Progress.Ended(current.Id, how);
        }
        current = null;
        currentEvent = null;
    }

    /// <summary>Ends the log: an event still up was interrupted; a conversation still open ends.</summary>
    public void Close()
    {
        if (currentEvent != null)
            EndEvent("interrupted");
        EndTalk();
    }

    private void WatchDialogue()
    {
        if (Game1.activeClickableMenu is not DialogueBox box)
        {
            lastBox = null;
            lastLine = "";
            return;
        }
        var entry = current ?? talk;
        if (entry == null || box.transitioning)
            return;
        string text;
        try
        {
            text = box.getCurrentString() ?? "";
        }
        catch
        {
            return;
        }
        if (box == lastBox && text == lastLine)
            return;
        lastBox = box;
        lastLine = text;
        if (box.isQuestion)
        {
            if (box == lastQuestionBox)
                return;
            lastQuestionBox = box;
            entry.Questions.Add(new StoryQuestion(Tick, text, box.responses.Select(r => new StoryChoice(r.responseKey ?? "", r.responseText ?? "")).ToList()));
            return;
        }
        string kind = current == null ? "dialogue" : box.characterDialogue != null ? "speak" : "message";
        var speaker = box.characterDialogue?.speaker;
        int portrait = -1;
        try
        {
            portrait = box.characterDialogue?.getPortraitIndex() ?? -1;
        }
        catch
        {
            // a portrait index the dialogue can't say
        }
        entry.Lines.Add(new StoryLine(Tick, kind, speaker?.Name ?? "", portrait, text));
    }

    /// <summary>PlayEvent and Talk say which choice they picked for the question on screen.</summary>
    public void Picked(int index, string text)
    {
        var entry = current ?? talk;
        var q = entry?.Questions.LastOrDefault();
        if (q != null && q.Picked < 0)
        {
            q.Picked = index;
            q.PickedText = text;
        }
    }

    public StoryEntry BeginTalk(NPC npc)
    {
        EndTalk();
        talk = new StoryEntry("talk", npc.Name, npc.currentLocation?.NameOrUniqueName ?? "", Tick);
        entries.Add(talk);
        return talk;
    }

    public void EndTalk()
    {
        if (talk == null)
            return;
        talk.EndTick = Tick;
        talk.How = "finished";
        talk = null;
    }

    /// <summary>The last line shown in the event up now (for the flipbook).</summary>
    public string LastLine => current?.Lines.LastOrDefault()?.Text ?? "";

    // ---- Harmony hooks (EventWatch)

    public void OnCommand(Event ev, int index, string[] args)
    {
        if (ev != currentEvent)
        {
            if (!Game1.eventUp)
                return;
            if (currentEvent != null)
                EndEvent("interrupted");
            StartEvent(ev);
        }
        if (index == LastCommandIndex || current == null)
            return;
        LastCommandIndex = index;
        LastCommand = string.Join(" ", args);
        current.Commands.Add(new StoryCommand(index, LastCommand, Tick));
        if (args.Length > 1 && string.Equals(args[0], "playSound", StringComparison.OrdinalIgnoreCase))
            RecentSounds.Add(args[1]);
    }

    public void OnError(Event ev, string message)
    {
        var entry = ev == currentEvent ? current : entries.LastOrDefault(e => e.Kind == "event" && e.Id == ev.id);
        entry?.Errors.Add(new StoryError(Tick, ev.CurrentCommand, ev.GetCurrentCommand() ?? "", message));
    }

    public void OnHalt(Event ev, string message)
    {
        OnError(ev, message);
        if (ev == currentEvent && current != null)
            current.Error = true;
    }

    public void OnFinished(Event ev)
    {
        if (ev == currentEvent && current != null)
        {
            current.Finished = true;
            Progress.Sample(Snapshot(), Tick, current.Id);
        }
    }

    // ---- JSON

    public string ToJson() => JsonSerializer.Serialize(new
    {
        events = entries.Where(e => e.Kind == "event").Select(e => e.ToJson()),
        talks = entries.Where(e => e.Kind == "talk").Select(e => e.ToJson()),
    }, new JsonSerializerOptions { WriteIndented = true });

    public static string EntryJson(StoryEntry e) => JsonSerializer.Serialize(e.ToJson());
}

internal sealed class StoryEntry
{
    public StoryEntry(string kind, string id, string location, long start)
    {
        Kind = kind;
        Id = id;
        Location = location;
        StartTick = start;
    }

    public string Kind { get; }
    public string Id { get; }
    public string Location { get; }
    public long StartTick { get; }
    public long EndTick { get; set; } = -1;

    /// <summary>finished, skipped, interrupted or error ("" while it's up).</summary>
    public string How { get; set; } = "";

    public bool Finished { get; set; }
    public bool Error { get; set; }
    public List<StoryCommand> Commands { get; } = new();
    public List<StoryLine> Lines { get; } = new();
    public List<StoryQuestion> Questions { get; } = new();
    public List<StoryError> Errors { get; } = new();

    public object ToJson() => new
    {
        id = Id,
        location = Location,
        start = StartTick,
        end = EndTick,
        how = How,
        commands = Commands.Select(c => new { index = c.Index, text = c.Text, tick = c.Tick }),
        lines = Lines.Select(l => new { tick = l.Tick, kind = l.Kind, speaker = l.Speaker, portrait = l.Portrait, text = l.Text }),
        questions = Questions.Select(q => new { tick = q.Tick, text = q.Text, choices = q.Choices.Select(c => new { key = c.Key, text = c.Text }), picked = q.Picked, pickedText = q.PickedText }),
        errors = Errors.Select(e => new { tick = e.Tick, command = e.CommandIndex, text = e.CommandText, error = e.Message }),
    };
}

internal sealed record StoryCommand(int Index, string Text, long Tick);

internal sealed record StoryLine(long Tick, string Kind, string Speaker, int Portrait, string Text);

internal sealed record StoryChoice(string Key, string Text);

internal sealed record StoryQuestion(long Tick, string Text, List<StoryChoice> Choices)
{
    /// <summary>Index of the choice picked (from 0), -1 if none was.</summary>
    public int Picked { get; set; } = -1;

    public string PickedText { get; set; } = "";
}

internal sealed record StoryError(long Tick, int CommandIndex, string CommandText, string Message);
