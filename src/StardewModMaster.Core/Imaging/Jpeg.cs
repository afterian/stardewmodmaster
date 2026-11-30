namespace StardewModMaster.Core.Imaging;

/// <summary>
/// A small baseline JPEG encoder (no chroma subsampling) for flipbook frames: no outside libraries, so it runs and is
/// tested without the game. Alpha is ignored (frames are opaque). Based on the classic public-domain JPEG encoder
/// design (standard quantisation and Huffman tables, AAN forward DCT).
/// </summary>
public static class Jpeg
{
    private static readonly byte[] ZigZag =
    {
        0, 1, 5, 6, 14, 15, 27, 28, 2, 4, 7, 13, 16, 26, 29, 42, 3, 8, 12, 17, 25, 30, 41, 43, 9, 11, 18, 24, 31, 40, 44, 53,
        10, 19, 23, 32, 39, 45, 52, 54, 20, 22, 33, 38, 46, 51, 55, 60, 21, 34, 37, 47, 50, 56, 59, 61, 35, 36, 48, 49, 57, 58, 62, 63,
    };

    private static readonly int[] LumQuant =
    {
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    };

    private static readonly int[] ChromQuant =
    {
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    };

    private static readonly byte[] DcLumCounts = { 0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0 };
    private static readonly byte[] DcLumValues = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
    private static readonly byte[] AcLumCounts = { 0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d };
    private static readonly byte[] AcLumValues =
    {
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07, 0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08,
        0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0, 0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59,
        0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6,
        0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
        0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8, 0xf9, 0xfa,
    };
    private static readonly byte[] DcChromCounts = { 0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0 };
    private static readonly byte[] DcChromValues = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
    private static readonly byte[] AcChromCounts = { 0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77 };
    private static readonly byte[] AcChromValues =
    {
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71, 0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91,
        0xa1, 0xb1, 0xc1, 0x09, 0x23, 0x33, 0x52, 0xf0, 0x15, 0x62, 0x72, 0xd1, 0x0a, 0x16, 0x24, 0x34, 0xe1, 0x25, 0xf1, 0x17, 0x18, 0x19, 0x1a, 0x26,
        0x27, 0x28, 0x29, 0x2a, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58,
        0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4,
        0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda,
        0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8, 0xf9, 0xfa,
    };

    private static readonly double[] AanScale = { 1.0, 1.387039845, 1.306562965, 1.175875602, 1.0, 0.785694958, 0.541196100, 0.275899379 };

    private sealed class Tables
    {
        public readonly byte[] Y = new byte[64];
        public readonly byte[] C = new byte[64];
        public readonly double[] FdtY = new double[64];
        public readonly double[] FdtC = new double[64];
    }

    private static Tables MakeTables(int quality)
    {
        quality = Math.Clamp(quality, 1, 100);
        int sf = quality < 50 ? 5000 / quality : 200 - quality * 2;
        var t = new Tables();
        for (int i = 0; i < 64; i++)
        {
            t.Y[ZigZag[i]] = (byte)Math.Clamp((LumQuant[i] * sf + 50) / 100, 1, 255);
            t.C[ZigZag[i]] = (byte)Math.Clamp((ChromQuant[i] * sf + 50) / 100, 1, 255);
        }
        int k = 0;
        for (int row = 0; row < 8; row++)
            for (int col = 0; col < 8; col++, k++)
            {
                t.FdtY[k] = 1.0 / (t.Y[ZigZag[k]] * AanScale[row] * AanScale[col] * 8.0);
                t.FdtC[k] = 1.0 / (t.C[ZigZag[k]] * AanScale[row] * AanScale[col] * 8.0);
            }
        return t;
    }

    /// <summary>Huffman code (value, length) per symbol.</summary>
    private static (int Code, int Length)[] Huffman(byte[] counts, byte[] values)
    {
        var table = new (int, int)[256];
        int code = 0, pos = 0;
        for (int len = 1; len <= 16; len++)
        {
            for (int j = 0; j < counts[len - 1]; j++)
                table[values[pos++]] = (code++, len);
            code <<= 1;
        }
        return table;
    }

