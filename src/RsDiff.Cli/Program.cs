using System.Globalization;
using System.Text;
using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Export;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 2)
{
    Console.WriteLine("""
        Usage:
          rsdiff info  <file.psarc|file.xml> [...]
          rsdiff dump  <file> [arrangement] [limit]
          rsdiff rate  <file> [...]   (difficulty breakdown)
          rsdiff canon <file>          (canonical dump used for verification)
          rsdiff notes <Rocksmith2014 folder> <output folder>
                (copies only the note data of every song file - no audio or art - into "Notes - RS2014 N.zip", "Notes - RS1 N.zip" and "Notes - CDLC N.zip")
        """);
    return 1;
}

switch (args[0])
{
    case "sections":
        // rsdiff sections files...: distinct section names (with counts) over all arrangements
        foreach (var g in args.Skip(1).SelectMany(f => SongLoader.LoadAll(f)).SelectMany(s => s.Arrangements)
                     .SelectMany(a => a.Sections).GroupBy(x => x.Name).OrderByDescending(g => g.Count()))
            Console.WriteLine($"{g.Count(),6}  {g.Key}");
        break;
    case "info":
        foreach (var f in args.Skip(1)) Info(f);
        break;
    case "dump":
        Dump(args[1], args.Length > 2 ? args[2] : "Lead", args.Length > 3 ? int.Parse(args[3]) : 40);
        break;
    case "rate":
        Rate(args.Skip(1).ToList());
        break;
    case "trace":
    {
        var song = args.Length > 5 ? SongLoader.LoadAll(args[1]).First(x => x.Title.Contains(args[5], StringComparison.OrdinalIgnoreCase)) : SongLoader.Load(args[1]);
        var (arrName, nth) = args[2].Contains('#') ? (args[2].Split('#')[0], int.Parse(args[2].Split('#')[1]) - 1) : (args[2], 0);
        var arr = song.Arrangements.Where(a => a.DisplayName.Equals(arrName, StringComparison.OrdinalIgnoreCase)).ElementAt(nth);
        var skill = Enum.Parse<Skill>(args[3], true);
        var rows = new List<(double T, double C, string D)>();
        new Analyzer(Weights.Default) { Trace = (t, s, c, d) => { if (s == skill) rows.Add((t, c, d)); } }.Analyze(arr);
        foreach (var r in rows.OrderByDescending(r => r.C).Take(args.Length > 4 && int.TryParse(args[4], out var nn) ? nn : 15))
            Console.WriteLine($"{r.T,9:0.000} {r.C,7:0.00}  {r.D}");
        Console.WriteLine($"total {rows.Sum(r => r.C):0.0} over {rows.Count} entries");
        break;
    }
    case "export":
    {
        // rsdiff export out.xlsx|out.csv files...
        var exportArgs = args.Skip(2).ToList();
        var analyzer = new Analyzer(ParseWeights(exportArgs));
        var rows = exportArgs.SelectMany(SongLoader.LoadAll).SelectMany(song => song.Arrangements.Select(a =>
            new ResultRow(song, analyzer.Analyze(a)))).ToList();
        if (args[1].EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) ResultExporter.WriteCsv(args[1], rows);
        else ResultExporter.WriteXlsx(args[1], rows);
        Console.WriteLine($"Wrote {rows.Count} rows to {args[1]}");
        break;
    }
    case "paths":
        // rsdiff paths files...: arrangement name vs in-game path for every arrangement
        foreach (var f in args.Skip(1))
        foreach (var song in SongLoader.LoadAll(f))
        foreach (var a in song.Arrangements)
            Console.WriteLine($"{a.Name}\t{a.Path}\t{a.Bonus}\t{a.Represent}\t{song.Artist} - {song.Title}\t{(song.Official == true ? "official" : "CDLC")}\t{song.PackageVersion}\t{song.Author}\t{a.PersistentId}\t{a.RsNotes}\t{a.Events.Count}\t{Path.GetFileName(f)}");
        break;
    case "notes":
        return Notes(args[1], args.Length > 2 ? args[2] : "");
    case "canon":
        Console.Write(Canon(SongLoader.Load(args[1])));
        break;
    default:
        Console.WriteLine($"Unknown command {args[0]}");
        return 1;
}
return 0;

