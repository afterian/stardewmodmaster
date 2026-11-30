using System.Text.Json;

namespace StardewModMaster.Core.Story;

/// <summary>
/// A copy of a player's story progress at one moment (test API v4), game-free so it can be compared in tests:
/// flag sets by kind, quests, friendship points, modData and backpack counts.
/// </summary>
public sealed class ProgressSnapshot
{
    /// <summary>The flag-set kinds, in the order changes are listed.</summary>
    public static readonly string[] SetKinds = { "event", "mail", "mailbox", "mailTomorrow", "dialogueEvent", "answered", "trigger" };

    public Dictionary<string, HashSet<string>> Sets { get; } = SetKinds.ToDictionary(k => k, _ => new HashSet<string>(StringComparer.Ordinal));

    /// <summary>Quest id to whether it's completed.</summary>
    public Dictionary<string, bool> Quests { get; } = new(StringComparer.Ordinal);

    /// <summary>Villager name to friendship points.</summary>
    public Dictionary<string, int> Friendship { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> ModData { get; } = new(StringComparer.Ordinal);

    /// <summary>Qualified item id to how many are carried.</summary>
    public Dictionary<string, int> Items { get; } = new(StringComparer.Ordinal);

    /// <summary>What changed from <paramref name="before"/> to <paramref name="after"/>, each stamped with the tick and the event that was up.</summary>
    public static List<ProgressChange> Diff(ProgressSnapshot before, ProgressSnapshot after, long tick, string during)
    {
        var changes = new List<ProgressChange>();
        foreach (string kind in SetKinds)
        {
            var a = before.Sets[kind];
            var b = after.Sets[kind];
            foreach (string key in b.Where(k => !a.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
                changes.Add(new ProgressChange(kind, key, "added", tick, during));
            foreach (string key in a.Where(k => !b.Contains(k)).OrderBy(k => k, StringComparer.Ordinal))
                changes.Add(new ProgressChange(kind, key, "removed", tick, during));
        }
        foreach (var (id, done) in after.Quests.OrderBy(q => q.Key, StringComparer.Ordinal))
        {
            if (!before.Quests.TryGetValue(id, out bool wasDone))
                changes.Add(new ProgressChange("quest", id, done ? "completed" : "added", tick, during));
            else if (done && !wasDone)
                changes.Add(new ProgressChange("quest", id, "completed", tick, during));
        }
        foreach (string id in before.Quests.Keys.Where(k => !after.Quests.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal))
            changes.Add(new ProgressChange("quest", id, "removed", tick, during));
        foreach (string name in before.Friendship.Keys.Union(after.Friendship.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            int from = before.Friendship.TryGetValue(name, out int f) ? f : 0;
            int to = after.Friendship.TryGetValue(name, out int t) ? t : 0;
            if (from != to)
                changes.Add(new ProgressChange("friendship", name, Signed(to - from), tick, during) { From = from.ToString(), To = to.ToString() });
        }
        foreach (string key in before.ModData.Keys.Union(after.ModData.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            bool had = before.ModData.TryGetValue(key, out string? from);
            bool has = after.ModData.TryGetValue(key, out string? to);
            if (had && has && from != to)
                changes.Add(new ProgressChange("modData", key, "changed", tick, during) { From = from, To = to });
            else if (!had && has)
                changes.Add(new ProgressChange("modData", key, "added", tick, during) { To = to });
            else if (had && !has)
                changes.Add(new ProgressChange("modData", key, "removed", tick, during) { From = from });
        }
        foreach (string id in before.Items.Keys.Union(after.Items.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            int from = before.Items.TryGetValue(id, out int f) ? f : 0;
            int to = after.Items.TryGetValue(id, out int t) ? t : 0;
            if (from != to)
                changes.Add(new ProgressChange("item", id, Signed(to - from), tick, during) { From = from.ToString(), To = to.ToString() });
        }
        return changes;
    }

    public static string Signed(int n) => n >= 0 ? "+" + n : n.ToString();
}

/// <summary>One change in a player's progress (one entry of ProgressChanges' JSON).</summary>
public sealed record ProgressChange(string Kind, string Key, string Change, long Tick, string During)
{
    /// <summary>How the event in <see cref="During"/> ended (finished, skipped, interrupted, error), "" while it's up or with none.</summary>
    public string How { get; set; } = "";

    public string? From { get; init; }

    public string? To { get; init; }
}

/// <summary>
/// The running list of progress changes in a scenario: sampled snapshots are compared with the last one, so a flag set
/// and cleared between two samples (in one tick) doesn't show. <see cref="Mark"/> starts a new baseline.
/// </summary>
public sealed class ProgressLog
{
    private readonly List<ProgressChange> changes = new();
    private ProgressSnapshot last;
    private int baseline;

    public ProgressLog(ProgressSnapshot start) => last = start;

    /// <summary>Every change since the baseline, oldest first.</summary>
    public IReadOnlyList<ProgressChange> SinceBaseline => changes.Skip(baseline).ToList();

    public void Sample(ProgressSnapshot now, long tick, string during)
    {
        changes.AddRange(ProgressSnapshot.Diff(last, now, tick, during));
        last = now;
    }

    public void Mark(ProgressSnapshot now, long tick)
    {
        Sample(now, tick, "");
        baseline = changes.Count;
    }

    /// <summary>Stamps how an event ended on the changes made while it was up.</summary>
    public void Ended(string eventId, string how)
    {
        foreach (var c in changes.Where(c => c.During == eventId && c.How.Length == 0))
            c.How = how;
    }

    /// <summary>The JSON ProgressChanges returns: an array, oldest first ("[]" when nothing changed).</summary>
    public static string ToJson(IEnumerable<ProgressChange> list) => JsonSerializer.Serialize(list.Select(c => new
    {
        kind = c.Kind,
        key = c.Key,
        change = c.Change,
        from = c.From,
        to = c.To,
        tick = c.Tick,
        during = c.During,
        how = c.How,
    }), new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });

    /// <summary>
    /// The changes added up per (kind, key): a flag added then removed is nothing; friendship and items are summed;
    /// modData keeps its first "from" and last "to"; a quest added and completed is "completed".
    /// </summary>
    public static List<ProgressChange> Net(IEnumerable<ProgressChange> list)
    {
        var result = new List<ProgressChange>();
        foreach (var group in list.GroupBy(c => (c.Kind, c.Key)))
        {
            var all = group.ToList();
            var lastOne = all[^1];
            switch (group.Key.Kind)
            {
                case "friendship":
                case "item":
                {
                    int sum = all.Sum(c => int.Parse(c.Change));
                    if (sum != 0)
                        result.Add(lastOne with { Change = ProgressSnapshot.Signed(sum), From = all[0].From, To = lastOne.To });
                    break;
                }
                case "modData":
                {
                    string? from = all[0].Change == "added" ? null : all[0].From;
                    string? to = lastOne.Change == "removed" ? null : lastOne.To;
                    bool had = all[0].Change != "added";
                    bool has = lastOne.Change != "removed";
                    if (had && has && from != to)
                        result.Add(lastOne with { Change = "changed", From = from, To = to });
                    else if (!had && has)
                        result.Add(lastOne with { Change = "added", From = null, To = to });
                    else if (had && !has)
                        result.Add(lastOne with { Change = "removed", From = from, To = null });
                    break;
                }
                case "quest":
                {
                    bool startedWithout = all[0].Change is "added" or "completed";
                    if (lastOne.Change == "removed")
                    {
                        if (!startedWithout)
                            result.Add(lastOne);
                    }
                    else if (all.Any(c => c.Change == "completed"))
                        result.Add(lastOne with { Change = "completed" });
                    else if (startedWithout)
                        result.Add(lastOne with { Change = "added" });
                    break;
                }
                default:
                {
                    int score = all.Sum(c => c.Change == "added" ? 1 : -1);
                    if (score > 0)
                        result.Add(lastOne with { Change = "added" });
                    else if (score < 0)
                        result.Add(lastOne with { Change = "removed" });
                    break;
                }
            }
        }
        return result;
    }
}
