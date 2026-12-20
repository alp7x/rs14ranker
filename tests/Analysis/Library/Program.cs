// Paths (environment variables): RS14_NOTES = folder with the extracted "Notes - *.zip" copies (default ./notes),
// RS14_PROFILE = the player's profile file, RS14_OUT = output folder (default: current folder). See tests/README.md.
using System.Collections.Concurrent;
using System.Globalization;
using RsDiff.Core;
using RsDiff.Core.Analysis;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
var notesRoot = Env("RS14_NOTES", "notes");
var outDir = Env("RS14_OUT", ".");

var root = notesRoot;
var files = SongLoader.FindSongFiles(root).ToList();
// Dnew = today's weights; Dold = the weights given as arguments (Prop:value ...), e.g. the values before a change:
//   dotnet run -c Release -- RollGap:0 HeldBend:-1 HammerPull:0.35 Slide:0.7   (v0.63 → v0.64)
var oldW = new Weights();
foreach (var kv in args)
{
    var p = typeof(Weights).GetProperty(kv.Split(':')[0]) ?? throw new ArgumentException("No weight " + kv);
    var v = double.Parse(kv.Split(':')[1], CultureInfo.InvariantCulture);
    p.SetValue(oldW, p.PropertyType == typeof(int) ? (object)(int)v : v);
}
var newA = new Analyzer(); var oldA = new Analyzer(oldW);
var rows = new ConcurrentBag<string>();
Parallel.ForEach(files, f =>
{
    try
    {
        foreach (var song in SongLoader.LoadAll(f))
        foreach (var a in song.Arrangements)
        {
            var rn = newA.Analyze(a); var ro = oldA.Analyze(a);
            rows.Add(string.Join("\t", Path.GetRelativePath(root, f), a.PersistentId, a.Path, song.Official == true ? 1 : 0,
                ro.Difficulty.ToString("R"), rn.Difficulty.ToString("R"), rn.CountedNotes, song.Artist + " - " + song.Title));
        }
    }
    catch (Exception e) { Console.Error.WriteLine($"{f}: {e.Message}"); }
});
File.WriteAllLines(Path.Combine(outDir, "full.tsv"), new[] { "file\tpid\tpath\tofficial\tDold\tDnew\tnotes\tsong" }.Concat(rows));
Console.WriteLine(rows.Count);