// R70: reads every song file under the Rocksmith folder (read only) and writes small copies holding only what the
// analysis reads (manifests, arrangements, CDLC toolkit note) into zip files of at most ~300 MB, for whole-library analysis (tests/Analysis).
// R71: one set of zips per kind: "Notes - RS2014 N.zip" (disc + official DLC), "Notes - RS1 N.zip" (RS1 imports),
// "Notes - CDLC N.zip". Its own earlier "Notes - *.zip" files in the output folder are replaced.
static int Notes(string input, string output)
{
    if (!Directory.Exists(input)) { Console.WriteLine($"Folder not found: {input}"); return 1; }
    if (output.Length == 0) { Console.WriteLine("Give an output folder too."); return 1; }
    string inFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
    string outFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output));
    if (outFull.Equals(inFull, StringComparison.OrdinalIgnoreCase) ||
        outFull.StartsWith(inFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("The output folder must not be inside the Rocksmith folder (nothing is ever written there).");
        return 1;
    }
    const long PartLimit = 290L * 1024 * 1024; // the zip's own directory comes on top
    var files = SongLoader.FindSongFiles(inFull).Order(StringComparer.OrdinalIgnoreCase).ToList();
    Console.WriteLine($"{files.Count} song files under {inFull}");
    // R81: checked before the old zips go (a wrong folder used to delete them and write nothing).
    if (files.Count == 0) { Console.WriteLine("No song files there; nothing was changed."); return 1; }
    Directory.CreateDirectory(outFull);
    foreach (var old in Directory.EnumerateFiles(outFull, "Notes - *.zip")) File.Delete(old);
    var groups = new Dictionary<string, NotesZip>();
    int done = 0, written = 0, skipped = 0;
    long inBytes = 0, outBytes = 0;
    var errors = new List<string>();
    var skippedIn = new List<string>();
    try
    {
        foreach (var file in files)
        {
            done++;
            try
            {
                List<(string Name, byte[] Data)> keep;
                bool official;
                using (var p = new RsDiff.Core.Formats.Psarc(file))
                {
                    var names = p.Names.Where(RsDiff.Core.Formats.PsarcWriter.IsNoteData).ToList();
                    if (!names.Any(n => n.EndsWith(".sng", StringComparison.Ordinal)))
                    {
                        skipped++;
                        skippedIn.Add(Path.GetDirectoryName(Path.GetRelativePath(inFull, file)) is { Length: > 0 } d ? d : ".");
                        continue;
                    }
                    official = !names.Any(n => n.EndsWith("toolkit.version", StringComparison.OrdinalIgnoreCase));
                    keep = names.Where(p.Contains).Select(n => (n, p.Read(n))).ToList();
                }
                string kind = !official ? "CDLC"
                    : Path.GetFileName(file).StartsWith("rs1compatibility", StringComparison.OrdinalIgnoreCase) ? "RS1" : "RS2014";
                var ms = new MemoryStream();
                RsDiff.Core.Formats.PsarcWriter.Write(ms, keep);
                if (!groups.TryGetValue(kind, out var g)) groups[kind] = g = new NotesZip(outFull, kind, PartLimit);
                g.Add(Path.GetRelativePath(inFull, file).Replace('\\', '/'), ms);
                written++;
                inBytes += new FileInfo(file).Length;
                outBytes += ms.Length;
            }
            catch (Exception e) { errors.Add($"{file}: {e.Message}"); }
            if (done % 100 == 0 || done == files.Count)
                Console.WriteLine($"  {done}/{files.Count} files, {outBytes / 1048576.0:0} MB of notes from {inBytes / 1048576.0:0} MB");
        }
    }
    finally { foreach (var g in groups.Values) g.Dispose(); }
    Console.WriteLine($"Done: {written} files ({outBytes / 1048576.0:0} MB) in {outFull}:");
    foreach (var g in groups.Values.OrderBy(g => g.Kind)) Console.WriteLine($"  {g.Kind}: {g.Files} files in {g.Parts} zip file(s)");
    if (skipped > 0)
        Console.WriteLine($"  {skipped} files without songs skipped (game archives such as venues), by folder: " +
                          string.Join(", ", skippedIn.GroupBy(x => x).Select(g => $"{g.Key} {g.Count()}")));
    foreach (var e in errors) Console.WriteLine("  could not read " + e);
    return 0;
}

static void Info(string path)
{
    Song song;
    try { song = SongLoader.Load(path); }
    catch (Exception e) { Console.WriteLine($"{path}: ERROR {e.Message}"); return; }
    string kind = song.Official switch { true => "official", false => "CDLC", _ => "?" };
    Console.WriteLine($"{song.Artist} - {song.Title} ({song.Year}) [{kind}]");
    foreach (var w in song.Warnings) Console.WriteLine($"  warning: {w}");
    foreach (var a in song.Arrangements)
    {
        var frets = a.AllNotes().Select(n => n.Fret).DefaultIfEmpty(0).ToList();
        Console.WriteLine($"  {a.DisplayName,-14} {a.Events.Count,5} events {a.Events.Count(e => e.IsChord),4} chords " +
                          $"{a.Events.Count(e => e.Ignore),4} ignored  frets {frets.Min()}-{frets.Max(),-3} " +
                          $"tuning [{string.Join(",", a.Tuning.Take(a.StringCount))}] cents {a.CentOffset}  RS diff {a.RsDifficulty:0.000}");
    }
}

