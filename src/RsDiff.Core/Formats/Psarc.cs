using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace RsDiff.Core.Formats;

public sealed class PsarcException(string message) : Exception(message);

/// <summary>
/// Read-only Rocksmith 2014 PSARC archive.
/// Format reference: Rocksmith2014.NET (MIT, iminashi). Big endian:
/// header (32 bytes): "PSAR", u16 major, u16 minor, "zlib", u32 tocLength, u32 entrySize,
/// u32 entryCount, u32 blockSize, u32 flags; ToC (AES-256-CFB when flags == 4);
/// entry (30 bytes): md5[16], u32 zIndex, u40 length, u40 offset.
/// The first entry lists the names of the other entries.
/// </summary>
public sealed class Psarc : IDisposable
{
    private static readonly byte[] Key = Convert.FromHexString(
        "C53DB23870A1A2F71CAE64061FDD0E1157309DC85204D4C5BFDF25090DF2572C");

    private readonly Stream _stream;
    private readonly bool _owns;
    private readonly uint _blockSize;
    private readonly uint[] _blocks;
    private readonly List<(uint ZIndex, long Length, long Offset)> _entries = [];
    private readonly Dictionary<string, int> _byName = [];

    public IReadOnlyList<string> Names { get; }

    public Psarc(string path) : this(File.OpenRead(path), true) { }

    public Psarc(Stream stream, bool ownsStream = false)
    {
        _stream = stream;
        _owns = ownsStream;
        try { (_blockSize, _blocks, Names) = ReadHeader(); }
        catch
        {
            // A file that isn't a PSARC (or is damaged) must not stay open (locked) until the app tidies up (R66).
            if (_owns) _stream.Dispose();
            throw;
        }
    }

    private (uint BlockSize, uint[] Blocks, List<string> Names) ReadHeader()
    {
        Span<byte> head = stackalloc byte[32];
        _stream.Position = 0;
        if (_stream.ReadAtLeast(head, 32, throwOnEndOfStream: false) != 32 || !head[..4].SequenceEqual("PSAR"u8))
            throw new PsarcException("Not a PSARC file (bad magic).");
        if (!head[8..12].SequenceEqual("zlib"u8))
            throw new PsarcException("Unsupported PSARC compression method.");

        uint tocLen = BinaryPrimitives.ReadUInt32BigEndian(head[12..]);
        uint entrySize = BinaryPrimitives.ReadUInt32BigEndian(head[16..]);
        uint entryCount = BinaryPrimitives.ReadUInt32BigEndian(head[20..]);
        uint blockSize = BinaryPrimitives.ReadUInt32BigEndian(head[24..]);
        // Real files use 64 KiB blocks. Anything that isn't a sensible power of two is damage (R66: 0xFFFFFFFF overflowed).
        if (blockSize < 1024 || blockSize > 16 * 1024 * 1024 || (blockSize & (blockSize - 1)) != 0)
            throw new PsarcException($"Unexpected block size {blockSize}.");
        uint flags = BinaryPrimitives.ReadUInt32BigEndian(head[28..]);

        // A damaged header must not make us allocate gigabytes or read past the file.
        if (tocLen < 32 || tocLen > _stream.Length || entrySize < 30 || (long)entryCount * entrySize > tocLen - 32)
            throw new PsarcException("Damaged PSARC file (bad table of contents).");
        int tocSize = (int)tocLen - 32;
        var raw = new byte[tocSize];
        _stream.ReadExactly(raw);
        if (flags == 4)
        {
            using var aes = Aes.Create();
            aes.Key = Key;
            var padded = new byte[(tocSize + 15) / 16 * 16];
            raw.CopyTo(padded, 0);
            raw = aes.DecryptCfb(padded, new byte[16], PaddingMode.None, 128)[..tocSize];
        }

        int pos = 0;
        for (int i = 0; i < entryCount; i++)
        {
            var e = raw.AsSpan(pos, (int)entrySize);
            _entries.Add((BinaryPrimitives.ReadUInt32BigEndian(e[16..]), ReadU40(e[20..]), ReadU40(e[25..])));
            pos += (int)entrySize;
        }

        int zType = (int)Math.Round(Math.Log(blockSize, 256));
        if (zType is < 2 or > 4) throw new PsarcException($"Unexpected block size {blockSize}.");
        var table = raw.AsSpan(pos);
        var blocks = new uint[table.Length / zType];
        for (int i = 0; i < blocks.Length; i++)
        {
            uint v = 0;
            for (int b = 0; b < zType; b++) v = (v << 8) | table[i * zType + b];
            blocks[i] = v;
        }

        var names = new List<string>();
        if (_entries.Count > 0)
        {
            var blob = Encoding.UTF8.GetString(Inflate(0, blockSize, blocks));
            names.AddRange(blob.Replace("\r", "").Split('\n'));
        }
        for (int i = 0; i < names.Count && i + 1 < _entries.Count; i++)
            _byName.TryAdd(names[i], i + 1);
        return (blockSize, blocks, names);
    }

