using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace RsDiff.Core.Formats;

public sealed class SngException(string message) : Exception(message);

/// <summary>
/// Reader for Rocksmith 2014 SNG files (compiled arrangements inside PSARCs).
/// Format reference: Rocksmith2014.NET (MIT, iminashi).
/// Packed SNG: u32 magic 0x4A, u32 flags, IV[16], AES-256-CTR payload = u32 plain length + zlib stream.
/// Plain data is little endian on both PC and Mac.
/// </summary>
public static class Sng
{
    private static readonly byte[] KeyPc = Convert.FromHexString(
        "CB648DF3D12A16BF71701414E69619EC171CCA5D2A142E3E59DE7ADDA18A3A30");
    private static readonly byte[] KeyMac = Convert.FromHexString(
        "9821330E34B91F70D0A48CBD6259931269 70CEA09192C0E6CDA676CC9838289D".Replace(" ", ""));

    // NoteMask bits (Rocksmith2014.SNG/Types/Masks.fs)
    private const uint MChord = 0x2, MFretHandMute = 0x8, MTremolo = 0x10, MHarmonic = 0x20,
        MPalmMute = 0x40, MSlap = 0x80, MPluck = 0x100, MHammerOn = 0x200, MPullOff = 0x400,
        MSlide = 0x800, MBend = 0x1000, MTap = 0x4000, MPinch = 0x8000, MVibrato = 0x10000,
        MMute = 0x20000, MIgnore = 0x40000, MRightHand = 0x100000, MHighDensity = 0x200000,
        MUnpitchedSlide = 0x400000, MAccent = 0x4000000, MParent = 0x8000000;

    private static readonly (uint Bit, Tech Flag)[] MaskToTech =
    [
        (MTremolo, Tech.Tremolo), (MHarmonic, Tech.Harmonic), (MPalmMute, Tech.PalmMute),
        (MSlap, Tech.Slap), (MPluck, Tech.Pop), (MHammerOn, Tech.HammerOn), (MPullOff, Tech.PullOff),
        (MSlide, Tech.Slide), (MBend, Tech.Bend), (MTap, Tech.Tap), (MPinch, Tech.PinchHarmonic),
        (MVibrato, Tech.Vibrato), (MMute, Tech.FretHandMute), (MUnpitchedSlide, Tech.UnpitchedSlide),
        (MAccent, Tech.Accent), (MParent, Tech.LinkNext), (MRightHand, Tech.RightHand),
        (MFretHandMute, Tech.FretHandMute),
    ];

    private static Tech ToTech(uint mask)
    {
        var t = Tech.None;
        foreach (var (bit, flag) in MaskToTech)
            if ((mask & bit) != 0) t |= flag;
        return t;
    }

    private const int MaxUnpacked = 64 * 1024 * 1024;

    /// <summary>Decrypts and decompresses a packed SNG.</summary>
    public static byte[] Unpack(byte[] data, bool mac = false)
    {
        if (data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 0x4A)
            throw new SngException("Not a packed SNG file.");
        var plain = AesCtr(data.AsSpan(24), mac ? KeyMac : KeyPc, data.AsSpan(8, 16));
        if (plain.Length < 4) throw new SngException("Damaged SNG file (too short).");
        using var zs = new ZLibStream(new MemoryStream(plain, 4, plain.Length - 4), CompressionMode.Decompress);
        var output = new MemoryStream();
        var buffer = new byte[81920];
        try
        {
            int read;
            while ((read = zs.Read(buffer)) > 0)
            {
                // Real arrangements unpack to a few MB; a "zip bomb" must not fill the memory.
                if (output.Length + read > MaxUnpacked) throw new SngException("Damaged SNG file (too large when unpacked).");
                output.Write(buffer, 0, read);
            }
        }
        catch (InvalidDataException) when (output.Length > 0) { /* trailing signature bytes */ }
        return output.ToArray();
    }

    private static byte[] AesCtr(ReadOnlySpan<byte> input, byte[] key, ReadOnlySpan<byte> iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        int blocks = (input.Length + 15) / 16;
        var counters = new byte[blocks * 16];
        var ctr = iv.ToArray();
        for (int b = 0; b < blocks; b++)
        {
            ctr.CopyTo(counters, b * 16);
            for (int i = 15; i >= 0; i--)
                if (++ctr[i] != 0) break;
        }
        var stream = aes.EncryptEcb(counters, PaddingMode.None);
        var output = new byte[input.Length];
        for (int i = 0; i < input.Length; i++) output[i] = (byte)(input[i] ^ stream[i]);
        return output;
    }

    // --- Parsed structures -------------------------------------------------------

