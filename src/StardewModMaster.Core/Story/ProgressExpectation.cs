using System.Text.RegularExpressions;

namespace StardewModMaster.Core.Story;

/// <summary>One expected change in ExpectProgress's list.</summary>
public sealed record ExpectedChange(string Raw, string Kind, string Key, string Change, int Amount = 0, bool AtLeast = false)
{
    public bool Matches(ProgressChange c)
    {
        if (c.Kind != Kind || !string.Equals(c.Key, Key, StringComparison.Ordinal))
            return false;
        switch (Kind)
        {
            case "friendship":
            case "item":
            {
                int got = int.Parse(c.Change);
                if (AtLeast)
                    return Amount >= 0 ? got >= Amount : got <= Amount;
                return Change == "any+" ? got > 0 : Change == "any-" ? got < 0 : got == Amount;
            }
            default:
                return c.Change == Change;
        }
    }
}

/// <summary>What ExpectProgress found: passed, and if not, what was missing and what wasn't expected.</summary>
public sealed record ProgressVerdict(bool Passed, IReadOnlyList<string> Missing, IReadOnlyList<string> Unexpected, string Error = "")
{
    public string Detail => Error.Length > 0
        ? Error
        : Passed ? "" : $"missing: {(Missing.Count == 0 ? "nothing" : string.Join(", ", Missing))}; unexpected: {(Unexpected.Count == 0 ? "nothing" : string.Join(", ", Unexpected))}";
}

/// <summary>
/// ExpectProgress (test API v4): reads a list such as "+event {mod}_E1_AbigailRoom, +mail X, quest 12 completed,
/// friendship Abigail +80, friendship Abigail >= +50, +item (O)388" and checks a scenario's net changes have exactly
/// those among keys that start with a prefix. {mod} stands for the calling mod's unique ID.
/// </summary>
public static class ProgressExpectation
{
    public const string Forms = "+event <key>, -event <key>, +mail <key>, +mailbox <key>, +mailTomorrow <key>, +dialogueEvent <key>, +answered <key>, +trigger <key>, +quest <id>, -quest <id>, quest <id> completed, friendship <npc> +80, friendship <npc> >= +50, +item <qualified id> [count], -item <qualified id> [count], +modData <key>, -modData <key>, ~modData <key> (changed)";

    private static readonly string[] Kinds = ProgressSnapshot.SetKinds.Concat(new[] { "quest", "modData", "item" }).ToArray();

    public static string Expand(string s, string modId) => (s ?? "").Replace("{mod}", modId ?? "", StringComparison.Ordinal);

    /// <summary>Reads the list. Throws <see cref="FormatException"/> with can't read "item" and the valid forms.</summary>
    public static List<ExpectedChange> Parse(string expected, string modId)
    {
        var list = new List<ExpectedChange>();
        foreach (string part in Expand(expected, modId).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            list.Add(ParseOne(part));
        return list;
    }

    private static ExpectedChange ParseOne(string item)
    {
        FormatException Bad() => new($"can't read \"{item}\": use {Forms}");
        var words = Regex.Split(item.Trim(), @"\s+");
        if (words.Length >= 2 && words[0] == "friendship")
        {
            if (words.Length == 3 && TryAmount(words[2], out int n))
                return new ExpectedChange(item, "friendship", words[1], ProgressSnapshot.Signed(n), n);
            if (words.Length == 4 && words[2] == ">=" && TryAmount(words[3], out int m))
                return new ExpectedChange(item, "friendship", words[1], ">=", m, AtLeast: true);
            throw Bad();
        }
        if (words.Length == 3 && words[0] == "quest" && words[2] == "completed")
            return new ExpectedChange(item, "quest", words[1], "completed");
        if (words.Length < 2 || words[0].Length < 2 || words[0][0] is not ('+' or '-' or '~'))
            throw Bad();
        char sign = words[0][0];
        string kind = Kinds.FirstOrDefault(k => string.Equals(k, words[0][1..], StringComparison.OrdinalIgnoreCase)) ?? throw Bad();
        if (kind == "item")
        {
            if (sign == '~' || words.Length > 3)
                throw Bad();
            if (words.Length == 3)
            {
                if (!int.TryParse(words[2].TrimStart('+', '-'), out int count) || count <= 0)
                    throw Bad();
                int amount = sign == '+' ? count : -count;
                return new ExpectedChange(item, "item", words[1], ProgressSnapshot.Signed(amount), amount);
            }
            return new ExpectedChange(item, "item", words[1], sign == '+' ? "any+" : "any-");
        }
        if (words.Length != 2)
            throw Bad();
        if (sign == '~')
            return kind == "modData" ? new ExpectedChange(item, kind, words[1], "changed") : throw Bad();
        return new ExpectedChange(item, kind, words[1], sign == '+' ? "added" : "removed");
    }

    private static bool TryAmount(string s, out int n) => int.TryParse(s, out n) && (s.StartsWith('+') || s.StartsWith('-'));

    /// <summary>
    /// Checks the net changes against the list. Changes whose key doesn't start with <paramref name="prefix"/> are left
    /// out, except friendship and items, which go by name: when a prefix is given, only the villagers and items the list
    /// names are compared; with no prefix, every change counts.
    /// </summary>
    public static ProgressVerdict Check(string expected, string prefix, string modId, IEnumerable<ProgressChange> changes)
    {
        List<ExpectedChange> want;
        try
        {
            want = Parse(expected, modId);
        }
        catch (FormatException e)
        {
            return new ProgressVerdict(false, Array.Empty<string>(), Array.Empty<string>(), e.Message);
        }
        prefix = Expand(prefix, modId);
        var net = ProgressLog.Net(changes);
        var named = want.Where(w => w.Kind is "friendship" or "item").Select(w => (w.Kind, w.Key)).ToHashSet();
        var relevant = net.Where(c => c.Kind is "friendship" or "item"
            ? prefix.Length == 0 || named.Contains((c.Kind, c.Key))
            : c.Key.StartsWith(prefix, StringComparison.Ordinal)).ToList();

        var missing = new List<string>();
        var used = new HashSet<ProgressChange>();
        foreach (var w in want)
        {
            var hit = relevant.FirstOrDefault(c => !used.Contains(c) && w.Matches(c));
            if (hit == null)
                missing.Add(w.Raw);
            else
                used.Add(hit);
        }
        var unexpected = relevant.Where(c => !used.Contains(c)).Select(Describe).ToList();
        return new ProgressVerdict(missing.Count == 0 && unexpected.Count == 0, missing, unexpected);
    }

    /// <summary>A change written the way ExpectProgress's list writes it.</summary>
    public static string Describe(ProgressChange c) => c.Kind switch
    {
        "friendship" => $"friendship {c.Key} {c.Change}",
        "item" => $"{(c.Change.StartsWith('-') ? "-" : "+")}item {c.Key} {c.Change.TrimStart('+', '-')}",
        "quest" when c.Change == "completed" => $"quest {c.Key} completed",
        "modData" when c.Change == "changed" => $"~modData {c.Key}",
        _ => $"{(c.Change == "removed" ? "-" : "+")}{c.Kind} {c.Key}",
    };
}
