using System;
using System.Collections.Generic;

namespace StardewModMaster.Core.Imaging;

/// <summary>
/// A picture as plain pixels, with no game or graphics references, so the render API's checks (bounds, colours,
/// comparing with a baseline) are tested without the game. A pixel is packed the way MonoGame's
/// <c>Color.PackedValue</c> is: R in the low byte, then G, B, and A in the high byte.
/// </summary>
public sealed class PixelImage
{
    public PixelImage(int width, int height, uint[]? pixels = null)
    {
        if (width < 0 || height < 0)
            throw new ArgumentOutOfRangeException(nameof(width), $"a picture can't be {width} x {height}");
        pixels ??= new uint[width * height];
        if (pixels.Length != width * height)
            throw new ArgumentException($"{pixels.Length} pixels don't make a {width} x {height} picture", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Row by row from the top-left.</summary>
    public uint[] Pixels { get; }

    public uint this[int x, int y]
    {
        get => Pixels[y * Width + x];
        set => Pixels[y * Width + x] = value;
    }

    public static uint Pack(byte r, byte g, byte b, byte a = 255) => (uint)(r | (g << 8) | (b << 16) | (a << 24));

    public static byte R(uint c) => (byte)c;
    public static byte G(uint c) => (byte)(c >> 8);
    public static byte B(uint c) => (byte)(c >> 16);
    public static byte A(uint c) => (byte)(c >> 24);

    /// <summary>The largest difference in any one channel (0 = the same colour, 255 = as far apart as can be).</summary>
    public static int Delta(uint a, uint b) =>
        Math.Max(Math.Max(Math.Abs(R(a) - R(b)), Math.Abs(G(a) - G(b))), Math.Max(Math.Abs(B(a) - B(b)), Math.Abs(A(a) - A(b))));

    public static bool Near(uint a, uint b, int tolerance) => Delta(a, b) <= tolerance;

    public static PixelImage Filled(int width, int height, uint color)
    {
        var px = new uint[width * height];
        Array.Fill(px, color);
        return new PixelImage(width, height, px);
    }

    public PixelImage Clone() => new(Width, Height, (uint[])Pixels.Clone());

    /// <summary>The part inside <paramref name="area"/> (clipped to the picture; empty if they don't overlap).</summary>
    public PixelImage Crop(PixelRect area)
    {
        var r = area.Intersect(new PixelRect(0, 0, Width, Height));
        var dst = new uint[r.Width * r.Height];
        for (int y = 0; y < r.Height; y++)
            Array.Copy(Pixels, (r.Y + y) * Width + r.X, dst, y * r.Width, r.Width);
        return new PixelImage(r.Width, r.Height, dst);
    }

    /// <summary>Nearest-neighbour resize (the way the game scales its pixel art).</summary>
    public PixelImage Resize(int width, int height)
    {
        if (width == Width && height == Height)
            return Clone();
        var dst = new uint[width * height];
        if (Width > 0 && Height > 0)
            for (int y = 0; y < height; y++)
            {
                int sy = Math.Min(Height - 1, (int)((long)y * Height / height));
                for (int x = 0; x < width; x++)
                    dst[y * width + x] = Pixels[sy * Width + Math.Min(Width - 1, (int)((long)x * Width / width))];
            }
        return new PixelImage(width, height, dst);
    }

    /// <summary>This picture with <paramref name="other"/> to its right (tops aligned; the gap below the shorter one is clear).</summary>
    public PixelImage Beside(PixelImage other, int gap = 0, uint gapColor = 0)
    {
        int w = Width + gap + other.Width, h = Math.Max(Height, other.Height);
        var dst = new PixelImage(w, h);
        if (gap > 0)
            for (int y = 0; y < h; y++)
                for (int x = Width; x < Width + gap; x++)
                    dst[x, y] = gapColor;
        Blit(this, dst, 0);
        Blit(other, dst, Width + gap);
        return dst;
    }

    private static void Blit(PixelImage src, PixelImage dst, int atX)
    {
        for (int y = 0; y < src.Height; y++)
            Array.Copy(src.Pixels, y * src.Width, dst.Pixels, y * dst.Width + atX, src.Width);
    }

    /// <summary>The smallest box holding every pixel that isn't the background (within the tolerance). Empty if none.</summary>
    public PixelRect Bounds(uint background = 0, int tolerance = 0)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (!Near(Pixels[y * Width + x], background, tolerance))
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
        return maxX < 0 ? PixelRect.Empty : new PixelRect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    /// <summary>How many pixels are this colour (within the tolerance).</summary>
    public int Count(uint color, int tolerance = 0)
    {
        int n = 0;
        foreach (uint p in Pixels)
            if (Near(p, color, tolerance))
                n++;
        return n;
    }

    /// <summary>Percent of the picture (0-100) that isn't the background.</summary>
    public double Coverage(uint background = 0, int tolerance = 0)
    {
        if (Pixels.Length == 0)
            return 0;
        int drawn = Pixels.Length - Count(background, tolerance);
        return drawn * 100.0 / Pixels.Length;
    }

    /// <summary>The average colour of the pixels that aren't the background (the background itself if there are none).</summary>
    public uint Average(uint background = 0, int tolerance = 0)
    {
        long r = 0, g = 0, b = 0, a = 0, n = 0;
        foreach (uint p in Pixels)
        {
            if (Near(p, background, tolerance))
                continue;
            r += R(p); g += G(p); b += B(p); a += A(p); n++;
        }
        return n == 0 ? background : Pack((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n));
    }

    /// <summary>How many different colours the picture has.</summary>
    public int DistinctColors() => new HashSet<uint>(Pixels).Count;

    /// <summary>Every pixel made fully opaque (keeps the colour as drawn).</summary>
    public PixelImage Opaque()
    {
        var px = (uint[])Pixels.Clone();
        for (int i = 0; i < px.Length; i++)
            px[i] |= 0xFF000000u;
        return new PixelImage(Width, Height, px);
    }

    /// <summary>Lays this picture over <paramref name="under"/> (same size), the way the game lays the HUD over the world: premultiplied alpha.</summary>
    public PixelImage Over(PixelImage under)
    {
        if (under.Width != Width || under.Height != Height)
            throw new ArgumentException($"can't lay a {Width} x {Height} picture over a {under.Width} x {under.Height} one");
        var px = new uint[Pixels.Length];
        for (int i = 0; i < px.Length; i++)
        {
            uint u = Pixels[i], w = under.Pixels[i];
            int keep = 255 - A(u);
            if (A(u) == 0)
            {
                px[i] = w;
                continue;
            }
            px[i] = Pack(
                (byte)Math.Min(255, R(u) + R(w) * keep / 255),
                (byte)Math.Min(255, G(u) + G(w) * keep / 255),
                (byte)Math.Min(255, B(u) + B(w) * keep / 255),
                (byte)Math.Min(255, A(u) + A(w) * keep / 255));
        }
        return new PixelImage(Width, Height, px);
    }

    /// <summary>"#RRGGBBAA".</summary>
    public static string Hex(uint c) => $"#{R(c):X2}{G(c):X2}{B(c):X2}{A(c):X2}";
}

/// <summary>A box of pixels (x, y from the top-left).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public static readonly PixelRect Empty = new(0, 0, 0, 0);

    public bool IsEmpty => Width <= 0 || Height <= 0;
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public PixelRect Intersect(PixelRect o)
    {
        int x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        int r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r <= x || b <= y ? Empty : new PixelRect(x, y, r - x, b - y);
    }

    public override string ToString() => IsEmpty ? "nothing" : $"{Width}x{Height} at ({X}, {Y})";
}
