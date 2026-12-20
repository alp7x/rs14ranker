using System.Text.Json;
using System.Xml.Linq;
using RsDiff.Core.Formats;

namespace RsDiff.Core;

/// <summary>Loads songs from .psarc files or loose arrangement .xml files.</summary>
public static class SongLoader
{
    private static readonly HashSet<string> SkipArrangements = new(StringComparer.OrdinalIgnoreCase)
        { "vocals", "jvocals", "showlights" };

    // Game archives next to songs.psarc that hold no songs: skipped when a whole game folder is added.
    private static readonly HashSet<string> GameArchives = new(StringComparer.OrdinalIgnoreCase)
        { "audio.psarc", "cache.psarc", "crowd.psarc", "etudes.psarc", "gears.psarc", "guitars.psarc",
          "session.psarc", "static.psarc", "video.psarc" };

    /// <summary>True for a file the loader can read: .psarc, .xml, or a disabled song archive (any .disabled file
    /// that starts with the PSARC magic, e.g. song_p.psarc.disabled or song_p.disabled).</summary>
    public static bool IsSongFile(string path)
    {
        string name = Path.GetFileName(path);
        if (GameArchives.Contains(name)) return false;
        if (name.EndsWith(".psarc", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var f = File.OpenRead(path);
            Span<byte> magic = stackalloc byte[4];
            return f.Read(magic) == 4 && magic.SequenceEqual("PSAR"u8);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Song files in a folder and its subfolders: .psarc (incl. the game's songs.psarc with the disc songs)
    /// and disabled song archives.</summary>
    public static IEnumerable<string> FindSongFiles(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".psarc", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                        && IsSongFile(f));

    /// <summary>Album art of a song in a .psarc as DDS bytes (largest size), or null.</summary>
    public static byte[]? ReadAlbumArt(string file, Song song)
    {
        if (!file.EndsWith(".psarc", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            using var p = new Psarc(file);
            var arts = p.Names.Where(n => n.StartsWith("gfxassets/album_art/", StringComparison.OrdinalIgnoreCase) &&
                                          n.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)).ToList();
            var mine = song.AlbumArt.Length > 0
                ? arts.Where(n => Path.GetFileName(n).StartsWith(song.AlbumArt + "_", StringComparison.OrdinalIgnoreCase)).ToList()
                : [];
            // The album name is the file name up to its last "_" (album_xyz_256.dds); a name without one is its own.
            static string Album(string n) => Path.GetFileName(n) is var f && f.LastIndexOf('_') is > 0 and var u ? f[..u] : f;
            if (mine.Count == 0 && arts.Select(Album).Distinct().Count() == 1)
                mine = arts; // one album in the file
            var best = mine.OrderByDescending(n => n.EndsWith("_256.dds") ? 3 : n.EndsWith("_128.dds") ? 2 : 1).FirstOrDefault();
            return best is null ? null : p.Read(best);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Loads the first (usually only) song of a file.</summary>
    public static Song Load(string path) => LoadAll(path)[0];

    /// <summary>Loads every song in a file. Most .psarc files hold one song, but compilation packs
    /// such as the RS1 compatibility DLC hold many.</summary>
    public static List<Song> LoadAll(string path) =>
        path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? [LoadXml([path])] : LoadPsarc(path);

    /// <summary>Loads one arrangement of a file by its PersistentID, reading only its song (the disc and RS1 packs hold
    /// hundreds of arrangements; reading them all for one took seconds). Null when the file has no such arrangement.</summary>
    public static (Song Song, Arrangement Arrangement)? LoadArrangement(string path, string songKey, string persistentId)
    {
        if (persistentId.Length == 0 || path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var song in LoadPsarc(path, songKey.Length > 0 ? songKey : null))
        foreach (var arr in song.Arrangements)
            if (arr.PersistentId.Equals(persistentId, StringComparison.OrdinalIgnoreCase)) return (song, arr);
        return null;
    }

    public static Song LoadXml(IEnumerable<string> paths)
    {
        var song = new Song();
        foreach (var p in paths)
        {
            try
            {
                var (arr, meta) = ArrangementXml.Read(p);
                if (song.Title.Length == 0)
                {
                    song.Title = meta.Title; song.Artist = meta.Artist; song.Album = meta.Album;
                    song.Year = meta.Year; song.Tempo = meta.Tempo;
                }
                if (song.SourceFile.Length == 0) song.SourceFile = p;
                song.Arrangements.Add(arr);
            }
            catch (Exception e) when (e is FormatException or System.Xml.XmlException)
            {
                song.Warnings.Add($"{Path.GetFileName(p)}: {e.Message}");
            }
        }
        Sort(song);
        return song;
    }

    /// <param name="onlySongKey">When given, only the song with this key is read (the others are skipped unparsed).</param>
    /// <summary>Ubisoft's developer test charts inside songs.psarc ("RS2 Test Linkdiff Level Break", "RS2 Chord Name
    /// Stress"…, song keys RS2…): not in the game's song list, so not in the library (R54). The Rocksmith 2012 Theme
    /// (RocksmithIntro) is playable and stays.</summary>
    public static bool IsTestSong(bool? official, string songKey, string title) =>
        official == true && songKey.StartsWith("RS2", StringComparison.OrdinalIgnoreCase)
        && title.StartsWith("RS2 ", StringComparison.OrdinalIgnoreCase);

    public static List<Song> LoadPsarc(string path, string? onlySongKey = null)
    {
        var songs = new Dictionary<string, Song>(StringComparer.OrdinalIgnoreCase);
        using var p = new Psarc(path);
        var names = p.Names;
        bool official = !names.Any(n => n.EndsWith("toolkit.version", StringComparison.OrdinalIgnoreCase));
        bool mac = names.Any(n => n.Contains("/bin/macos/"));
        var xmlByBase = names.Where(n => n.StartsWith("songs/arr/") && n.EndsWith(".xml"))
            .GroupBy(n => Path.GetFileNameWithoutExtension(n)).ToDictionary(g => g.Key, g => g.First());

        // Manifest of each arrangement by its base name (looked up once: the packs have thousands of entries).
        var manifests = names.Where(n => n.StartsWith("manifests/", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .ToLookup(n => Path.GetFileNameWithoutExtension(n), StringComparer.Ordinal);

        var (author, pkgVersion, toolkit) = ReadToolkitInfo(p);

        Song SongFor(string key)
        {
            if (!songs.TryGetValue(key, out var song))
                songs[key] = song = new Song
                {
                    SourceFile = path, Official = official, Key = key,
                    Author = author, PackageVersion = pkgVersion, Toolkit = toolkit,
                };
            return song;
        }

        foreach (var sngName in names.Where(n => n.StartsWith("songs/bin/") && n.EndsWith(".sng")).Order(StringComparer.Ordinal))
        {
            string baseName = Path.GetFileNameWithoutExtension(sngName);
            int us = baseName.LastIndexOf('_');
            string fileKey = us > 0 ? baseName[..us] : baseName;
            var attrs = ManifestAttributes(p, manifests[baseName]);
            string arrName = Str(attrs, "ArrangementName") is { Length: > 0 } an ? an : Capitalize(baseName[(us + 1)..]);
            if (SkipArrangements.Contains(arrName) || baseName.EndsWith("_vocals") || baseName.EndsWith("_jvocals")) continue;

            string songKey = Str(attrs, "SongKey") is { Length: > 0 } sk ? sk : fileKey;
            if (onlySongKey != null && !songKey.Equals(onlySongKey, StringComparison.OrdinalIgnoreCase)) continue;
            var song = SongFor(songKey);
            if (song.AlbumArt.Length == 0 && Str(attrs, "AlbumArt") is { Length: > 0 } art)
                song.AlbumArt = art[(art.LastIndexOf(':') + 1)..];

            Arrangement arr;
            try
            {
                arr = Sng.ReadPacked(p.Read(sngName), mac, arrName);
            }
            catch (Exception e)
            {
                // Fall back to an XML inside the archive, if the CDLC author left one in.
                if (xmlByBase.TryGetValue(baseName, out var xmlName))
                {
                    try { arr = ArrangementXml.Read(new MemoryStream(p.Read(xmlName))).Arrangement; }
                    catch { song.Warnings.Add($"{baseName}: couldn't read ({e.Message})"); continue; }
                }
                else { song.Warnings.Add($"{baseName}: couldn't read ({e.Message})"); continue; }
            }

            if (attrs.ValueKind == JsonValueKind.Object && attrs.TryGetProperty("ArrangementProperties", out var props) &&
                props.ValueKind == JsonValueKind.Object)
            {
                arr.Path = Int(props, "pathBass") == 1 ? "Bass" : Int(props, "pathRhythm") == 1 ? "Rhythm"
                    : Int(props, "pathLead") == 1 ? "Lead" : ArrangementXml.GuessPath(arrName);
                arr.Bonus = Int(props, "bonusArr") == 1;
                arr.Represent = Int(props, "represent", 1) == 1;
            }
            else arr.Path = ArrangementXml.GuessPath(arrName);

            arr.RsDifficulty = Dbl(attrs, "SongDifficulty");
            arr.PersistentId = Str(attrs, "PersistentID");
            if (Dbl(attrs, "NotesHard") is { } nh && nh > 0) arr.RsNotes = (int)nh;
            arr.CentOffset = Dbl(attrs, "CentOffset") ?? 0;
            if (Dbl(attrs, "CapoFret") is { } capo && capo > 0) arr.Capo = (int)capo;
            if (arr.IsBass)
            {
                int maxString = arr.AllNotes().Select(x => x.String).DefaultIfEmpty(0).Max();
                arr.StringCount = maxString >= 4 ? 5 : 4;
            }
            arr.Extra["sng_name"] = sngName;
            foreach (var k in new[] { "SongDifficulty", "SongDiffEasy", "SongDiffMed", "SongDiffHard", "NotesHard",
                         "MaxPhraseDifficulty", "DNA_Chords", "DNA_Riffs", "DNA_Solo" })
                arr.Extra[k] = Dbl(attrs, k);
            song.Arrangements.Add(arr);

            if (song.Title.Length == 0 && Str(attrs, "SongName").Length > 0)
            {
                song.Title = Str(attrs, "SongName");
                song.Artist = Str(attrs, "ArtistName");
                song.Album = Str(attrs, "AlbumName");
                song.Year = (int)(Dbl(attrs, "SongYear") ?? 0);
                song.Tempo = Dbl(attrs, "SongAverageTempo") ?? 0;
            }
        }

        var result = songs.Values.Where(s => (s.Arrangements.Count > 0 || s.Warnings.Count > 0)
            && !IsTestSong(official, s.Key, s.Title)).ToList();
        foreach (var song in result)
        {
            foreach (var a in song.Arrangements) a.Official = official;
            Sort(song);
            if (song.Title.Length == 0) song.Title = songs.Count == 1 ? Path.GetFileNameWithoutExtension(path) : song.Key;
        }
        if (result.Count == 0)
            result.Add(new Song
            {
                SourceFile = path, Official = official, Title = Path.GetFileNameWithoutExtension(path),
                // Asset packs (dependency_*.psarc, gear, inlays) have no song data at all: not a problem, just not a song.
                NotASong = !names.Any(n => n.StartsWith("songs/", StringComparison.OrdinalIgnoreCase) ||
                                           n.StartsWith("manifests/", StringComparison.OrdinalIgnoreCase)),
            });
        return result;
    }

    /// <summary>
    /// CDLC tools (RS Toolkit, DLC Builder) write a small toolkit.version file:
    /// "Toolkit version: ...", "Package Author: ...", "Package Version: ...".
    /// "Custom Song Creator" is a tool's placeholder, not a real author.
    /// </summary>
    private static (string Author, string Version, string Toolkit) ReadToolkitInfo(Psarc p)
    {
        var name = p.Names.FirstOrDefault(n => n.EndsWith("toolkit.version", StringComparison.OrdinalIgnoreCase));
        if (name is null) return ("", "", "");
        string author = "", version = "", toolkit = "";
        try
        {
            foreach (var raw in System.Text.Encoding.UTF8.GetString(p.Read(name)).Split('\n'))
            {
                var line = raw.Trim();
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string key = line[..colon].Trim(), value = line[(colon + 1)..].Trim();
                if (key.Equals("Package Author", StringComparison.OrdinalIgnoreCase)) author = value;
                else if (key.Equals("Package Version", StringComparison.OrdinalIgnoreCase)) version = value;
                else if (key.Equals("Toolkit version", StringComparison.OrdinalIgnoreCase)) toolkit = value;
            }
        }
        catch (PsarcException) { }
        if (author.Equals("Custom Song Creator", StringComparison.OrdinalIgnoreCase)) author = "";
        return (author, version, toolkit);
    }

    /// <summary>Lowest string's pitch in semitones from E2 (guitar low E), with the cent offset's whole octaves.</summary>
    private static double LowestPitch(Arrangement a) => a.Tuning[0] + a.CentOffset / 100.0;

    /// <summary>Finds bass parts charted on a guitar path. Players chart 5/6-string bass as Rhythm (RS's bass path has
    /// four strings), tuned about an octave below the guitar, usually with a −1200 cent offset. Extended-range guitars
    /// go just as low (9-string Drop C1), so pitch alone can't tell (user R32): a part counts as bass only when
    ///  · it is a CDLC (official charts don't do this),
    ///  · another guitar part of the same song sits at least nine semitones higher (a whole register apart; an
    ///    extended-range guitar song has its Lead down there too),
    ///  · its lowest string is below E1 (chords don't matter: picked bass has them too).
    /// A file with no other guitar part to compare with is left alone.</summary>
    private static void DetectBassOnGuitarPath(Song song)
    {
        if (song.Official == true) return;
        bool hasBass = song.Arrangements.Any(a => a.IsBass);
        var candidates = song.Arrangements.Where(a => !a.IsBass && a.Path is "Rhythm" or "Lead").ToList();
        foreach (var a in candidates)
        {
            double low = LowestPitch(a);
            if (low > -11.5 || a.Events.Count == 0) continue;
            bool registerApart = song.Arrangements.Any(o => o != a && !o.IsBass && o.ChartedAs.Length == 0 && LowestPitch(o) >= low + 9);
            if (!registerApart) continue;
            int maxString = a.AllNotes().Select(n => n.String).DefaultIfEmpty(0).Max();
            a.ChartedAs = a.Path;
            a.Path = "Bass";
            a.StringCount = maxString >= 5 ? 6 : maxString == 4 ? 5 : 4;
            // Charters mark it Bonus/Alt. only because it sits on the Rhythm path. If the song has no other bass part,
            // it is the song's bass: plain "Bass" (Main), not "Bonus Bass" (user R31).
            if (!hasBass) { a.Bonus = false; a.Represent = true; hasBass = true; }
        }
    }

    private static void Sort(Song song)
    {
        DetectBassOnGuitarPath(song);
        static int Order(string p) => p switch { "Lead" => 0, "Rhythm" => 1, "Bass" => 2, _ => 3 };
        song.Arrangements = song.Arrangements
            .OrderBy(a => a.Bonus || !a.Represent).ThenBy(a => Order(a.Path)).ThenBy(a => a.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static JsonElement ManifestAttributes(Psarc p, IEnumerable<string> manifestNames)
    {
        foreach (var name in manifestNames)
        {
            try
            {
                using var doc = JsonDocument.Parse(p.Read(name));
                foreach (var entry in doc.RootElement.GetProperty("Entries").EnumerateObject())
                    return entry.Value.GetProperty("Attributes").Clone();
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
        }
        return default;
    }

    private static string Str(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static double? Dbl(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble() : null;

    private static int Int(JsonElement el, string name, int def = 0) => (int)(Dbl(el, name) ?? def);

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
