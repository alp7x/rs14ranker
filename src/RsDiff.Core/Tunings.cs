namespace RsDiff.Core;

/// <summary>Readable tuning names, like Rocksmith writes them (R50): "E Standard", "E♭ Drop D♭", "C Drop B♭",
/// "B Standard (7-string)" … Anything else is spelled out string by string ("BADGBE", "DADF♯AD").
/// <list type="bullet">
/// <item>♭ and ♯, never b and #.</item>
/// <item>A drop tuning's two notes are one letter apart (E♭ Drop D♭, C♯ Drop B, F♯ Drop E); where both spellings
/// would do, the ♭ one (tuning down). A standard tuning is spelled like its drop tuning (E♭ Standard, C♯ Standard).</item>
/// <item>Guitars tuned down to F1 or lower get octave numbers (F1 Standard, E1 Drop D1, D1 Drop C1 (7-string)), since F Standard etc. also
/// exist higher up; G Drop F does not (no guitar plays in G1 standard). Basses never get them.</item>
/// </list></summary>
public static class Tunings
{
    // By semitone above E: the name of a standard tuning's lowest string, and of a drop tuning's dropped string
    // (for the standard note at the same index plus two: Drop[i] is two semitones below Standard[i]).
    private static readonly string[] Notes = ["E", "F", "F♯", "G", "A♭", "A", "B♭", "B", "C", "C♯", "D", "E♭"];
    private static readonly string[] DropNotes = ["D", "E♭", "E", "F", "G♭", "G", "A♭", "A", "B♭", "B", "C", "D♭"];
    /// <summary>The highest standard tuning (semitones from E Standard) that is named with octave numbers: F1.</summary>
    private const int NumberedFrom = -11;
    private static readonly int[] GuitarBase = [0, 5, 10, 15, 19, 24]; // E A D G B E, semitones above low E
    private static readonly int[] BassBase = [0, 5, 10, 15];           // E A D G

    /// <summary>Name including the cent offset, like Rocksmith: the tuning stays as charted and the offset is shown as
    /// the A reference after a colon ("E Standard: A461" for +81 cents, R55: it read "F Standard: A435"). Only an
    /// offset of whole semitones (−100 cents on E Standard) is folded into the tuning (E♭ Standard). Whole octaves:
    /// a guitar an octave down is a real tuning (E1 Standard, R50); a bass ignores them (A220 is a charter's trick
    /// for low bass strings).</summary>
    public static string Name(int[] tuning, int strings, double centOffset, bool bass = false)
    {
        int octaves = (int)Math.Round(centOffset / 1200);
        double c = centOffset - octaves * 1200;   // −600 … 600 cents
        int semis = (bass ? 0 : 12 * octaves);
        int whole = (int)Math.Round(c / 100);
        if (Shown(c - whole * 100) == null) { semis += whole; c -= whole * 100; }   // whole semitones (within a hair)
        var name = Name(tuning.Select(v => v + semis).ToArray(), strings, bass);
        return Shown(c) is { } a ? $"{name}: {a}" : name;

        // The A reference for an offset, in whole Hz rounded down like Rocksmith; null when it shows as A440.
        static string? Shown(double cents)
        {
            if (Math.Abs(cents) < 2) return null;
            int hz = (int)Math.Floor(440 * Math.Pow(2, cents / 1200) + 1e-9);
            return hz == 440 ? null : $"A{hz}";
        }
    }

    /// <summary>A 5/6-string bass charted on a guitar path. Its strings are all a fourth apart (B E A D G C), so the
    /// two strings that are a major third apart on a guitar read one semitone higher; take that out and name it like
    /// a guitar tuning: B Standard, B Drop A … (octaves aren't shown, as usual).</summary>
    public static string BassName(int[] tuning, int strings, double centOffset)
    {
        var t = tuning.Take(strings).ToArray();
        for (int i = 4; i < t.Length; i++) t[i] -= 1;
        var name = Name(t, strings, centOffset, bass: true);
        // Not a standard/drop tuning: spell out the real notes (C E A D G C …) from the unadjusted offsets.
        return name.Contains("Standard") || name.Contains(" Drop ") ? name : Name(tuning, strings, centOffset, bass: true);
    }

