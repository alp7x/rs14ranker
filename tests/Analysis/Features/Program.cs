// Paths (environment variables): RS14_NOTES = folder with the extracted "Notes - *.zip" copies (default ./notes),
// RS14_PROFILE = the player's profile file, RS14_OUT = output folder (default: current folder). See tests/README.md.
using System.Collections.Concurrent;
using System.Globalization;
using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Profile;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
var notesRoot = Env("RS14_NOTES", "notes");
var profilePath = Env("RS14_PROFILE", "profile_PRFLDB");
var outDir = Env("RS14_OUT", ".");

var root = notesRoot;
var stats = RocksmithProfile.ReadStats(profilePath);
var an = new Analyzer();
var techs = new[] { Tech.HammerOn, Tech.PullOff, Tech.Slide, Tech.UnpitchedSlide, Tech.Bend, Tech.Vibrato, Tech.Tremolo, Tech.Harmonic, Tech.PinchHarmonic, Tech.PalmMute, Tech.FretHandMute, Tech.Tap, Tech.Slap, Tech.Pop, Tech.Accent, Tech.RightHand };
var rows = new ConcurrentBag<string>();
Parallel.ForEach(SongLoader.FindSongFiles(root).ToList(), f =>
{
    try
    {
        foreach (var song in SongLoader.LoadAll(f))
        foreach (var a in song.Arrangements)
        {
            var r = an.Analyze(a);
            var ev = a.Events.Where(e => !e.Ignore && e.Notes.Count > 0).ToList();
            if (ev.Count == 0) continue;
            double len = Math.Max(1, ev[^1].Time - ev[0].Time);
            var notes = ev.SelectMany(e => e.Notes).ToList();
            var tc = techs.Select(t => notes.Count(n => (n.Tech & t) != 0) + ev.Count(e => e.IsChord && (e.Tech & t) != 0)).ToArray();
            int chords = ev.Count(e => e.IsChord);
            int maxFret = notes.Max(n => n.Fret);
            var g = r.Graph.Select(x => x.Strain).OrderDescending().ToList();
            double gMax = g.Count > 0 ? g[0] : 0, gP90 = g.Count > 0 ? g[g.Count / 10] : 0, gMed = g.Count > 0 ? g[g.Count / 2] : 0;
            var beats = a.Beats; double bpm = 0;
            if (beats.Count > 4) { var iv = Enumerable.Range(1, beats.Count - 1).Select(i => beats[i].Time - beats[i - 1].Time).Where(x => x > 0).Order().ToList(); bpm = 60 / iv[iv.Count / 2]; }
            var st = stats.GetValueOrDefault(a.PersistentId);
            int sustained = notes.Count(n => n.Sustain > 1.0);
            rows.Add(string.Join("\t", new object?[] { Path.GetRelativePath(root, f), a.PersistentId, song.Artist + " - " + song.Title, a.GamePath, a.IsAltOrBonus ? 1 : 0, song.Official == true ? 1 : 0,
                a.RsDifficulty?.ToString("0.000") ?? "", r.Difficulty.ToString("0.000"),
                string.Join("\t", Enum.GetValues<Skill>().Select(k => r.SkillValue(k).ToString("0.000"))),
                string.Join("\t", Enum.GetValues<Skill>().Select(k => r.Skills.First(x => x.Skill == k).Peak.ToString("0.000"))),
                r.CountedNotes, len.ToString("0.0"), (ev.Count / len).ToString("0.00"), chords, maxFret, bpm.ToString("0.0"),
                gMax.ToString("0.00"), gP90.ToString("0.00"), gMed.ToString("0.00"), sustained, a.Tuning.Min(), a.Capo,
                string.Join("\t", tc), st?.MasteryPeak ?? -1, st?.Streak ?? -1, st?.PlayedCount ?? -1 }));
        }
    }
    catch (Exception e) { Console.Error.WriteLine($"{f}: {e.Message}"); }
});
File.WriteAllLines(Path.Combine(outDir, "edge.tsv"), new[] { "file\tpid\tsong\tpath\talt\tofficial\trs\tD\tPick\tFret\tShift\tChord\tTech\tPickPk\tFretPk\tShiftPk\tChordPk\tTechPk\tnotes\tlen\teps\tchords\tmaxfret\tbpm\tgmax\tgp90\tgmed\tsustained\tlowtune\tcapo\t" + string.Join("\t", techs.Select(t => t.ToString())) + "\tmastery\tstreak\tplays" }.Concat(rows));
Console.WriteLine(rows.Count);
