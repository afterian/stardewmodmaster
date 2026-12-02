using System;
using System.IO;
using System.IO.Compression;
using StardewModMaster.Core.Imaging;

namespace StardewModMaster.Tests;

public class ImagingTests
{
    private static readonly uint Red = PixelImage.Pack(255, 0, 0);
    private static readonly uint Blue = PixelImage.Pack(0, 0, 255);
    private static readonly uint Clear = 0;

    /// <summary>8 x 6, clear, with a red 3 x 2 box at (2, 1).</summary>
    private static PixelImage Box()
    {
        var img = new PixelImage(8, 6);
        for (int y = 1; y < 3; y++)
            for (int x = 2; x < 5; x++)
                img[x, y] = Red;
        return img;
    }

    [Fact]
    public void Pack_matches_monogame_color_packed_value()
    {
        // MonoGame's Color(1, 2, 3, 4).PackedValue is 0x04030201.
        Assert.Equal(0x04030201u, PixelImage.Pack(1, 2, 3, 4));
        Assert.Equal("#01020304", PixelImage.Hex(PixelImage.Pack(1, 2, 3, 4)));
    }

    [Fact]
    public void Bounds_count_coverage_and_average_see_only_what_was_drawn()
    {
        var img = Box();
        Assert.Equal(new PixelRect(2, 1, 3, 2), img.Bounds());
        Assert.Equal(6, img.Count(Red));
        Assert.Equal(6 * 100.0 / 48, img.Coverage(), 6);
        Assert.Equal(Red, img.Average());
        Assert.Equal(2, img.DistinctColors());
        Assert.True(new PixelImage(4, 4).Bounds().IsEmpty);
        Assert.Equal(Clear, new PixelImage(4, 4).Average());
    }

    [Fact]
    public void Tolerance_forgives_small_changes_only()
    {
        var img = Box();
        uint nearlyRed = PixelImage.Pack(250, 4, 0);
        Assert.Equal(6, img.Count(nearlyRed, tolerance: 5));
        Assert.Equal(0, img.Count(nearlyRed, tolerance: 4));
        Assert.Equal(5, PixelImage.Delta(Red, nearlyRed));
    }

    [Fact]
    public void Crop_clips_to_the_picture()
    {
        var img = Box();
        var c = img.Crop(new PixelRect(2, 1, 3, 2));
        Assert.Equal((3, 2), (c.Width, c.Height));
        Assert.Equal(6, c.Count(Red));
        var clipped = img.Crop(new PixelRect(6, 4, 10, 10));
        Assert.Equal((2, 2), (clipped.Width, clipped.Height));
        Assert.Equal(0, img.Crop(new PixelRect(20, 20, 2, 2)).Width);
    }

    [Fact]
    public void Resize_is_nearest_neighbour()
    {
        var img = new PixelImage(2, 1, new[] { Red, Blue });
        var big = img.Resize(4, 2);
        Assert.Equal(new[] { Red, Red, Blue, Blue, Red, Red, Blue, Blue }, big.Pixels);
    }

    [Fact]
    public void Beside_lays_pictures_left_to_right()
    {
        var a = PixelImage.Filled(2, 2, Red);
        var b = PixelImage.Filled(1, 3, Blue);
        var s = a.Beside(b, gap: 1, gapColor: PixelImage.Pack(0, 0, 0));
        Assert.Equal((4, 3), (s.Width, s.Height));
        Assert.Equal(Red, s[1, 1]);
        Assert.Equal(PixelImage.Pack(0, 0, 0), s[2, 0]);
        Assert.Equal(Blue, s[3, 2]);
        Assert.Equal(Clear, s[0, 2]);
    }

    [Fact]
    public void Over_lays_premultiplied_ui_on_the_world()
    {
        var world = PixelImage.Filled(1, 1, PixelImage.Pack(0, 0, 200));
        var halfRed = new PixelImage(1, 1, new[] { PixelImage.Pack(128, 0, 0, 128) });
        uint p = halfRed.Over(world)[0, 0];
        Assert.Equal(128, PixelImage.R(p));
        Assert.Equal(200 * 127 / 255, PixelImage.B(p));
        Assert.Equal(255, PixelImage.A(p));
        Assert.Equal(world[0, 0], new PixelImage(1, 1).Over(world)[0, 0]);
    }