    public static string Name(int[] tuning, int strings, bool bass = false)
    {
        var t = tuning.Take(strings).ToArray();
        if (t.Length == 0) return "";
        int x = t.Length > 1 ? t[1] : t[0];       // offset of the "standard" strings
        bool six = t.Length == 6;

        // Pattern of the strings above the lowest: all equal = 6-string family; the 2nd string (B) one semitone
        // higher = the lower six strings of a 7-string; the 2nd and 1st strings one higher = 8-string.
        // The 7/8-string patterns only count when the lowest string is low enough for such a guitar (C♯2 for a 7-string,
        // A♯1 for an 8-string): otherwise it is a six-string tuned that way and is spelled out (R54: Coldplay's
        // E A D G C F read "E Standard (8-string)").
        string? family = null;
        if (t.Skip(1).All(v => v == x)) family = "";
        else if (six && t[0] <= -3 && t[1] == x && t[2] == x && t[3] == x && t[4] == x + 1 && t[5] == x) family = " (7-string)";
        else if (six && t[0] <= -6 && t[1] == x && t[2] == x && t[3] == x && t[4] == x + 1 && t[5] == x + 1) family = " (8-string)";

        if (family != null)
        {
            // Octave numbers for a guitar whose lowest string is F1 or below; 7/8-string names count from the same
            // lowest string, so they get them too (R52: Utsu-P's 7-string D1 Drop C1 read "D Drop C").
            bool numbered = !bass && t.Length == 6 && x <= NumberedFrom;
            string std = Note(x) + (numbered ? Octave(x) : "");
            if (t[0] == x) return $"{std} Standard{family}";
            if (t[0] == x - 2) return $"{std} Drop {DropNotes[Index(x)]}{(numbered ? Octave(x - 2) : "")}{family}";
        }

        // The common open tunings of a six-string guitar, also tuned down (Open E♭), by name (R56).
        if (!bass && six && OpenName(t) is { } open) return open;

        // Spell it out: the note of each string, low to high (BADGBE, DADGAD, …).
        var bases = t.Length == 4 ? BassBase : GuitarBase;
        if (t.Length > bases.Length) return string.Join(" ", t.Select(v => v.ToString("+0;-0;0")));
        return string.Concat(t.Select((v, i) => Note(bases[i] + v)));
    }

    // Standard tunings are named after their lowest string; the 7/8-string ones after the lowest string of the
    // full instrument (B for a 7-string in B standard, whose lower six strings are B E A D G B).
    private static string Note(int semitonesAboveE) => Notes[Index(semitonesAboveE)];
    private static int Index(int semitonesAboveE) => ((semitonesAboveE % 12) + 12) % 12;
    // Octave of the lowest string, scientific pitch: the guitar's low E is E2 (MIDI 40).
    private static string Octave(int semitonesAboveE) => ((40 + semitonesAboveE) / 12 - 1).ToString();

    // ---- Open tunings (R56) ----

    /// <summary>Open tunings whose names mean the same on any six-string guitar: offsets from E Standard and the
    /// semitone of the chord's root above E. Tuned down or up a little they keep the shape and move the root
    /// (Open E two semitones down is exactly Open D). Names that mean different things to different players (Double
    /// Drop D) are left spelled out.</summary>
    private static readonly (int[] Offsets, int Root, string Suffix)[] OpenTunings =
    [
        ([0, 2, 2, 1, 0, 0], 0, ""),         // Open E   E B E G♯ B E
        ([0, 0, 2, 2, 2, 0], 5, ""),         // Open A   E A E A C♯ E
        ([-2, 0, 0, -1, -2, -2], 10, ""),    // Open D   D A D F♯ A D
        ([-2, -2, 0, 0, 0, -2], 3, ""),      // Open G   D G D G B D
        ([-4, -2, -2, 0, 1, 0], 8, ""),      // Open C   C G C G C E
        ([-2, 0, 0, -2, -2, -2], 10, " minor"),  // Open D minor   D A D F A D
        ([-2, -2, 0, 0, -1, -2], 3, " minor"),   // Open G minor   D G D G B♭ D
    ];

