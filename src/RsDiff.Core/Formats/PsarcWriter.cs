using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace RsDiff.Core.Formats;

/// <summary>
/// Writes a small, unencrypted PSARC (R70). Used only to make "notes-only" copies of song files for analysis
/// elsewhere (`rsdiff notes`); never to write into the Rocksmith folder. <see cref="Psarc"/> reads the result.
/// </summary>
public static class PsarcWriter
{
    private const int BlockSize = 65536;

    public static void Write(Stream output, IReadOnlyList<(string Name, byte[] Data)> files)
    {
        // Entry 0 is the list of names; the others are the files in that order.
        var datas = new List<byte[]> { Encoding.UTF8.GetBytes(string.Join("\n", files.Select(f => f.Name))) };
        datas.AddRange(files.Select(f => f.Data));
        var blocks = new List<byte[]>();
        var entries = new List<(int FirstBlock, long Length)>();
        foreach (var d in datas)
        {
            entries.Add((blocks.Count, d.Length));
            for (int o = 0; o < Math.Max(1, d.Length); o += BlockSize)
            {
                var chunk = d.AsSpan(o, Math.Min(BlockSize, d.Length - o));
                var ms = new MemoryStream();
                using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, true)) z.Write(chunk);
                // Blocks are always zlib (the reader tells stored blocks apart by their header), except a full block that
                // doesn't shrink: that one is stored as is and marked with size 0.
                byte[] b = ms.Length < BlockSize ? ms.ToArray() : chunk.Length == BlockSize ? chunk.ToArray()
                    : throw new InvalidOperationException("A PSARC block didn't fit.");
                blocks.Add(b);
            }
        }

        int tocLen = 32 + entries.Count * 30 + blocks.Count * 2;
        var head = new byte[32];
        "PSAR"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(4), 0x00010004);
        "zlib"u8.CopyTo(head.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), (uint)tocLen);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(16), 30);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(20), (uint)entries.Count);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(24), BlockSize);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(28), 0); // flags 0: table of contents not encrypted
        output.Write(head);

        long offset = tocLen;
        var blockOffsets = new List<long>(blocks.Count);
        foreach (var b in blocks) { blockOffsets.Add(offset); offset += b.Length; }
        var e = new byte[30];
        foreach (var (first, length) in entries)
        {
            Array.Clear(e);
            BinaryPrimitives.WriteUInt32BigEndian(e.AsSpan(16), (uint)first);
            WriteU40(e.AsSpan(20), length);
            WriteU40(e.AsSpan(25), blockOffsets[first]);
            output.Write(e);
        }
        var s = new byte[2];
        foreach (var b in blocks)
        {
            BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)(b.Length == BlockSize ? 0 : b.Length));
            output.Write(s);
        }
        foreach (var b in blocks) output.Write(b);
    }

    private static void WriteU40(Span<byte> at, long v)
    {
        for (int i = 0; i < 5; i++) at[i] = (byte)(v >> (8 * (4 - i)));
    }

    /// <summary>The parts of a song file the analysis reads: manifests, arrangements (SNG, and XML if the author left
    /// one in) and the CDLC toolkit note. Leaves out audio, album art, vocals, tones and the rest.</summary>
    public static bool IsNoteData(string name) =>
        (name.StartsWith("manifests/", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)) ||
        (name.StartsWith("songs/bin/", StringComparison.Ordinal) && name.EndsWith(".sng", StringComparison.Ordinal) &&
         !name.EndsWith("_vocals.sng", StringComparison.Ordinal) && !name.EndsWith("_jvocals.sng", StringComparison.Ordinal)) ||
        (name.StartsWith("songs/arr/", StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal)) ||
        name.EndsWith("toolkit.version", StringComparison.OrdinalIgnoreCase);
}
