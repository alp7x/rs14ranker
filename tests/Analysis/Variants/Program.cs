// Paths (environment variables): RS14_NOTES = folder with the extracted "Notes - *.zip" copies (default ./notes),
// RS14_PROFILE = the player's profile file, RS14_OUT = output folder (default: current folder). See tests/README.md.
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Profile;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
var notesRoot = Env("RS14_NOTES", "notes");
var profilePath = Env("RS14_PROFILE", "profile_PRFLDB");
var outDir = Env("RS14_OUT", ".");

// args: name=Prop:value,Prop:value ...
var variants = new List<(string, Weights)> { ("cur", new Weights()) };
foreach (var a in args)
{
    var (name, spec) = (a.Split('=')[0], a.Split('=')[1]);
    var w = new Weights();
    foreach (var kv in spec.Split(','))
    {
        var p = typeof(Weights).GetProperty(kv.Split(':')[0])!;
        var v = double.Parse(kv.Split(':')[1], CultureInfo.InvariantCulture);
        p.SetValue(w, p.PropertyType == typeof(int) ? (object)(int)v : v);
    }
    variants.Add((name, w));
}
var an = variants.Select(v => new Analyzer(v.Item2)).ToArray();
var stats = RocksmithProfile.ReadStats(profilePath);
var rows = new ConcurrentBag<string>();
Parallel.ForEach(SongLoader.FindSongFiles(notesRoot).ToList(), f =>
{
    foreach (var song in SongLoader.LoadAll(f))
    foreach (var arr in song.Arrangements)
    {
        var st = stats.GetValueOrDefault(arr.PersistentId);
        var res = an.Select(x => x.Analyze(arr)).ToArray();
        rows.Add(string.Join("\t", new object[] { arr.PersistentId, Path.GetRelativePath(notesRoot, f), song.Artist + " - " + song.Title, arr.GamePath, arr.IsAltOrBonus ? 1 : 0, song.Official == true ? 1 : 0, arr.RsDifficulty ?? -1, res[0].CountedNotes }
            .Concat(res.Select(r => (object)r.Difficulty.ToString("0.0000"))).Concat(new object[] { st?.MasteryPeak ?? -1, st?.Streak ?? -1, st?.PlayedCount ?? -1 })));
    }
});
File.WriteAllLines(Path.Combine(outDir, "var.tsv"), new[] { "pid\tfile\tsong\tpath\talt\tofficial\trs\tnotes\t" + string.Join("\t", variants.Select(v => "D_" + v.Item1)) + "\tmastery\tstreak\tplays" }.Concat(rows));
Console.WriteLine(rows.Count);