    private static string? OpenName(int[] t)
    {
        foreach (int shift in new[] { 0, -1, -2, -3, 1 })
            foreach (var (offsets, root, suffix) in OpenTunings)
                if (offsets.Select((o, i) => o + shift == t[i]).All(x => x))
                    return $"Open {Note(root + shift)}{suffix}";
        return null;
    }

    // ---- Sorting (R51, R56: grouped by root note) ----

    private static readonly System.Text.RegularExpressions.Regex NameParts = new(
        @"^(?<std>[A-G][♭♯]?)(?<oct>-?\d)? (?:Standard|Drop (?<drop>[A-G][♭♯]?)-?\d?)(?<family> \((?:7|8)-string\))?$");
    private static readonly System.Text.RegularExpressions.Regex OpenParts = new(@"^Open (?<root>[A-G][♭♯]?)(?<minor> minor)?$");
    private static readonly System.Text.RegularExpressions.Regex Suffixes = new(@"^(?<name>.*?)(?:: A(?<hz>\d+))?(?: \(capo (?<capo>\d+)\))?$");
    private static readonly System.Text.RegularExpressions.Regex SpelledNote = new(@"[A-G][♭♯]?");

    /// <summary>What a tuning name sorts by. Group: the root note in semitones from E Standard — a standard or drop
    /// tuning's standard note (E Drop D is in E), otherwise the lowest string (Open A = E A E A C♯ E is in E, DADGAD in
    /// D). Kind: standard, drop, then anything else. Pitch: the average offset of the strings plus the A reference
    /// (A445 a little higher than A440).</summary>
    private readonly record struct SortInfo(double Group, int Kind, double Pitch, int Capo)
    {
        public static readonly SortInfo Unknown = new(double.NaN, 9, double.NaN, 0);
    }

    /// <summary>The average pitch of a tuning by its name (NaN if it can't be read).</summary>
    public static double SortKey(string name) => Parse(name).Pitch;

    private static SortInfo Parse(string name)
    {
        var m = Suffixes.Match(name.Trim());
        string core = m.Groups["name"].Value;
        int capo = m.Groups["capo"].Success ? int.Parse(m.Groups["capo"].Value) : 0;
        double cents = m.Groups["hz"].Success ? 1200 * Math.Log2(int.Parse(m.Groups["hz"].Value) / 440.0) / 100 : 0;
        var n = NameParts.Match(core);
        if (n.Success)
        {
            int pc = Array.IndexOf(Notes, n.Groups["std"].Value);
            if (pc < 0) return SortInfo.Unknown with { Capo = capo };
            // Without an octave number: F Standard and up are above E (F, rarely F♯), the rest below (E♭ … F♯).
            int x = n.Groups["oct"].Success ? 12 * (int.Parse(n.Groups["oct"].Value) + 1) + (pc + 4) % 12 - 40   // MIDI note − E2
                : pc <= 1 ? pc : pc - 12;
            bool drop = n.Groups["drop"].Success;
            return new SortInfo(x, drop ? 1 : 0, x - (drop ? 2.0 / 6 : 0) + cents, capo);
        }
        int[]? strings = null;
        var o = OpenParts.Match(core);
        if (o.Success && Array.IndexOf(Notes, o.Groups["root"].Value) is var rootPc and >= 0)
        {
            string suffix = o.Groups["minor"].Success ? " minor" : "";
            // The shape needing the smallest shift ("Open C" is C G C G C E, though Open D two down is also an open C).
            var best = OpenTunings.Where(x => x.Suffix == suffix)
                .Select(x => (x.Offsets, Shift: ((rootPc - x.Root) % 12 + 18) % 12 - 6))   // −6 … +5
                .Where(x => x.Shift is >= -3 and <= 1).OrderBy(x => Math.Abs(x.Shift)).FirstOrDefault();
            if (best.Offsets != null) strings = best.Offsets.Select(v => v + best.Shift).ToArray();
        }
        // Spelled out: each string's note, nearest to the standard tuning's note on that string.
        var notes = SpelledNote.Matches(core).Select(x => Array.IndexOf(Notes, x.Value)).ToList();
        if (strings is null && notes.Count is 4 or 6 && string.Concat(SpelledNote.Matches(core).Select(x => x.Value)) == core && notes.All(i => i >= 0))
        {
            var bases = notes.Count == 4 ? BassBase : GuitarBase;
            // −9 … +2: strings are tuned down far more often than up (an A on the low E string is A1, not A2).
            strings = notes.Select((pc, i) => ((pc - bases[i]) % 12 + 21) % 12 - 9).ToArray();
        }
        // A bass's offsets written out ("+1 -2 0 0 0").
        var parts = core.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (strings is null && parts.Length > 0 && parts.All(p => int.TryParse(p, out _)))
            strings = parts.Select(int.Parse).ToArray();
        return strings is null ? SortInfo.Unknown with { Capo = capo }
            : new SortInfo(strings[0], 2, strings.Average() + cents, capo);
    }

