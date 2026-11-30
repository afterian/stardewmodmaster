namespace StardewModMaster.Core.Story;

/// <summary>How one answer item picks a choice.</summary>
public enum AnswerKind
{
    /// <summary>"2": the second choice, counting from 1.</summary>
    Number,

    /// <summary>"~fur": the first choice whose shown text contains "fur", ignoring case.</summary>
    Text,

    /// <summary>"#SA_Ask": the choice whose response key is SA_Ask.</summary>
    Key,

    /// <summary>"*": the first choice.</summary>
    Any,
}

/// <summary>One item of an answers string (test API v4: PlayEvent and Talk).</summary>
public sealed record AnswerItem(string Raw, AnswerKind Kind, int Number, string Text)
{
    /// <summary>The index of the choice this item picks among (key, shown text) choices, or -1 if none matches.</summary>
    public int Pick(IReadOnlyList<(string Key, string Text)> choices)
    {
        switch (Kind)
        {
            case AnswerKind.Any:
                return choices.Count > 0 ? 0 : -1;
            case AnswerKind.Number:
                return Number >= 1 && Number <= choices.Count ? Number - 1 : -1;
            case AnswerKind.Key:
                for (int i = 0; i < choices.Count; i++)
                    if (string.Equals(choices[i].Key, Text, StringComparison.Ordinal))
                        return i;
                return -1;
            default:
                for (int i = 0; i < choices.Count; i++)
                    if ((choices[i].Text ?? "").Contains(Text, StringComparison.OrdinalIgnoreCase))
                        return i;
                return -1;
        }
    }
}

/// <summary>
/// The answers queue PlayEvent and Talk take: comma-separated items used in the order questions appear. Each is a
/// number ("2"), "~text", "#key" or "*". A comma inside ~text is written \,.
/// </summary>
public sealed class AnswerQueue
{
    public const string Forms = "use a number (2), ~words in the choice (~fur), #responseKey (#SA_Ask) or * (the first choice), separated by commas";

    private readonly Queue<AnswerItem> items;

    private AnswerQueue(IEnumerable<AnswerItem> items) => this.items = new Queue<AnswerItem>(items);

    public int Remaining => items.Count;

    public IEnumerable<AnswerItem> Left => items;

    /// <summary>Reads an answers string. "" is an empty queue. Throws <see cref="FormatException"/> naming the bad item.</summary>
    public static AnswerQueue Parse(string? answers)
    {
        var list = new List<AnswerItem>();
        if (string.IsNullOrWhiteSpace(answers))
            return new AnswerQueue(list);
        foreach (string raw in Split(answers))
        {
            string item = raw.Trim();
            if (item.Length == 0)
                throw new FormatException($"an answer is empty in \"{answers}\": {Forms}");
            if (item == "*")
                list.Add(new AnswerItem(item, AnswerKind.Any, 0, ""));
            else if (item[0] == '~')
            {
                string text = item[1..].Trim();
                if (text.Length == 0)
                    throw new FormatException($"\"{item}\" is an answer with no words after ~: {Forms}");
                list.Add(new AnswerItem(item, AnswerKind.Text, 0, text));
            }
            else if (item[0] == '#')
            {
                string key = item[1..].Trim();
                if (key.Length == 0)
                    throw new FormatException($"\"{item}\" is an answer with no response key after #: {Forms}");
                list.Add(new AnswerItem(item, AnswerKind.Key, 0, key));
            }
            else if (int.TryParse(item, out int n))
            {
                if (n < 1)
                    throw new FormatException($"answer \"{item}\": choices count from 1");
                list.Add(new AnswerItem(item, AnswerKind.Number, n, ""));
            }
            else
                throw new FormatException($"can't read answer \"{item}\": {Forms}");
        }
        return new AnswerQueue(list);
    }

    /// <summary>The next item, or null when none is left.</summary>
    public AnswerItem? Next() => items.Count > 0 ? items.Dequeue() : null;

    /// <summary>Splits on commas that aren't escaped as \, (the escape is removed).</summary>
    private static IEnumerable<string> Split(string s)
    {
        var current = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == ',')
            {
                current.Append(',');
                i++;
            }
            else if (s[i] == ',')
            {
                yield return current.ToString();
                current.Clear();
            }
            else
                current.Append(s[i]);
        }
        yield return current.ToString();
    }
}
