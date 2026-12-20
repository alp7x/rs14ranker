namespace RsDiff.Core;

/// <summary>
/// Format-independent arrangement model, flattened to the max difficulty of every phrase.
/// String index 0 is the lowest-pitched string. Rocksmith colours:
/// guitar 0..5 = Red, Yellow, Blue, Orange, Green, Purple; bass 0..3 = Red, Yellow, Blue, Orange.
/// </summary>
public static class Strings
{
    public static readonly string[] Colors = ["Red", "Yellow", "Blue", "Orange", "Green", "Purple"];

    public static string Name(int index) =>
        index >= 0 && index < Colors.Length ? Colors[index] : $"String{index}";
}

[Flags]
public enum Tech
{
    None = 0,
    HammerOn = 1 << 0,
    PullOff = 1 << 1,
    Slide = 1 << 2,            // pitched slide
    UnpitchedSlide = 1 << 3,
    Bend = 1 << 4,
    Vibrato = 1 << 5,
    Tremolo = 1 << 6,
    Harmonic = 1 << 7,
    PinchHarmonic = 1 << 8,
    PalmMute = 1 << 9,
    FretHandMute = 1 << 10,    // muted (dead) note
    Tap = 1 << 11,
    Slap = 1 << 12,
    Pop = 1 << 13,             // "pluck" in Rocksmith terms
    Accent = 1 << 14,
    LinkNext = 1 << 15,        // sustain continues into the next note (no re-pick)
    RightHand = 1 << 16,       // picking-hand tap
}

/// <summary>One string being played: a single note, or one string of a chord.</summary>
public sealed class Note
{
    public double Time;
    public int String;
    public int Fret;               // 0 = open
    public double Sustain;
    public Tech Tech;
    public int SlideTo = -1;
    public int SlideUnpitchTo = -1;
    public double Bend;            // max bend in half steps
    public bool PreBend;           // R76: bent before it is picked (the first bend point is at the note's start)
    public bool EndsBent;          // R76: still bent at its end (last bend point above 0), so the next note can keep the bend
    public int Finger = -1;        // 0 thumb, 1 index .. 4 pinky, -1 unknown
    public bool Ignore;
}

/// <summary>Everything struck at one moment: a single note or a chord.</summary>
public sealed class Event
{
    public double Time;
    public List<Note> Notes = [];
    public int ChordId = -1;       // index into Arrangement.Templates, -1 for single notes
    public Tech Tech;              // chord-level techniques
    public bool HighDensity;
    public bool Ignore;
    public bool IsChord => ChordId >= 0;
}

public sealed record ChordTemplate(string Name, int[] Frets, int[] Fingers, bool Arpeggio);

/// <summary>Fret-hand position (FHP). The index finger sits on <see cref="Fret"/>.</summary>
public sealed class Anchor
{
    public double Time;
    public double EndTime;
    public int Fret;
    public int Width = 4;
}

public sealed record HandShape(int ChordId, double Start, double End, bool Arpeggio);

public sealed record PhraseIteration(double Time, double EndTime, int PhraseId, string Name, int MaxDifficulty);

public sealed record Section(string Name, int Number, double Time, double EndTime);

public sealed class Arrangement
{
    public string Name = "";           // chart name: "Lead", "Rhythm", "Bass", "Combo" (RS1 songs; Combo can be either path)
    public string Path = "";           // "Lead" / "Rhythm" / "Bass"
    public bool Bonus;
    public bool Official;              // from an official (Ubisoft) package: its beat grid is trusted as is
    public bool Represent = true;
    public int StringCount = 6;
    public int[] Tuning = new int[6];  // semitone offsets from E standard
    public int Capo;
    public double CentOffset;
    public double SongLength;
    public List<Event> Events = [];
    public List<Anchor> Anchors = [];
    public List<(double Time, bool Downbeat)> Beats = [];   // the beat grid (ebeats): rhythm analysis
    public List<HandShape> HandShapes = [];
    public List<ChordTemplate> Templates = [];
    public List<PhraseIteration> PhraseIterations = [];
    public List<Section> Sections = [];
    public List<(double Time, string Tone)> ToneChanges = [];
    public string Source = "";         // "sng" or "xml"
    public double? RsDifficulty;       // Rocksmith's own SongDifficulty from the manifest
    public string PersistentId = "";   // manifest PersistentID: the key of this arrangement in the Rocksmith profile
    public int? RsNotes;               // manifest NotesHard: Rocksmith's note count at max difficulty (compare with streaks)
    public Dictionary<string, object?> Extra = [];
    /// <summary>A bass part charted on a guitar path (5/6-string basses don't fit RS's 4-string bass path, so charters
    /// use Rhythm, an octave lower): the path it was charted on, e.g. "Rhythm". Path is then "Bass".</summary>
    public string ChartedAs = "";

    public bool IsBass => Path == "Bass" || Name.StartsWith("bass", StringComparison.OrdinalIgnoreCase);

    /// <summary>Path as the game shows it (Lead / Rhythm / Bass), never the chart's internal name such as "Combo".</summary>
    public string GamePath => Path.Length > 0 ? Path : Name;

    public bool IsAltOrBonus => Bonus || !Represent;

    public string DisplayName => (Bonus ? $"Bonus {GamePath}" : !Represent ? $"Alt. {GamePath}" : GamePath)
        + (ChartedAs.Length > 0 && StringCount > 4 ? $" ({StringCount}-string)" : "");

    public IEnumerable<Note> AllNotes() => Events.SelectMany(e => e.Notes);
}

public sealed class Song
{
    public string Title = "";
    public string Artist = "";
    public string Album = "";
    public int Year;
    public double Tempo;
    public string Key = "";
    public string SourceFile = "";
    public bool Disabled => SourceFile.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase); // renamed so the game skips it
    public bool? Official;
    public string Author = "";          // CDLC author (from toolkit.version), empty if unknown
    public string PackageVersion = "";
    public string AlbumArt = "";       // manifest AlbumArt name, e.g. "album_threeanim" (psarc: gfxassets/album_art/<name>_256.dds)
    public string Toolkit = "";
    public List<Arrangement> Arrangements = [];
    public List<string> Warnings = [];
    public bool NotASong;               // archive without any song data (e.g. dependency_*.psarc asset packs)
}
