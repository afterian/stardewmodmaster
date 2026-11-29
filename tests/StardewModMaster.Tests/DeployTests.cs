using System.Text.Json;
using System.Text.RegularExpressions;

namespace StardewModMaster.Tests;

/// <summary>Checks on the pack loader files, so a typo never reaches the PC watcher or the Decks.</summary>
public class DeployTests
{
    private static JsonElement[] Mods()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "mods.json")));
        return doc.RootElement.GetProperty("mods").EnumerateArray().Select(e => e.Clone()).ToArray();
    }

    [Fact]
    public void ModsJsonIsValid()
    {
        var mods = Mods();
        Assert.NotEmpty(mods);
        var names = new HashSet<string>();
        foreach (var m in mods)
        {
            string name = m.GetProperty("name").GetString()!;
            Assert.Matches("^[A-Za-z0-9]+$", name);   // used in file and asset names
            Assert.True(names.Add(name), $"{name} is listed twice");
            Assert.Matches("^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", m.GetProperty("repo").GetString()!);
            Assert.EndsWith(".csproj", m.GetProperty("project").GetString()!);
        }
    }

    [Fact]
    public void ModMasterIsInThePackAndBuildsFromThisRepo()
    {
        var self = Mods().Single(m => m.GetProperty("name").GetString() == "StardewModMaster");
        Assert.Equal("afterian/stardewmodmaster", self.GetProperty("repo").GetString());
        Assert.True(File.Exists(Path.Combine(RepoPaths.Root, self.GetProperty("project").GetString()!)));
        Assert.Contains("\"afterian/stardewmodmaster\"", File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "pc", "setup-pc.ps1")));
        Assert.Contains("REPO=\"afterian/stardewmodmaster\"", File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "deck", "install.sh")));
        Assert.Contains("\"afterian/stardewmodmaster\"", File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "windows", "install.ps1")));
        Assert.Contains("repos/afterian/stardewmodmaster/contents/deploy/windows/install.ps1", File.ReadAllText(Path.Combine(RepoPaths.Root, "deploy", "windows", "Install-Stardew-ModMaster.bat")));
    }

    [Fact]
    public void ManifestHasAVersionTheBuildCanStamp()
    {
        string text = File.ReadAllText(Path.Combine(RepoPaths.Root, "src", "StardewModMaster", "manifest.json"));
        Assert.Matches(new Regex("\"Version\"\\s*:\\s*\"\\d+\\.\\d+\\.\\d+\""), text);
        Assert.Contains("\"UniqueID\": \"afterian.StardewModMaster\"", text);
    }

    [Fact]
    public void NoLeftoverEnergisticsPathsInTheLoader()
    {
        // The pack used to live in stardewenergistics; only mods.json (its entry) and the migration notes may name it.
        foreach (var f in Directory.EnumerateFiles(Path.Combine(RepoPaths.Root, "deploy"), "*", SearchOption.AllDirectories))
        {
            if (f.EndsWith("mods.json") || f.EndsWith("install.sh") || f.EndsWith("setup-pc.ps1"))
                continue;
            string text = File.ReadAllText(f);
            Assert.DoesNotContain("stardew-energistics", text);
            Assert.DoesNotContain("StardewEnergistics\\", text);
        }
    }
}
