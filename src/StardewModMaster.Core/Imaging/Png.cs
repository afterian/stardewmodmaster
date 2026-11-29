using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace StardewModMaster.Core.Imaging;

/// <summary>
/// Reads and writes PNG files without the game, so baselines can be loaded and compared anywhere (in-game, in
/// tests). Writes 8-bit RGBA. Reads the usual non-interlaced kinds: 8-bit grey, grey + alpha, RGB, RGBA and palette
/// (1, 2, 4 or 8 bits), which covers what the game, image editors and this class write.
/// </summary>
public static class Png
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    public static byte[] Encode(PixelImage image)
    {
        using var ms = new MemoryStream();
        ms.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), image.Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), image.Height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        WriteChunk(ms, "IHDR", ihdr);

        var raw = new byte[image.Height * (1 + image.Width * 4)];
        int o = 0;
        for (int y = 0; y < image.Height; y++)
        {
            raw[o++] = 0; // no filter
            for (int x = 0; x < image.Width; x++)
            {
                uint p = image[x, y];
                raw[o++] = PixelImage.R(p);
                raw[o++] = PixelImage.G(p);
                raw[o++] = PixelImage.B(p);
                raw[o++] = PixelImage.A(p);
            }
        }
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true))
                zs.Write(raw);
            WriteChunk(ms, "IDAT", z.ToArray());
        }
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    public static void Save(PixelImage image, string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, Encode(image));
    }

    public static PixelImage Load(string path) => Decode(File.ReadAllBytes(path));

    public static PixelImage Decode(byte[] data)
    {
        if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException("not a PNG file");
        int width = 0, height = 0, depth = 0, kind = 0, interlace = 0;
        byte[]? palette = null, paletteAlpha = null;
        using var idat = new MemoryStream();
        int pos = 8;
        while (pos + 8 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            if (len < 0 || pos + 12 + len > data.Length)
                throw new InvalidDataException($"PNG chunk {type} runs past the end of the file");
            var body = data.AsSpan(pos + 8, len);
            switch (type)
            {
                case "IHDR":
                    width = BinaryPrimitives.ReadInt32BigEndian(body);
                    height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                    depth = body[8];
                    kind = body[9];
                    interlace = body[12];
                    break;
                case "PLTE":
                    palette = body.ToArray();
                    break;
                case "tRNS":
                    paletteAlpha = body.ToArray();
                    break;
                case "IDAT":
                    idat.Write(body);
                    break;
            }
            pos += 12 + len;
            if (type == "IEND")
                break;
        }
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("PNG has no size (no IHDR)");
        if (interlace != 0)
            throw new InvalidDataException("interlaced PNGs aren't supported: save it again without interlacing");
        int channels = kind switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException($"PNG colour type {kind} isn't supported") };
        if (kind == 3 ? depth is not (1 or 2 or 4 or 8) : depth != 8)
            throw new InvalidDataException($"PNG bit depth {depth} isn't supported for colour type {kind} (use 8-bit)");
        if (kind == 3 && palette == null)
            throw new InvalidDataException("palette PNG without a palette");

        int bitsPerPixel = channels * depth;
        int stride = (width * bitsPerPixel + 7) / 8;
        int bpp = Math.Max(1, bitsPerPixel / 8);
        var raw = new byte[height * (stride + 1)];
        idat.Position = 0;
        using (var zs = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int read = 0;
            while (read < raw.Length)
            {
                int n = zs.Read(raw, read, raw.Length - read);
                if (n == 0)
                    throw new InvalidDataException("PNG image data is cut short");
                read += n;
            }
        }

        var image = new PixelImage(width, height);
        var prev = new byte[stride];
        var line = new byte[stride];
        for (int y = 0; y < height; y++)
        {
            int at = y * (stride + 1);
            byte filter = raw[at];
            Array.Copy(raw, at + 1, line, 0, stride);
            Unfilter(filter, line, prev, bpp);
            for (int x = 0; x < width; x++)
                image[x, y] = PixelAt(line, x, kind, depth, palette, paletteAlpha);
            (prev, line) = (line, prev);
        }
        return image;
    }

    private static uint PixelAt(byte[] line, int x, int kind, int depth, byte[]? palette, byte[]? trns)
    {
        switch (kind)
        {
            case 0:
                return PixelImage.Pack(line[x], line[x], line[x]);
            case 2:
                return PixelImage.Pack(line[x * 3], line[x * 3 + 1], line[x * 3 + 2]);
            case 4:
                return PixelImage.Pack(line[x * 2], line[x * 2], line[x * 2], line[x * 2 + 1]);
            case 6:
                return PixelImage.Pack(line[x * 4], line[x * 4 + 1], line[x * 4 + 2], line[x * 4 + 3]);
            default:
                int perByte = 8 / depth;
                int b = line[x / perByte];
                int shift = 8 - depth * (x % perByte + 1);
                int index = (b >> shift) & ((1 << depth) - 1);
                if (index * 3 + 2 >= palette!.Length)
                    return 0;
                byte a = trns != null && index < trns.Length ? trns[index] : (byte)255;
                return PixelImage.Pack(palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], a);
        }
    }

    private static void Unfilter(byte filter, byte[] line, byte[] prev, int bpp)
    {
        for (int i = 0; i < line.Length; i++)
        {
            int left = i >= bpp ? line[i - bpp] : 0, up = prev[i], upLeft = i >= bpp ? prev[i - bpp] : 0;
            line[i] = filter switch
            {
                0 => line[i],
                1 => (byte)(line[i] + left),
                2 => (byte)(line[i] + up),
                3 => (byte)(line[i] + (left + up) / 2),
                4 => (byte)(line[i] + Paeth(left, up, upLeft)),
                _ => throw new InvalidDataException($"PNG filter {filter} isn't valid"),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream s, string type, byte[] body)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, body.Length);
        s.Write(buf);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(body);
        uint crc = Crc32(typeBytes, 0xFFFFFFFFu);
        crc = Crc32(body, crc) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(buf, crc);
        s.Write(buf);
    }

    private static uint[]? crcTable;

    private static uint Crc32(byte[] data, uint crc)
    {
        var table = crcTable ??= MakeTable();
        foreach (byte b in data)
            crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }
}