    /// <summary>The table's order (first click): root notes from high to low (F, E, E♭, D …); in each, standard
    /// tunings, then drop, then the others, each from high to low pitch; a capo after the same tuning without one;
    /// names it can't read last; then by name.</summary>
    public static int Compare(string a, string b)
    {
        var x = Parse(a);
        var y = Parse(b);
        if (double.IsNaN(x.Group) != double.IsNaN(y.Group)) return double.IsNaN(x.Group) ? 1 : -1;
        int c = double.IsNaN(x.Group) ? 0 : y.Group.CompareTo(x.Group);
        if (c == 0) c = x.Kind.CompareTo(y.Kind);
        if (c == 0 && !double.IsNaN(x.Pitch)) c = y.Pitch.CompareTo(x.Pitch);
        if (c == 0) c = x.Capo.CompareTo(y.Capo);
        return c != 0 ? c : string.Compare(a, b, StringComparison.Ordinal);
    }

    private static readonly System.Text.RegularExpressions.Regex OldStandardOrDrop =
        new(@"^([A-G][b#]?) (Standard|Drop ([A-G][b#]?))(?=$| |:)");
    private static readonly System.Text.RegularExpressions.Regex OldAccidental = new(@"(?<=[A-G])(b|#)");
    private static readonly System.Text.RegularExpressions.Regex OldSpelled = new(@"^(?:[A-G][b#]?){4,8}(?=$|[ :])");

    /// <summary>A name saved by an older version (Eb Drop C#, DADF#AD) in today's spelling (E♭ Drop D♭, DADF♯AD), for
    /// charts whose file is gone and can't be named again. Octave numbers can't be known from the old name.</summary>
    public static string Respell(string old)
    {
        if (old.Length == 0 || old.Contains('♭') || old.Contains('♯')) return old;
        var m = OldStandardOrDrop.Match(old);
        if (m.Success)
        {
            int i = Array.IndexOf(Notes, m.Groups[1].Value.Replace("b", "♭").Replace("#", "♯"));
            if (i < 0) i = Array.IndexOf(["E", "F", "Gb", "G", "G#", "A", "A#", "B", "C", "Db", "D", "D#"], m.Groups[1].Value);
            if (i >= 0)
                return (m.Groups[3].Success ? $"{Notes[i]} Drop {DropNotes[i]}" : $"{Notes[i]} Standard") + old[m.Length..];
        }
        // Spelled-out tunings (maybe followed by ": A443" or " (capo 2)"): only a b or # right after a note letter is an accidental.
        var spelled = OldSpelled.Match(old);
        return spelled.Success ? OldAccidental.Replace(spelled.Value, a => a.Value == "b" ? "♭" : "♯") + old[spelled.Length..] : old;
    }
}
