namespace RsDiff.Core.Formats;

/// <summary>Minimal DDS reader for album art: DXT1 / DXT3 / DXT5 and uncompressed 32-bit. Returns RGBA pixels.</summary>
public static class Dds
{
    public static (int Width, int Height, byte[] Rgba) Decode(byte[] d)
    {
        if (d.Length < 128 || d[0] != 'D' || d[1] != 'D' || d[2] != 'S') throw new InvalidDataException("Not a DDS image.");
        int height = BitConverter.ToInt32(d, 12), width = BitConverter.ToInt32(d, 16);
        // Album art is 64–512 px; a damaged size must not overflow or allocate gigabytes.
        if (width is < 1 or > 4096 || height is < 1 or > 4096) throw new InvalidDataException("Damaged DDS image (bad size).");
        string four = System.Text.Encoding.ASCII.GetString(d, 84, 4);
        var rgba = new byte[width * height * 4];
        const int start = 128;
        if (four is "DXT1" or "DXT3" or "DXT5")
        {
            int blockSize = four == "DXT1" ? 8 : 16, p = start;
            for (int by = 0; by < (height + 3) / 4; by++)
            for (int bx = 0; bx < (width + 3) / 4; bx++, p += blockSize)
            {
                if (p + blockSize > d.Length) return (width, height, rgba);
                var alpha = new byte[16];
                Array.Fill(alpha, (byte)255);
                int colorAt = p;
                if (four == "DXT3")
                {
                    for (int i = 0; i < 16; i++) alpha[i] = (byte)(((d[p + i / 2] >> (i % 2 * 4)) & 0xF) * 17);
                    colorAt = p + 8;
                }
                else if (four == "DXT5")
                {
                    byte a0 = d[p], a1 = d[p + 1];
                    ulong bits = 0;
                    for (int i = 0; i < 6; i++) bits |= (ulong)d[p + 2 + i] << (8 * i);
                    for (int i = 0; i < 16; i++)
                    {
                        int code = (int)((bits >> (3 * i)) & 7);
                        alpha[i] = code switch
                        {
                            0 => a0, 1 => a1,
                            _ when a0 > a1 => (byte)(((8 - code) * a0 + (code - 1) * a1) / 7),
                            6 => 0, 7 => 255,
                            _ => (byte)(((6 - code) * a0 + (code - 1) * a1) / 5),
                        };
                    }
                    colorAt = p + 8;
                }
                ushort c0 = BitConverter.ToUInt16(d, colorAt), c1 = BitConverter.ToUInt16(d, colorAt + 2);
                uint idx = BitConverter.ToUInt32(d, colorAt + 4);
                var pal = new (int R, int G, int B, int A)[4];
                pal[0] = Rgb565(c0); pal[1] = Rgb565(c1);
                if (c0 > c1 || four != "DXT1")
                {
                    pal[2] = ((2 * pal[0].R + pal[1].R) / 3, (2 * pal[0].G + pal[1].G) / 3, (2 * pal[0].B + pal[1].B) / 3, 255);
                    pal[3] = ((pal[0].R + 2 * pal[1].R) / 3, (pal[0].G + 2 * pal[1].G) / 3, (pal[0].B + 2 * pal[1].B) / 3, 255);
                }
                else
                {
                    pal[2] = ((pal[0].R + pal[1].R) / 2, (pal[0].G + pal[1].G) / 2, (pal[0].B + pal[1].B) / 2, 255);
                    pal[3] = (0, 0, 0, 0);
                }
                for (int i = 0; i < 16; i++)
                {
                    int x = bx * 4 + i % 4, y = by * 4 + i / 4;
                    if (x >= width || y >= height) continue;
                    var c = pal[(idx >> (2 * i)) & 3];
                    int o = (y * width + x) * 4;
                    rgba[o] = (byte)c.R; rgba[o + 1] = (byte)c.G; rgba[o + 2] = (byte)c.B;
                    rgba[o + 3] = (byte)Math.Min(c.A, alpha[i]);
                }
            }
        }
        else
        {
            // Uncompressed: assume 32-bit BGRA.
            for (int i = 0; i < width * height && start + i * 4 + 3 < d.Length; i++)
            {
                rgba[i * 4] = d[start + i * 4 + 2]; rgba[i * 4 + 1] = d[start + i * 4 + 1];
                rgba[i * 4 + 2] = d[start + i * 4]; rgba[i * 4 + 3] = d[start + i * 4 + 3];
            }
        }
        return (width, height, rgba);
    }

    private static (int R, int G, int B, int A) Rgb565(ushort c) =>
        (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31, 255);
}