    [Fact]
    public void Diff_of_the_same_picture_is_identical()
    {
        var d = PixelDiff.Compare(Box(), Box());
        Assert.True(d.Identical);
        Assert.True(d.Within(0));
        Assert.True(d.ChangedArea.IsEmpty);
        Assert.Contains("identical", d.Summary);
    }

    [Fact]
    public void Diff_finds_where_and_how_much_changed()
    {
        var after = Box();
        after[7, 5] = Blue;
        after[6, 4] = PixelImage.Pack(0, 0, 3, 3);
        var d = PixelDiff.Compare(Box(), after, tolerance: 4);
        Assert.Equal(1, d.ChangedPixels);
        Assert.Equal(new PixelRect(7, 5, 1, 1), d.ChangedArea);
        Assert.Equal(255, d.MaxDelta);
        Assert.Equal(100.0 / 48, d.ChangedPercent, 6);
        Assert.False(d.Within(2));
        Assert.True(d.Within(2.1));
        Assert.Equal(PixelDiff.Marker, d.Picture[7, 5]);
        Assert.NotEqual(PixelDiff.Marker, d.Picture[6, 4]);

        var strict = PixelDiff.Compare(Box(), after, tolerance: 0);
        Assert.Equal(2, strict.ChangedPixels);
        Assert.Equal(new PixelRect(6, 4, 2, 2), strict.ChangedArea);
    }

    [Fact]
    public void Diff_of_different_sizes_never_matches()
    {
        var d = PixelDiff.Compare(Box(), new PixelImage(8, 5));
        Assert.False(d.SameSize);
        Assert.False(d.Within(100));
        Assert.Contains("expected 8x6, got 8x5", d.Summary);
    }

    [Fact]
    public void Png_round_trips_every_pixel()
    {
        var img = Box();
        img[0, 0] = PixelImage.Pack(1, 2, 3, 4);
        img[7, 5] = PixelImage.Pack(200, 100, 50, 128);
        var back = Png.Decode(Png.Encode(img));
        Assert.Equal((img.Width, img.Height), (back.Width, back.Height));
        Assert.Equal(img.Pixels, back.Pixels);
    }

    [Fact]
    public void Png_reads_filtered_rgb_and_palette_files()
    {
        // RGB, every row with a different filter (what image editors write).
        var rgb = new byte[] { 10, 20, 30, 40, 50, 60 }; // two pixels per row
        var rows = new (byte Filter, byte[] Data)[]
        {
            (0, rgb),
            (1, new byte[] { 10, 20, 30, 30, 30, 30 }),   // sub: second pixel = first + 30
            (2, new byte[] { 0, 0, 0, 0, 0, 0 }),         // up: same as the row above
            (3, new byte[] { 5, 10, 15, 15, 15, 15 }),    // average of left and up
            (4, new byte[] { 0, 0, 0, 0, 0, 0 }),         // paeth: same as above
        };
        var png = Build(2, rows.Length, kind: 2, depth: 8, rows, palette: null);
        var img = Png.Decode(png);
        for (int y = 0; y < rows.Length; y++)
        {
            Assert.Equal(PixelImage.Pack(10, 20, 30), img[0, y]);
            Assert.Equal(PixelImage.Pack(40, 50, 60), img[1, y]);
        }

        // 2-bit palette with a transparent entry.
        var pal = Build(4, 1, kind: 3, depth: 2, new[] { ((byte)0, new byte[] { 0b00_01_10_00 }) }, palette: new byte[] { 0, 0, 0, 255, 0, 0, 0, 0, 255 }, trns: new byte[] { 0 });
        var p = Png.Decode(pal);
        Assert.Equal(new[] { 0u, Red, Blue, 0u }, p.Pixels);
    }

