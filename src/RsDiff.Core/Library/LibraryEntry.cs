using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RsDiff.Core.Analysis;
using RsDiff.Core.Export;

namespace RsDiff.Core.Library;

/// <summary>Everything the table and the exports need for one arrangement, saved between runs so the library
/// doesn't have to be analysed again. Charts whose file is gone stay as "Deleted" so their EXP isn't lost.</summary>
public sealed class LibraryEntry
{
    public string File { get; set; } = "";       // full path of the song file
    public long FileSize { get; set; }
    public long FileTicks { get; set; }          // last write time (UTC ticks)
    public int Index { get; set; }               // arrangement number within the file (for re-analysis)
    public string Model { get; set; } = "";      // ModelVersion of the analysis
    public DateTime LastSeen { get; set; }

    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Album { get; set; } = "";
    public int Year { get; set; }
    public bool? Official { get; set; }
    public string Author { get; set; } = "";
    public string Version { get; set; } = "";
    public string Path { get; set; } = "";       // display path: Lead / Alt. Rhythm / Bonus Bass …
    public string PathKind { get; set; } = "";   // Lead / Rhythm / Bass
    public bool AltOrBonus { get; set; }
    public string Tuning { get; set; } = "";
    public double Length { get; set; }
    public double? RsDifficulty { get; set; }
    public string PersistentId { get; set; } = "";
    public string SongKey { get; set; } = "";    // manifest SongKey: how the profile's favourites name the song
    public int? RsNotes { get; set; }
    /// <summary>The chart's content id (ChartId): the same for note-for-note identical arrangements, whatever the file
    /// or PersistentID. Empty for entries analysed before v0.39 whose file is gone.</summary>
    public string ContentId { get; set; } = "";

    public double Difficulty { get; set; }
    public double FcExp { get; set; }
    public int Notes { get; set; }
    public int Ignored { get; set; }
    public double Picking { get; set; }
    public double Fretting { get; set; }
    public double Shifting { get; set; }
    public double Chords { get; set; }
    public double Technique { get; set; }

    /// <summary>The chart is gone although its file is there: the file was overwritten with an update that has other
    /// charts (R81). Kept like a deleted chart, for its EXP.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Replaced { get; set; }

    [JsonIgnore] public bool Deleted { get; set; } // file no longer on disk, or Replaced (set when the library is loaded)
    /// <summary>1 for the first arrangement with this path in its file, 2 for the second … (two "Alt. Lead" in one CDLC are
    /// two charts, R81). Set by <see cref="NumberPaths"/>.</summary>
    [JsonIgnore] public int PathNumber { get; set; } = 1;
    [JsonIgnore] public bool Disabled => File.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string FileName => System.IO.Path.GetFileName(File);
    /// <summary>Where the chart comes from: Disc (songs.psarc), RS1 (the Rocksmith 1 import packs), DLC (official) or CDLC.</summary>
    [JsonIgnore] public string Source => SourceOf(File, Official);

    /// <summary>The display path with another kind: "Bonus Rhythm" as Bass → "Bonus Bass" (a "(6-string)" note goes,
    /// it belonged to the detected kind).</summary>
    public static string PathWithKind(string path, string kind, string newKind)
    {
        string prefix = path.StartsWith("Bonus ") ? "Bonus " : path.StartsWith("Alt. ") ? "Alt. " : "";
        return prefix + newKind;
    }

    /// <summary>Numbers the arrangements that share a path within one file, in the file's order. Charts read from
    /// an earlier state of the file (Replaced) are numbered on their own.</summary>
    public static void NumberPaths(IEnumerable<LibraryEntry> entries)
    {
        foreach (var g in entries.Distinct().GroupBy(e => (File: e.File.ToUpperInvariant(), e.FileTicks, e.FileSize, e.Path)))
        {
            int n = 0;
            foreach (var e in g.OrderBy(e => e.Index)) e.PathNumber = ++n;
        }
    }