static void Dump(string path, string arrName, int limit)
{
    var song = path.Contains('|') ? SongLoader.LoadAll(path.Split('|')[0]).First(x => x.Title.Contains(path.Split('|')[1], StringComparison.OrdinalIgnoreCase)) : SongLoader.Load(path);
    var arr = song.Arrangements.FirstOrDefault(a =>
        a.DisplayName.Equals(arrName, StringComparison.OrdinalIgnoreCase) || a.Name.Equals(arrName, StringComparison.OrdinalIgnoreCase));
    if (arr is null)
    {
        Console.WriteLine("Arrangements: " + string.Join(", ", song.Arrangements.Select(a => a.DisplayName)));
        return;
    }
    foreach (var ev in arr.Events.Take(limit))
    {
        string chord = ev.IsChord && ev.ChordId < arr.Templates.Count ? arr.Templates[ev.ChordId].Name : "";
        string notes = string.Join(" ", ev.Notes.OrderBy(n => n.String)
            .Select(n => $"{Strings.Name(n.String)}:{n.Fret}" + (n.Finger >= 0 ? $"(f{n.Finger})" : "")));
        var techs = ev.Notes.Select(n => n.Tech).Aggregate(Tech.None, (x, y) => x | y);
        Console.WriteLine($"{ev.Time,9:0.000}  {(ev.IsChord ? "chord" : "note"),-5} {chord,-8} {notes,-40} " +
                          $"{(techs == Tech.None ? "" : techs.ToString())} {(ev.Ignore ? "IGNORED" : "")}");
    }
    if (arr.Events.Count > limit) Console.WriteLine($"... {arr.Events.Count - limit} more");
}

static string Canon(Song song)
{
    var sb = new StringBuilder();
    foreach (var a in song.Arrangements)
    {
        sb.AppendLine($"ARR {a.Name}|{a.Path}|{a.Bonus}|{a.Represent}|{a.StringCount}|{string.Join(",", a.Tuning.Take(6))}|{a.Capo}|{a.SongLength:0.000}");
        foreach (var e in a.Events)
        {
            sb.Append($"E {e.Time:0.000}|{e.ChordId}|{(int)e.Tech}|{e.Ignore}");
            foreach (var n in e.Notes.OrderBy(n => n.String))
                sb.Append($"|{n.String},{n.Fret},{(int)n.Tech},{n.Finger},{n.Bend:0.00},{n.SlideTo},{n.SlideUnpitchTo},{n.Sustain:0.000}");
            sb.AppendLine();
        }
        foreach (var x in a.Anchors) sb.AppendLine($"A {x.Time:0.000}|{x.Fret}|{x.Width}");
        foreach (var h in a.HandShapes) sb.AppendLine($"H {h.ChordId}|{h.Start:0.000}|{h.End:0.000}|{h.Arpeggio}");
    }
    return sb.ToString();
}

static Weights ParseWeights(List<string> args)
{
    object w = Weights.Default with { };
    foreach (var a in args.Where(a => a.StartsWith("--set=")).ToList())
    {
        var (k, v) = (a[6..].Split('=')[0], a[6..].Split('=')[1]);
        var prop = typeof(Weights).GetProperty(k) ?? throw new ArgumentException($"Unknown weight {k}");
        prop.SetValue(w, Convert.ChangeType(double.Parse(v, CultureInfo.InvariantCulture), prop.PropertyType, CultureInfo.InvariantCulture));
        args.Remove(a);
    }
    return (Weights)w;
}

static void Rate(List<string> files)
{
    var analyzer = new Analyzer(ParseWeights(files));
    Console.WriteLine($"{"Song",-34} {"Path",-12} {"Diff",6} {"FC EXP",7} {"Pick",6} {"Fret",6} {"Shift",6} {"Chord",6} {"Tech",6} {"RS",6}");
    foreach (var f in files)
    {
        foreach (var song in SongLoader.LoadAll(f))
        foreach (var a in song.Arrangements)
        {
            var r = analyzer.Analyze(a);
            string title = $"{song.Artist} - {song.Title}";
            if (title.Length > 34) title = title[..34];
            Console.WriteLine($"{title,-34} {a.DisplayName,-12} {r.Difficulty,6:0.00} {r.FcExp,7:0} " +
                string.Join(" ", r.Skills.Select(s => $"{s.Value,6:0.00}")) + $" {a.RsDifficulty,6:0.000}");
        }
    }
}

/// <summary>One kind's zip files for `rsdiff notes`: "Notes - {kind} {n}.zip", a new part when the current one is full.</summary>
sealed class NotesZip(string folder, string kind, long partLimit) : IDisposable
{
    public string Kind => kind;
    public int Parts { get; private set; }
    public int Files { get; private set; }
    private FileStream? _file;
    private System.IO.Compression.ZipArchive? _zip;

    public void Add(string entryName, MemoryStream data)
    {
        if (_zip == null || _file!.Length + data.Length > partLimit)
        {
            Dispose();
            Parts++;
            _file = new FileStream(Path.Combine(folder, $"Notes - {kind} {Parts}.zip"), FileMode.Create, FileAccess.ReadWrite);
            _zip = new System.IO.Compression.ZipArchive(_file, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true);
        }
        using (var es = _zip.CreateEntry(entryName, System.IO.Compression.CompressionLevel.NoCompression).Open()) data.WriteTo(es);
        _file.Flush();
        Files++;
    }

    public void Dispose()
    {
        _zip?.Dispose();
        _file?.Dispose();
        _zip = null;
        _file = null;
    }
}
