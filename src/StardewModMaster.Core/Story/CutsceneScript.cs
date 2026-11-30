namespace StardewModMaster.Core.Story;

/// <summary>
/// An event script file for the cutscene lab and the cutscene scenario: one command per line (joined with /) or the
/// usual single slash-separated line. Lines starting with # are options ("# location: BusStop", "# answers: 2,~fur")
/// or comments; blank lines are skipped.
/// </summary>
public sealed class CutsceneScript
{
    private CutsceneScript(string script, IReadOnlyDictionary<string, string> options, IReadOnlyList<string> commands)
    {
        Script = script;
        Options = options;
        Commands = commands;
    }

    /// <summary>The event script as the game reads it (slash-separated).</summary>
    public string Script { get; }

    /// <summary>Options from "# name: value" lines, names in lower case.</summary>
    public IReadOnlyDictionary<string, string> Options { get; }

    /// <summary>The script's parts in order (music, camera, actors, then one per command).</summary>
    public IReadOnlyList<string> Commands { get; }

    public string? Location => Options.TryGetValue("location", out var v) && v.Length > 0 ? v : null;

    public string Answers => Options.TryGetValue("answers", out var v) ? v : "";

    /// <summary>Reads a script file's text. Throws <see cref="FormatException"/> if there's no script or it's too short.</summary>
    public static CutsceneScript Parse(string text)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();
        foreach (string raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
                continue;
            if (line.StartsWith('#'))
            {
                string body = line.TrimStart('#').Trim();
                int colon = body.IndexOf(':');
                if (colon > 0 && !body[..colon].Contains(' '))
                    options[body[..colon].Trim().ToLowerInvariant()] = body[(colon + 1)..].Trim();
                continue;
            }
            lines.Add(line);
        }
        if (lines.Count == 0)
            throw new FormatException("the file has no event script (only blank lines and # lines)");
        string script = lines.Count == 1 ? lines[0] : string.Join("/", lines.Select(l => l.Trim('/')));
        var commands = script.Split('/').Select(c => c.Trim()).ToList();
        if (commands.Count < 4)
            throw new FormatException($"an event script needs music/camera/actors and at least one command, but this has {commands.Count} part(s): \"{Shorten(script)}\"");
        return new CutsceneScript(script, options, commands);
    }

    private static string Shorten(string s) => s.Length > 80 ? s[..80] + "..." : s;
}