    [Fact]
    public void Png_refuses_what_it_cant_read()
    {
        Assert.Throws<InvalidDataException>(() => Png.Decode(new byte[] { 1, 2, 3 }));
        var sixteen = Build(1, 1, kind: 2, depth: 16, new[] { ((byte)0, new byte[6]) }, null);
        Assert.Throws<InvalidDataException>(() => Png.Decode(sixteen));
    }

    [Fact]
    public void Baseline_missing_keeps_the_picture_and_fails_with_what_to_do()
    {
        using var dir = new TempDir();
        string baseline = Path.Combine(dir.Path, "mod", "baselines", "box.png");
        var r = Baseline.Check(Box(), baseline, Path.Combine(dir.Path, "files"), "box", record: false, 0, 0);
        Assert.False(r.Passed);
        Assert.Contains("no baseline", r.Detail);
        Assert.Contains("baselines=record", r.Detail);
        Assert.True(File.Exists(Path.Combine(dir.Path, "files", "box.actual.png")));
        Assert.False(File.Exists(baseline));
    }

    [Fact]
    public void Baseline_record_then_match_then_catch_a_change()
    {
        using var dir = new TempDir();
        string baseline = Path.Combine(dir.Path, "mod", "baselines", "box.png");
        string files = Path.Combine(dir.Path, "files");

        var rec = Baseline.Check(Box(), baseline, files, "box", record: true, 0, 0);
        Assert.True(rec.Passed);
        Assert.True(rec.Recorded);
        Assert.True(File.Exists(baseline));

        var same = Baseline.Check(Box(), baseline, files, "box", record: false, 0, 0);
        Assert.True(same.Passed, same.Detail);
        Assert.True(same.Diff!.Identical);

        var changed = Box();
        changed[0, 0] = Blue;
        var bad = Baseline.Check(changed, baseline, files, "box", record: false, 0, 0);
        Assert.False(bad.Passed);
        Assert.Contains("1 of 48 pixels changed", bad.Detail);
        Assert.True(File.Exists(Path.Combine(files, "box.diff.png")));
        Assert.True(File.Exists(Path.Combine(files, "box.expected.png")));
        Assert.Equal(PixelDiff.Marker, Png.Load(Path.Combine(files, "box.diff.png"))[0, 0]);

        var loose = Baseline.Check(changed, baseline, files, "box", record: false, maxChangedPercent: 5, 0);
        Assert.True(loose.Passed, loose.Detail);
    }

    [Fact]
    public void Baseline_that_isnt_a_png_fails_cleanly()
    {
        using var dir = new TempDir();
        string baseline = Path.Combine(dir.Path, "box.png");
        File.WriteAllText(baseline, "not a picture");
        var r = Baseline.Check(Box(), baseline, dir.Path, "box", false, 0, 0);
        Assert.False(r.Passed);
        Assert.Contains("can't be read", r.Detail);
    }

    /// <summary>A PNG with the given raw rows (filter byte + data), for decoding tests.</summary>
    private static byte[] Build(int w, int h, byte kind, byte depth, (byte Filter, byte[] Data)[] rows, byte[]? palette, byte[]? trns = null)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), w);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = depth;
        ihdr[9] = kind;
        Chunk(ms, "IHDR", ihdr);
        if (palette != null)
            Chunk(ms, "PLTE", palette);
        if (trns != null)
            Chunk(ms, "tRNS", trns);
        using var raw = new MemoryStream();
        foreach (var (f, d) in rows)
        {
            raw.WriteByte(f);
            raw.Write(d);
        }
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, leaveOpen: true))
            zs.Write(raw.ToArray());
        Chunk(ms, "IDAT", z.ToArray());
        Chunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    /// <summary>A chunk with a dummy CRC (the decoder doesn't check CRCs).</summary>
    private static void Chunk(Stream s, string type, byte[] body)
    {
        var len = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, body.Length);
        s.Write(len);
        s.Write(System.Text.Encoding.ASCII.GetBytes(type));
        s.Write(body);
        s.Write(new byte[4]);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "smm-img-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