    private static long ReadU40(ReadOnlySpan<byte> b) =>
        ((long)b[0] << 32) | ((long)b[1] << 24) | ((long)b[2] << 16) | ((long)b[3] << 8) | b[4];

    private const long MaxEntry = 512L * 1024 * 1024;   // far above any song file part; damage beyond that

    private byte[] Inflate(int index) => Inflate(index, _blockSize, _blocks);

    private byte[] Inflate(int index, uint blockSize, uint[] blocks)
    {
        var (zIndex, length, offset) = _entries[index];
        if (length > MaxEntry || offset > _stream.Length) throw new PsarcException("Damaged PSARC file (entry too large).");
        // Grows as it is filled, so a damaged length can't reserve memory up front.
        var output = new MemoryStream((int)Math.Min(length, 16 * 1024 * 1024));
        _stream.Position = offset;
        long z = zIndex;
        var buffer = new byte[blockSize];
        var unpacked = new byte[blockSize];
        while (output.Length < length)
        {
            if (z >= blocks.Length) throw new PsarcException("Block table overrun.");
            int size = (int)blocks[z];
            if (size == 0)
            {
                _stream.ReadExactly(buffer, 0, (int)blockSize);
                output.Write(buffer, 0, (int)blockSize);
            }
            else
            {
                if (size > buffer.Length) throw new PsarcException("Damaged PSARC file (bad block size).");
                _stream.ReadExactly(buffer, 0, size);
                // Any valid zlib header (best compression 78 DA is the usual one; some tools write 78 9C / 78 01).
                if (size >= 2 && buffer[0] == 0x78 && ((buffer[0] << 8) | buffer[1]) % 31 == 0)
                {
                    long before = output.Length;
                    try
                    {
                        using var zs = new ZLibStream(new MemoryStream(buffer, 0, size), CompressionMode.Decompress);
                        // One block unpacks to at most one block size (a "zip bomb" would go on and on).
                        int total = 0, read;
                        while ((read = zs.Read(unpacked, 0, unpacked.Length)) > 0)
                        {
                            total += read;
                            if (total > blockSize) throw new PsarcException("Damaged PSARC file (block unpacks too large).");
                            output.Write(unpacked, 0, read);
                        }
                    }
                    catch (InvalidDataException)
                    {
                        // Uncompressed block that happens to start like a zlib header.
                        output.SetLength(before);
                        output.Write(buffer, 0, size);
                    }
                }
                else
                {
                    output.Write(buffer, 0, size);
                }
            }
            z++;
        }
        var result = output.ToArray();
        return result.Length > length ? result[..(int)length] : result;
    }

    public bool Contains(string name) => _byName.ContainsKey(name);

    public byte[] Read(string name) =>
        _byName.TryGetValue(name, out int i) ? Inflate(i) : throw new PsarcException($"Entry not found: {name}");

    public IEnumerable<string> Find(string prefix = "", string suffix = "") =>
        Names.Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(suffix, StringComparison.Ordinal));

    public void Dispose()
    {
        if (_owns) _stream.Dispose();
    }
}
