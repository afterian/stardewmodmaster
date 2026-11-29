using System;

namespace StardewModMaster.Core.Imaging;

/// <summary>
/// How two pictures differ, pixel by pixel. A pixel counts as changed when any channel (R, G, B or A) differs by
/// more than the tolerance, so a small tolerance forgives rounding while any real change in the art shows.
/// </summary>
public sealed class PixelDiff
{
    private PixelDiff(int width, int height, bool sameSize, int changed, int maxDelta, double meanDelta, PixelRect area, PixelImage picture, string sizes)
    {
        Width = width;
        Height = height;
        SameSize = sameSize;
        ChangedPixels = changed;
        MaxDelta = maxDelta;
        MeanDelta = meanDelta;
        ChangedArea = area;
        Picture = picture;
        sizeText = sizes;
    }

    private readonly string sizeText;

    public int Width { get; }
    public int Height { get; }

    /// <summary>False when the two pictures aren't the same size: then every pixel counts as changed.</summary>
    public bool SameSize { get; }

    public int ChangedPixels { get; }

    /// <summary>Percent (0-100) of the pixels that changed.</summary>
    public double ChangedPercent => Width * Height == 0 ? (SameSize ? 0 : 100) : ChangedPixels * 100.0 / (Width * Height);

    /// <summary>The biggest change in one channel of one pixel (0-255).</summary>
    public int MaxDelta { get; }

    /// <summary>The average of each pixel's biggest channel change, over the whole picture.</summary>
    public double MeanDelta { get; }

    /// <summary>The smallest box holding every changed pixel (empty if nothing changed).</summary>
    public PixelRect ChangedArea { get; }

    /// <summary>The changes to look at: changed pixels bright magenta, the rest a faded grey copy of the expected picture.</summary>
    public PixelImage Picture { get; }

    public bool Identical => SameSize && ChangedPixels == 0;

    /// <summary>True if the pictures are the same size and at most <paramref name="maxChangedPercent"/> of the pixels changed.</summary>
    public bool Within(double maxChangedPercent) => SameSize && ChangedPercent <= maxChangedPercent + 1e-9;

    public string Summary => !SameSize
        ? $"different sizes: {sizeText}"
        : ChangedPixels == 0
            ? $"identical ({Width}x{Height})"
            : $"{ChangedPixels} of {Width * Height} pixels changed ({ChangedPercent:0.###}%), in {ChangedArea}; biggest change {MaxDelta}/255, mean {MeanDelta:0.##}";

    public static readonly uint Marker = PixelImage.Pack(255, 0, 255);

    /// <param name="expected">The baseline: what it should look like.</param>
    /// <param name="actual">What was drawn this time.</param>
    /// <param name="tolerance">A pixel is changed only if a channel differs by more than this (0-255).</param>
    public static PixelDiff Compare(PixelImage expected, PixelImage actual, int tolerance = 0)
    {
        tolerance = Math.Clamp(tolerance, 0, 255);
        string sizes = $"expected {expected.Width}x{expected.Height}, got {actual.Width}x{actual.Height}";
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            int w = Math.Max(expected.Width, actual.Width), h = Math.Max(expected.Height, actual.Height);
            return new PixelDiff(w, h, false, w * h, 255, 255, new PixelRect(0, 0, w, h), PixelImage.Filled(w, h, Marker), sizes);
        }

        int width = expected.Width, height = expected.Height;
        var picture = new PixelImage(width, height);
        int changed = 0, max = 0;
        long sum = 0;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                uint e = expected[x, y], a = actual[x, y];
                int d = PixelImage.Delta(e, a);
                sum += d;
                if (d > max)
                    max = d;
                if (d > tolerance)
                {
                    changed++;
                    picture[x, y] = Marker;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
                else
                {
                    // Faded grey of what was expected, so the marked changes stand out but you can see where they are.
                    int grey = (PixelImage.R(e) * 30 + PixelImage.G(e) * 59 + PixelImage.B(e) * 11) / 100 * PixelImage.A(e) / 255;
                    byte v = (byte)(160 + grey * 95 / 255);
                    picture[x, y] = PixelImage.Pack(v, v, v);
                }
            }
        var area = maxX < 0 ? PixelRect.Empty : new PixelRect(minX, minY, maxX - minX + 1, maxY - minY + 1);
        double mean = width * height == 0 ? 0 : (double)sum / (width * height);
        return new PixelDiff(width, height, true, changed, max, mean, area, picture, sizes);
    }
}