    public static string SourceOf(string file, bool? official)
    {
        var name = System.IO.Path.GetFileName(file).ToLowerInvariant();
        if (name.StartsWith("songs.psarc") || name.StartsWith("songs_")) return "Disc";
        if (name.StartsWith("rs1compatibility")) return "RS1";
        return official == true ? "DLC" : "CDLC";
    }
    [JsonIgnore] public string FileStatus => Deleted ? "Deleted" : Disabled ? "Disabled" : "";

    public double Skill(Skill s) => s switch
    {
        Analysis.Skill.Picking => Picking,
        Analysis.Skill.Fretting => Fretting,
        Analysis.Skill.Shifting => Shifting,
        Analysis.Skill.Chords => Chords,
        _ => Technique,
    };

    public static LibraryEntry From(ResultRow r, int index, string model, FileInfo? fi = null)
    {
        var a = r.Arr;
        var res = r.Result;
        fi ??= new FileInfo(r.Song.SourceFile);
        return new LibraryEntry
        {
            File = fi.FullName, FileSize = fi.Exists ? fi.Length : 0, FileTicks = fi.Exists ? fi.LastWriteTimeUtc.Ticks : 0,
            Index = index, Model = model, LastSeen = DateTime.UtcNow,
            Artist = r.Artist, Title = r.Title, Album = r.Song.Album, Year = r.Song.Year, Official = r.Song.Official,
            Author = r.Author, Version = r.Version, Path = r.Path, PathKind = a.GamePath, AltOrBonus = a.IsAltOrBonus,
            Tuning = r.Tuning, Length = r.Length, RsDifficulty = a.RsDifficulty, PersistentId = a.PersistentId.ToUpperInvariant(), SongKey = r.Song.Key,
            RsNotes = a.RsNotes, ContentId = ChartId.Of(a),
            Difficulty = res.Difficulty, FcExp = res.FcExp, Notes = res.CountedNotes, Ignored = res.IgnoredEvents,
            Picking = res.SkillValue(Analysis.Skill.Picking), Fretting = res.SkillValue(Analysis.Skill.Fretting),
            Shifting = res.SkillValue(Analysis.Skill.Shifting), Chords = res.SkillValue(Analysis.Skill.Chords),
            Technique = res.SkillValue(Analysis.Skill.Technique),
        };
    }

    /// <summary>Identifies the difficulty model: changes whenever a weight or the analyzer version changes, so
    /// cached results from an older model are re-analysed.</summary>
    /// <param name="legacy">The way up to v0.46 (R52): it also took the static Weights.Default, whose text (a record's
    /// ToString) is written in the PC's number format, so the value depended on Windows' language settings. Only for
    /// recognising results saved that way.</param>
    public static string ModelVersion(Weights? w = null, string? analyzerVersion = null, bool legacy = false)
    {
        var sb = new StringBuilder(analyzerVersion ?? Analyzer.Version);
        var weights = w ?? Weights.Default;
        var flags = legacy ? System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
            : System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance;
        // Level thresholds are applied when progress is shown, not stored per chart: changing them needs no re-analysis.
        foreach (var prop in typeof(Weights).GetProperties(flags).Where(p => !p.Name.StartsWith("Level100", StringComparison.Ordinal))
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            sb.Append('|').Append(prop.Name).Append('=');
            object? v = prop.GetValue(weights);
            if (v is Array arr)
                foreach (var x in arr) sb.Append(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture)).Append(',');
            else sb.Append(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture));
        }
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash, 0, 6);
    }
}

/// <summary>The saved library (%LOCALAPPDATA%\RS14Ranker\library.json) and the folders/files the user added.</summary>
public sealed class LibraryStore
{
    public List<string> Roots { get; set; } = [];          // folders and files the user added; rescanned on start
    public List<LibraryEntry> Entries { get; set; } = [];
    /// <summary>Every PersistentID an identical chart was ever seen under: content id → PersistentIDs. A new version of
    /// a CDLC gets new PersistentIDs; through this the profile's scores of the old ones are found for arrangements
    /// that didn't change, even after the old file's entry is gone.</summary>
    public Dictionary<string, List<string>> Aliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Remembers the PersistentIDs of these entries under their content ids.</summary>
    public void Remember(IEnumerable<LibraryEntry> entries)
    {
        foreach (var e in entries)
        {
            if (e.ContentId.Length == 0 || e.PersistentId.Length == 0) continue;
            if (!Aliases.TryGetValue(e.ContentId, out var ids)) Aliases[e.ContentId] = ids = [];
            if (!ids.Contains(e.PersistentId, StringComparer.OrdinalIgnoreCase)) ids.Add(e.PersistentId);
        }
    }