    private static readonly (int, int)[] DcY = Huffman(DcLumCounts, DcLumValues);
    private static readonly (int, int)[] AcY = Huffman(AcLumCounts, AcLumValues);
    private static readonly (int, int)[] DcC = Huffman(DcChromCounts, DcChromValues);
    private static readonly (int, int)[] AcC = Huffman(AcChromCounts, AcChromValues);

    private sealed class BitWriter
    {
        private readonly Stream s;
        private int buffer;
        private int count;

        public BitWriter(Stream s) => this.s = s;

        public void Write(int code, int length)
        {
            for (int i = length - 1; i >= 0; i--)
            {
                buffer = (buffer << 1) | ((code >> i) & 1);
                if (++count == 8)
                {
                    s.WriteByte((byte)buffer);
                    if (buffer == 0xFF)
                        s.WriteByte(0);
                    buffer = 0;
                    count = 0;
                }
            }
        }

        public void Flush()
        {
            if (count > 0)
                Write((1 << (8 - count)) - 1, 8 - count); // pad with ones
        }
    }

    /// <summary>Encodes a picture as a baseline JPEG (quality 1 to 100).</summary>
    public static byte[] Encode(PixelImage image, int quality = 75)
    {
        if (image.Width <= 0 || image.Height <= 0 || image.Width > 65535 || image.Height > 65535)
            throw new ArgumentOutOfRangeException(nameof(image), $"can't encode a {image.Width}x{image.Height} JPEG");
        var t = MakeTables(quality);
        using var ms = new MemoryStream();
        void Marker(int m) { ms.WriteByte(0xFF); ms.WriteByte((byte)m); }
        void Word(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }

        Marker(0xD8); // SOI
        Marker(0xE0); Word(16); ms.Write(new byte[] { (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 });
        Marker(0xDB); Word(132);
        ms.WriteByte(0); ms.Write(t.Y);
        ms.WriteByte(1); ms.Write(t.C);
        Marker(0xC0); Word(17); ms.WriteByte(8); Word(image.Height); Word(image.Width); ms.WriteByte(3);
        ms.Write(new byte[] { 1, 0x11, 0, 2, 0x11, 1, 3, 0x11, 1 });
        Marker(0xC4); Word(2 + 4 * 17 + DcLumValues.Length + AcLumValues.Length + DcChromValues.Length + AcChromValues.Length);
        ms.WriteByte(0x00); ms.Write(DcLumCounts); ms.Write(DcLumValues);
        ms.WriteByte(0x10); ms.Write(AcLumCounts); ms.Write(AcLumValues);
        ms.WriteByte(0x01); ms.Write(DcChromCounts); ms.Write(DcChromValues);
        ms.WriteByte(0x11); ms.Write(AcChromCounts); ms.Write(AcChromValues);
        Marker(0xDA); Word(12); ms.WriteByte(3);
        ms.Write(new byte[] { 1, 0x00, 2, 0x11, 3, 0x11, 0, 0x3F, 0 });

        var bits = new BitWriter(ms);
        var yb = new double[64];
        var ub = new double[64];
        var vb = new double[64];
        int dcY = 0, dcU = 0, dcV = 0;
        int w = image.Width, h = image.Height;
        var px = image.Pixels;
        for (int by = 0; by < h; by += 8)
        {
            for (int bx = 0; bx < w; bx += 8)
            {
                for (int i = 0; i < 64; i++)
                {
                    int x = Math.Min(bx + (i & 7), w - 1), y = Math.Min(by + (i >> 3), h - 1);
                    uint c = px[y * w + x];
                    double r = c & 0xFF, g = (c >> 8) & 0xFF, b = (c >> 16) & 0xFF;
                    yb[i] = 0.299 * r + 0.587 * g + 0.114 * b - 128;
                    ub[i] = -0.16874 * r - 0.33126 * g + 0.5 * b;
                    vb[i] = 0.5 * r - 0.41869 * g - 0.08131 * b;
                }
                dcY = Block(bits, yb, t.FdtY, dcY, DcY, AcY);
                dcU = Block(bits, ub, t.FdtC, dcU, DcC, AcC);
                dcV = Block(bits, vb, t.FdtC, dcV, DcC, AcC);
            }
        }
        bits.Flush();
        Marker(0xD9); // EOI
        return ms.ToArray();
    }

    private static int Block(BitWriter bits, double[] data, double[] fdt, int prevDc, (int Code, int Length)[] dc, (int Code, int Length)[] ac)
    {
        Fdct(data);
        var q = new int[64];
        for (int i = 0; i < 64; i++)
            q[ZigZag[i]] = (int)Math.Round(data[i] * fdt[i]);

        int diff = q[0] - prevDc;
        if (diff == 0)
            bits.Write(dc[0].Code, dc[0].Length);
        else
        {
            var (val, len) = Category(diff);
            bits.Write(dc[len].Code, dc[len].Length);
            bits.Write(val, len);
        }

        int end = 63;
        while (end > 0 && q[end] == 0)
            end--;
        if (end == 0)
        {
            bits.Write(ac[0x00].Code, ac[0x00].Length); // EOB
            return q[0];
        }
        int i2 = 1;
        while (i2 <= end)
        {
            int start = i2;
            while (q[i2] == 0 && i2 <= end)
                i2++;
            int zeros = i2 - start;
            while (zeros >= 16)
            {
                bits.Write(ac[0xF0].Code, ac[0xF0].Length);
                zeros -= 16;
            }
            var (val, len) = Category(q[i2]);
            int sym = (zeros << 4) | len;
            bits.Write(ac[sym].Code, ac[sym].Length);
            bits.Write(val, len);
            i2++;
        }
        if (end != 63)
            bits.Write(ac[0x00].Code, ac[0x00].Length);
        return q[0];
    }

    private static (int Value, int Length) Category(int v)
    {
        int a = Math.Abs(v), len = 0;
        while (a > 0)
        {
            len++;
            a >>= 1;
        }
        int val = v < 0 ? v + (1 << len) - 1 : v;
        return (val, len);
    }

    /// <summary>AAN forward DCT in place (rows then columns); outputs need the AAN scale folded into the divisors.</summary>
    private static void Fdct(double[] d)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (int k = 0; k < 8; k++)
            {
                int o = pass == 0 ? k * 8 : k, s = pass == 0 ? 1 : 8;
                double d0 = d[o], d1 = d[o + s], d2 = d[o + 2 * s], d3 = d[o + 3 * s], d4 = d[o + 4 * s], d5 = d[o + 5 * s], d6 = d[o + 6 * s], d7 = d[o + 7 * s];
                double t0 = d0 + d7, t7 = d0 - d7, t1 = d1 + d6, t6 = d1 - d6, t2 = d2 + d5, t5 = d2 - d5, t3 = d3 + d4, t4 = d3 - d4;
                double t10 = t0 + t3, t13 = t0 - t3, t11 = t1 + t2, t12 = t1 - t2;
                d[o] = t10 + t11;
                d[o + 4 * s] = t10 - t11;
                double z1 = (t12 + t13) * 0.707106781;
                d[o + 2 * s] = t13 + z1;
                d[o + 6 * s] = t13 - z1;
                t10 = t4 + t5;
                t11 = t5 + t6;
                t12 = t6 + t7;
                double z5 = (t10 - t12) * 0.382683433;
                double z2 = 0.541196100 * t10 + z5;
                double z4 = 1.306562965 * t12 + z5;
                double z3 = t11 * 0.707106781;
                double z11 = t7 + z3, z13 = t7 - z3;
                d[o + 5 * s] = z13 + z2;
                d[o + 3 * s] = z13 - z2;
                d[o + s] = z11 + z4;
                d[o + 7 * s] = z11 - z4;
            }
        }
    }
}
