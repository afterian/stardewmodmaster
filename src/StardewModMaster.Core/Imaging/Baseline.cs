using System;
using System.IO;

namespace StardewModMaster.Core.Imaging;

/// <summary>What <see cref="Baseline.Check"/> found.</summary>
/// <param name="Passed">The picture matches the baseline (or was just recorded as the new one).</param>
/// <param name="Detail">One line for the check's detail: how it differs, or what to do.</param>
/// <param name="Diff">The comparison, when there was a baseline to compare with.</param>
/// <param name="Recorded">The picture was written as the baseline this time.</param>
/// <param name="Saved">Files written for a person to look at: the picture as drawn, and the diff when it didn't match.</param>
public sealed record BaselineResult(bool Passed, string Detail, PixelDiff? Diff, bool Recorded, string[] Saved);

/// <summary>
/// Golden-picture checks: compare what was drawn with a baseline PNG that a person looked at and kept. No baseline yet
/// (or <c>record</c>): the picture is kept for a person to look at; with <c>record</c> it becomes the baseline.
/// </summary>
public static class Baseline
{
    /// <param name="actual">What was drawn this time.</param>
    /// <param name="baselinePath">The kept PNG (in the calling mod's folder).</param>
    /// <param name="outputFolder">Where this run's pictures go (the run's files folder for the scenario).</param>
    /// <param name="name">File name stem for this run's pictures ("hp-bar" -> hp-bar.actual.png, hp-bar.diff.png).</param>
    /// <param name="record">Write the picture as the baseline instead of comparing.</param>
    /// <param name="maxChangedPercent">How much of the picture (percent) may change and still match.</param>
    /// <param name="tolerance">How much a channel may change (0-255) before the pixel counts as changed.</param>
    public static BaselineResult Check(PixelImage actual, string baselinePath, string outputFolder, string name, bool record, double maxChangedPercent, int tolerance)
    {
        string actualPath = Path.Combine(outputFolder, name + ".actual.png");
        Png.Save(actual, actualPath);

        if (record)
        {
            Png.Save(actual, baselinePath);
            return new BaselineResult(true, $"recorded a new baseline {actual.Width}x{actual.Height} at {baselinePath}", null, true, new[] { actualPath });
        }
        if (!File.Exists(baselinePath))
            return new BaselineResult(false,
                $"no baseline at {baselinePath} yet. Look at {name}.actual.png in this run's files; if it's right, copy it there (or run with baselines=record)",
                null, false, new[] { actualPath });

        PixelImage expected;
        try
        {
            expected = Png.Load(baselinePath);
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            return new BaselineResult(false, $"the baseline {baselinePath} can't be read: {e.Message}", null, false, new[] { actualPath });
        }

        var diff = PixelDiff.Compare(expected, actual, tolerance);
        bool ok = diff.Within(maxChangedPercent);
        if (ok)
            return new BaselineResult(true, $"{diff.Summary} (allowed {maxChangedPercent:0.###}%, tolerance {tolerance})", diff, false, new[] { actualPath });

        string diffPath = Path.Combine(outputFolder, name + ".diff.png");
        string expectedPath = Path.Combine(outputFolder, name + ".expected.png");
        Png.Save(diff.Picture, diffPath);
        File.Copy(baselinePath, expectedPath, overwrite: true);
        return new BaselineResult(false,
            $"{diff.Summary} (allowed {maxChangedPercent:0.###}%, tolerance {tolerance}); see {name}.diff.png (changes in magenta), {name}.expected.png and {name}.actual.png",
            diff, false, new[] { actualPath, expectedPath, diffPath });
    }
}