    /// <summary>Set when the saved library couldn't be read (R81): for the app to tell the player.</summary>
    [JsonIgnore] public string? LoadProblem { get; private set; }

    // NaN/Infinity (a damaged song file) are written as text instead of making every save fail (R66).
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RS14Ranker", "library.json");

    private static readonly System.Text.RegularExpressions.Regex OldAReference = new(@" \(A(\d{3})\)");

    public static LibraryStore Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (System.IO.File.Exists(path))
            {
                var store = JsonSerializer.Deserialize<LibraryStore>(ReadShared(path), Options) ?? new();
                // A damaged file with "null" lists: keep what is there instead of losing the folders and carried scores.
                store.Roots ??= [];
                store.Entries ??= [];
                store.Entries.RemoveAll(e => e is null);
                foreach (var e in store.Entries) e.Tuning ??= "";
                // v0.26: the A reference is written "E Standard: A443" (was "E Standard (A443)"); renamed in place
                // so the library isn't analysed again just for this.
                // v0.45: ♭/♯ and one-letter drop names (charts still on disk are named again by the re-analysis,
                // which also adds octave numbers; this is for those whose file is gone).
                foreach (var e in store.Entries)
                    e.Tuning = Tunings.Respell(OldAReference.Replace(e.Tuning, ": A$1"));
                // Analyzer 0.32–0.34 only changed tuning names, each of a few kinds: results of 0.31–0.33 stay valid
                // unless their name is of a kind changed since, so only those charts are analysed again.
                // 0.32: 7/8-string names; 0.33: names with an A reference; 0.34: spelled-out names (open tunings).
                // (0.31 results carry the old, language-dependent model value: see ModelVersion.)
                static bool Family(LibraryEntry e) => e.Tuning.Contains("-string)");
                static bool WithA(LibraryEntry e) => e.Tuning.Contains(": A");
                static bool Spelled(LibraryEntry e) => !e.Tuning.Contains(" Standard") && !e.Tuning.Contains(" Drop ");
                string now = LibraryEntry.ModelVersion();
                var since = new (string Model, Func<LibraryEntry, bool> Changed)[]
                {
                    (LibraryEntry.ModelVersion(analyzerVersion: "0.31", legacy: true), e => Family(e) || WithA(e) || Spelled(e)),
                    (LibraryEntry.ModelVersion(analyzerVersion: "0.32"), e => WithA(e) || Spelled(e)),
                    (LibraryEntry.ModelVersion(analyzerVersion: "0.33"), Spelled),
                };
                foreach (var e in store.Entries)
                    foreach (var (model, changed) in since)
                        if (e.Model == model && !changed(e)) e.Model = now;
                // v0.48: the developer test charts in songs.psarc aren't listed any more.
                store.Entries.RemoveAll(e => SongLoader.IsTestSong(e.Official, e.SongKey, e.Title));
                store.Aliases = new Dictionary<string, List<string>>(store.Aliases ?? [], StringComparer.OrdinalIgnoreCase);
                return store;
            }
        }
        catch (Exception e)
        {
            // Start fresh (the files are analysed again), but keep the unreadable file and say so (R81): it also holds
            // the folders and the deleted charts that still carry EXP.
            string aside = path + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { System.IO.File.Copy(path, aside, overwrite: true); } catch (Exception) { aside = "(couldn't be copied)"; }
            return new() { LoadProblem = $"Couldn't read your saved library ({e.Message}). The file was kept as {aside}. " +
                "To get your folders and deleted charts back, restore an earlier backup in Settings." };
        }
        return new();
    }

    /// <summary>Reads the file even while another program has it open; a short lock is waited out.</summary>
    private static string ReadShared(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var r = new StreamReader(f);
                return r.ReadToEnd();
            }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100 * attempt); }
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }
}
