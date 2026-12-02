using System.Text.RegularExpressions;

namespace StardewModMaster.Core;

// Rules for the play-tests other mods give Mod Master (its test API): how their ids are made, how a list such as
// "startup,pack,meow:*" picks scenarios, and how run arguments ("cats=3;meow:pet-cat.slow=1") are read.
// Kept here, without the game, so `dotnet test` checks them.

/// <summary>Scenario ids. Mod Master's own are plain ("speed"); another mod's carry its short name ("meow:pet-cat").</summary>
public static class PlayTestIds
{
    private static readonly Regex Local = new("^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The short name a mod's scenarios are filed under: the last part of its unique ID, without a leading
    /// "Stardew", in lower case. afterian.StardewMeow -> meow, afterian.StardewBaddies -> baddies, someone.Tractor -> tractor.
    /// </summary>
    public static string PrefixFor(string uniqueId)
    {
        string last = (uniqueId ?? "").Trim();
        int dot = last.LastIndexOf('.');
        if (dot >= 0)
            last = last[(dot + 1)..];
        if (last.Length > "Stardew".Length && last.StartsWith("Stardew", StringComparison.OrdinalIgnoreCase))
            last = last["Stardew".Length..];
        var clean = new string(last.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        return clean.Length > 0 ? clean : "mod";
    }

    /// <summary>A mod's own part of a scenario id: lower case letters, digits and dashes, starting with a letter or digit.</summary>
    public static bool IsValidLocal(string id) => id != null && id.Length <= 60 && Local.IsMatch(id);

    /// <summary>The full id a mod's scenario runs under.</summary>
    public static string Full(string prefix, string localId) => prefix + ":" + localId;

    /// <summary>The mod short name in a full id ("meow" in "meow:pet-cat"); "" for Mod Master's own.</summary>
    public static string PrefixOf(string fullId)
    {
        int colon = fullId.IndexOf(':');
        return colon > 0 ? fullId[..colon] : "";
    }
}

/// <summary>
/// Which scenarios a run plays, from a comma-separated list: exact ids ("speed", "meow:pet-cat"),
/// a mod's whole set ("meow:*"), a group ("baddies:mine-*", "baddies:*-spawn") or everything ("*").
/// </summary>
public sealed class ScenarioSelector
{
    private readonly List<string> patterns;

    private ScenarioSelector(List<string> patterns) => this.patterns = patterns;

    public IReadOnlyList<string> Patterns => patterns;

    /// <summary>True when nothing was named (a plain run: everything not marked "only when named").</summary>
    public bool IsEmpty => patterns.Count == 0;

    public static ScenarioSelector Parse(string? list) => From((list ?? "").Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries));

    public static ScenarioSelector From(IEnumerable<string> items) =>
        new(items.Select(p => p.Trim().ToLowerInvariant()).Where(p => p.Length > 0).Distinct().ToList());

    /// <summary>
    /// True if the pattern names the id. A '*' anywhere stands for any run of characters (none too):
    /// "baddies:*", "baddies:mine-*", "baddies:*-spawn", "*". Without one, the whole id must match.
    /// </summary>
    public static bool Matches(string pattern, string id)
    {
        pattern = pattern.Trim().ToLowerInvariant();
        id = id.ToLowerInvariant();
        if (!pattern.Contains('*'))
            return pattern == id;
        string regex = "^" + string.Join(".*", pattern.Split('*').Select(Regex.Escape)) + "$";
        return Regex.IsMatch(id, regex, RegexOptions.CultureInvariant);
    }

    /// <summary>True if any pattern names this id. A pattern with '*' never picks a scenario that only runs when named.</summary>
    public bool Picks(string id, bool onlyWhenNamed = false) =>
        patterns.Any(p => onlyWhenNamed ? p == id.ToLowerInvariant() : Matches(p, id));

    /// <summary>Patterns that match none of these ids (a typo, or a mod that isn't installed).</summary>
    public IReadOnlyList<string> Unmatched(IEnumerable<string> ids)
    {
        var all = ids.ToList();
        return patterns.Where(p => !all.Any(id => Matches(p, id))).ToList();
    }
}

/// <summary>
/// Arguments for a run (SMM_SELFTEST_ARGS, selftest.bat -Args): "name=value" pairs split by ';'.
/// "meow:pet-cat.cats=3" is for that scenario only; "cats=3" for every scenario. A name without '=' is "1".
/// </summary>
public sealed class PlayTestArgs
{
    private readonly Dictionary<string, string> values;

    private PlayTestArgs(Dictionary<string, string> values) => this.values = values;

    public static readonly PlayTestArgs None = new(new Dictionary<string, string>());

    public int Count => values.Count;

    public IReadOnlyDictionary<string, string> All => values;

    public static PlayTestArgs Parse(string? raw)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in (raw ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string key = (eq < 0 ? part : part[..eq]).Trim();
            string value = eq < 0 ? "1" : part[(eq + 1)..].Trim();
            if (key.Length > 0)
                map[key] = value;
        }
        return new PlayTestArgs(map);
    }

    /// <summary>The value for this scenario: its own ("scenario.name") first, then the shared one; null if not given.</summary>
    public string? Get(string scenario, string name)
    {
        if (values.TryGetValue(scenario + "." + name, out string? own))
            return own;
        return values.TryGetValue(name, out string? shared) ? shared : null;
    }
}

/// <summary>A run's overall result from how its scenarios ended.</summary>
public static class PlayTestResult
{
    public const string Pass = "PASS";
    public const string Fail = "FAIL";

    /// <summary>Every scenario that ran was skipped (none failed or crashed).</summary>
    public const string Skip = "SKIP";

    /// <summary>
    /// FAIL if anything failed or crashed, or no scenario ran at all; SKIP if every scenario was skipped
    /// (e.g. launched-only ones from the console); otherwise PASS.
    /// </summary>
    public static string Of(int passed, int failed, int crashed, int skipped)
    {
        if (failed > 0 || crashed > 0)
            return Fail;
        if (passed > 0)
            return Pass;
        return skipped > 0 ? Skip : Fail;
    }
}
