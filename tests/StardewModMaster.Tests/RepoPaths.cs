namespace StardewModMaster.Tests;

internal static class RepoPaths
{
    /// <summary>The repo root: the first parent folder that has deploy/mods.json.</summary>
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "deploy", "mods.json")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
        }
    }
}