    private sealed record SPhrase(string Name, int MaxDifficulty);
    private sealed record SChord(uint Mask, int[] Frets, int[] Fingers, string Name);
    private sealed record SChordNotes(uint[] Masks, double[] Bends, int[] SlideTo, int[] SlideUnpitchTo, int[] Vibrato);
    private sealed record SPhraseIter(int PhraseId, double Start, double End);
    private sealed record SAnchor(double Start, double End, int Fret, int Width, int Piid);
    private sealed record SFingerprint(int ChordId, double Start, double End);

    private sealed class SNote
    {
        public uint Mask;
        public double Time, Sustain, Bend;
        public int String, Fret, ChordId, ChordNotesId, Piid, SlideTo, SlideUnpitchTo, Finger, Vibrato;
        public bool PreBend, EndsBent;
    }

    private sealed record SLevel(int Difficulty, List<SAnchor> Anchors, List<SFingerprint> HandShapes,
        List<SFingerprint> Arpeggios, List<SNote> Notes);

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _d = data;
        private int _p = 0;

        public sbyte I8() => (sbyte)_d[_p++];
        public short I16() { var v = BinaryPrimitives.ReadInt16LittleEndian(_d[_p..]); _p += 2; return v; }
        public int I32() { var v = BinaryPrimitives.ReadInt32LittleEndian(_d[_p..]); _p += 4; return v; }
        public uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(_d[_p..]); _p += 4; return v; }
        public float F32() { var v = BinaryPrimitives.ReadSingleLittleEndian(_d[_p..]); _p += 4; return v; }
        public double F64() { var v = BinaryPrimitives.ReadDoubleLittleEndian(_d[_p..]); _p += 8; return v; }
        public void Skip(int n) => _p += n;
        public int SkipArray(int elementSize) { int n = Count(elementSize); _p += n * elementSize; return n; }

        /// <summary>A count of items that follow: never negative, and no more than the bytes left could hold (a damaged
        /// file must not make us allocate gigabytes or move backwards).</summary>
        public int Count(int minItemBytes = 1)
        {
            int n = I32();
            if (n < 0 || (long)n * Math.Max(1, minItemBytes) > _d.Length - _p)
                throw new SngException("Damaged SNG file (impossible item count).");
            return n;
        }

        public string Str(int n)
        {
            var raw = _d.Slice(_p, n);
            _p += n;
            int z = raw.IndexOf((byte)0);
            return Encoding.UTF8.GetString(z >= 0 ? raw[..z] : raw);
        }
    }

    /// <summary>Parses a plain (unpacked) SNG into an arrangement flattened to max difficulty.</summary>
    public static Arrangement Parse(ReadOnlySpan<byte> plain, string name = "")
    {
        var r = new Reader(plain);

        // Beats: time, measure (first beat of a bar: its number, else -1), beat, phrase iteration, mask.
        int beatCount = r.Count();
        var beats = new List<(double, bool)>(beatCount);
        for (int i = 0; i < beatCount; i++)
        {
            double bt = r.F32();
            short measure = (short)(r.I32() & 0xFFFF);
            r.Skip(8);
            beats.Add((bt, measure >= 0));
        }

        int n = r.Count();
        var phrases = new List<SPhrase>(n);
        for (int i = 0; i < n; i++)
        {
            r.Skip(4); // solo, disparity, ignore, padding
            int maxDiff = r.I32();
            r.Skip(4); // iteration count
            phrases.Add(new SPhrase(r.Str(32), maxDiff));
        }

        n = r.Count();
        var chords = new List<SChord>(n);
        for (int i = 0; i < n; i++)
        {
            uint mask = r.U32();
            var frets = new int[6];
            var fingers = new int[6];
            for (int s = 0; s < 6; s++) frets[s] = r.I8();
            for (int s = 0; s < 6; s++) fingers[s] = r.I8();
            r.Skip(24);
            chords.Add(new SChord(mask, frets, fingers, r.Str(32)));
        }

        n = r.Count();
        var chordNotes = new List<SChordNotes>(n);
        for (int i = 0; i < n; i++)
        {
            var masks = new uint[6];
            var bends = new double[6];
            var slideTo = new int[6];
            var slideUnp = new int[6];
            var vib = new int[6];
            for (int s = 0; s < 6; s++) masks[s] = r.U32();
            for (int s = 0; s < 6; s++)
            {
                double best = 0;
                for (int b = 0; b < 32; b++)
                {
                    r.Skip(4);
                    best = Math.Max(best, r.F32());
                    r.Skip(4);
                }
                r.Skip(4); // used count
                bends[s] = best;
            }
            for (int s = 0; s < 6; s++) slideTo[s] = r.I8();
            for (int s = 0; s < 6; s++) slideUnp[s] = r.I8();
            for (int s = 0; s < 6; s++) vib[s] = r.I16();
            chordNotes.Add(new SChordNotes(masks, bends, slideTo, slideUnp, vib));
        }

        int vocals = r.SkipArray(60);
        if (vocals > 0)
        {
            r.SkipArray(32);   // symbols headers
            r.SkipArray(144);  // symbols textures
            r.SkipArray(44);   // symbol definitions
        }

        n = r.Count();
        var pis = new List<SPhraseIter>(n);
        for (int i = 0; i < n; i++)
        {
            int pid = r.I32();
            double start = r.F32(), end = r.F32();
            r.Skip(12);
            pis.Add(new SPhraseIter(pid, start, end));
        }

        r.SkipArray(16); // phrase extra info
        n = r.Count();     // new linked difficulties
        for (int i = 0; i < n; i++) { r.Skip(4); r.SkipArray(4); }
        r.SkipArray(260); // actions
        r.SkipArray(260); // events

        n = r.Count();
        var tones = new List<(double, string)>(n);
        for (int i = 0; i < n; i++) { double t = r.F32(); tones.Add((t, r.I32().ToString())); }

        r.SkipArray(8); // DNAs

        n = r.Count();
        var sections = new List<Section>(n);
        for (int i = 0; i < n; i++)
        {
            string sname = r.Str(32);
            int num = r.I32();
            double start = r.F32(), end = r.F32();
            r.Skip(8 + 36);
            sections.Add(new Section(sname, num, start, end));
        }

        n = r.Count();
        var levels = new List<SLevel>(n);
        for (int i = 0; i < n; i++)
        {
            int diff = r.I32();

            int c = r.Count();
            var anchors = new List<SAnchor>(c);
            for (int k = 0; k < c; k++)
            {
                double start = r.F32(), end = r.F32();
                r.Skip(8);
                int fret = r.I8();
                r.Skip(3);
                int width = r.I32(), piid = r.I32();
                anchors.Add(new SAnchor(start, end, fret, width, piid));
            }

            r.SkipArray(12); // anchor extensions

            var hs = ReadFingerprints(ref r);
            var arps = ReadFingerprints(ref r);

            c = r.Count();
            var notes = new List<SNote>(c);
            for (int k = 0; k < c; k++)
            {
                var sn = new SNote { Mask = r.U32() };
                r.Skip(8); // flags, hash
                sn.Time = r.F32();
                sn.String = r.I8();
                sn.Fret = r.I8();
                r.Skip(2); // anchor fret / width (per-note copy of the FHP)
                sn.ChordId = r.I32();
                sn.ChordNotesId = r.I32();
                r.Skip(4); // phrase id
                sn.Piid = r.I32();
                r.Skip(4 + 2 + 2 + 2); // fingerprint ids, next/prev/parent
                sn.SlideTo = r.I8();
                sn.SlideUnpitchTo = r.I8();
                sn.Finger = r.I8();
                r.Skip(4); // tap, pick direction, slap, pluck
                sn.Vibrato = r.I16();
                sn.Sustain = r.F32();
                sn.Bend = r.F32();
                int bn = r.Count(12); // bend points: time, step, unused
                for (int b = 0; b < bn; b++)
                {
                    float bt = r.F32(), bs = r.F32();
                    r.Skip(4);
                    if (b == 0) sn.PreBend = bs > 0 && bt - sn.Time <= 0.02;
                    if (b == bn - 1) sn.EndsBent = bs > 0;
                }
                notes.Add(sn);
            }

            r.SkipArray(4);
            r.SkipArray(4);
            r.SkipArray(4);
            levels.Add(new SLevel(diff, anchors, hs, arps, notes));
        }

        // Metadata
        r.Skip(8 * 4 + 4); // scores, first beat length
        r.Skip(4);         // start time
        int capo = r.I8();
        r.Skip(32);        // last conversion date
        r.Skip(2);         // part
        double songLength = r.F32();
        n = r.Count();
        var tuning = new int[Math.Max(6, n)];
        for (int i = 0; i < n; i++) tuning[i] = r.I16();

        var built = Build(name, phrases, chords, chordNotes, pis, tones, sections, levels, capo, songLength, tuning);
        built.Beats = beats;
        return built;
    }

    private static List<SFingerprint> ReadFingerprints(ref Reader r)
    {
        int c = r.Count();
        var list = new List<SFingerprint>(c);
        for (int k = 0; k < c; k++)
        {
            int cid = r.I32();
            double s = r.F32(), e = r.F32();
            r.Skip(8);
            list.Add(new SFingerprint(cid, s, e));
        }
        return list;
    }

    private static Arrangement Build(string name, List<SPhrase> phrases, List<SChord> chords,
        List<SChordNotes> chordNotes, List<SPhraseIter> pis, List<(double, string)> tones,
        List<Section> sections, List<SLevel> levels, int capo, double songLength, int[] tuning)
    {
        var arr = new Arrangement
        {
            Name = name, Source = "sng", Capo = Math.Max(0, capo), SongLength = songLength,
            Tuning = tuning, Sections = sections, ToneChanges = tones,
        };
        foreach (var c in chords)
            arr.Templates.Add(new ChordTemplate(c.Name, c.Frets, c.Fingers, (c.Mask & 1) != 0));

        var byDiff = new SortedDictionary<int, SLevel>();
        foreach (var lv in levels) byDiff.TryAdd(lv.Difficulty, lv);

        SLevel LevelFor(int md)
        {
            if (byDiff.TryGetValue(md, out var lv)) return lv;
            var lower = byDiff.Keys.Where(d => d <= md).ToList();
            return byDiff[lower.Count > 0 ? lower[^1] : byDiff.Keys.First()];
        }

        for (int i = 0; i < pis.Count; i++)
        {
            var pi = pis[i];
            var ph = pi.PhraseId >= 0 && pi.PhraseId < phrases.Count ? phrases[pi.PhraseId] : new SPhrase("", 0);
            arr.PhraseIterations.Add(new PhraseIteration(pi.Start, pi.End, pi.PhraseId, ph.Name, ph.MaxDifficulty));
            if (byDiff.Count == 0) continue;

            var lv = LevelFor(ph.MaxDifficulty);
            foreach (var sn in lv.Notes)
                if (sn.Piid == i) arr.Events.Add(ToEvent(sn, chordNotes, arr.Templates));
            foreach (var a in lv.Anchors)
                if (a.Piid == i) arr.Anchors.Add(new Anchor { Time = a.Start, EndTime = a.End, Fret = a.Fret, Width = a.Width });
            foreach (var (group, arp) in new[] { (lv.HandShapes, false), (lv.Arpeggios, true) })
                foreach (var f in group)
                    if (f.Start >= pi.Start && f.Start < pi.End)
                        arr.HandShapes.Add(new HandShape(f.ChordId, f.Start, f.End, arp));
        }

        arr.Events = arr.Events.OrderBy(e => e.Time).ToList();
        arr.Anchors = arr.Anchors.OrderBy(a => a.Time).ToList();
        arr.HandShapes = arr.HandShapes.OrderBy(h => h.Start).ToList();
        return arr;
    }

    private static Event ToEvent(SNote n, List<SChordNotes> chordNotes, List<ChordTemplate> templates)
    {
        bool ignore = (n.Mask & MIgnore) != 0;
        if ((n.Mask & MChord) != 0 && n.ChordId >= 0 && n.ChordId < templates.Count)
        {
            var tpl = templates[n.ChordId];
            var cn = n.ChordNotesId >= 0 && n.ChordNotesId < chordNotes.Count ? chordNotes[n.ChordNotesId] : null;
            var chordTech = ToTech(n.Mask & (MPalmMute | MFretHandMute | MAccent | MParent));
            var ev = new Event { Time = n.Time, ChordId = n.ChordId, Tech = chordTech,
                HighDensity = (n.Mask & MHighDensity) != 0, Ignore = ignore };
            for (int s = 0; s < 6; s++)
            {
                if (tpl.Frets[s] < 0) continue;
                var note = new Note { Time = n.Time, String = s, Fret = tpl.Frets[s], Sustain = n.Sustain,
                    Tech = chordTech, Finger = tpl.Fingers[s], Ignore = ignore };
                if (cn != null)
                {
                    note.Tech |= ToTech(cn.Masks[s]);
                    note.SlideTo = cn.SlideTo[s];
                    note.SlideUnpitchTo = cn.SlideUnpitchTo[s];
                    note.Bend = cn.Bends[s];
                    if (cn.Vibrato[s] > 0) note.Tech |= Tech.Vibrato;
                }
                ev.Notes.Add(note);
            }
            return ev;
        }

        var single = new Note
        {
            Time = n.Time, String = n.String, Fret = n.Fret, Sustain = n.Sustain, Tech = ToTech(n.Mask),
            SlideTo = n.SlideTo, SlideUnpitchTo = n.SlideUnpitchTo, Bend = n.Bend, Finger = n.Finger, Ignore = ignore,
            PreBend = n.PreBend, EndsBent = n.EndsBent,
        };
        if (n.Vibrato > 0) single.Tech |= Tech.Vibrato;
        return new Event { Time = n.Time, Notes = [single], Ignore = ignore };
    }

    public static Arrangement ReadPacked(byte[] data, bool mac = false, string name = "") =>
        Parse(Unpack(data, mac), name);
}
