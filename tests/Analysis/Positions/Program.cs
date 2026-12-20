// Hand-position, tempo-wobble and novelty features per arrangement (R79, Honey Bee bass): positions.tsv, read by
// scripts/positions.py. Paths (environment variables) as in Features: RS14_NOTES, RS14_PROFILE, RS14_OUT. See tests/README.md.
using System.Collections.Concurrent;
using System.Globalization;
using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Profile;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
var root = Env("RS14_NOTES", "notes");
var stats = RocksmithProfile.ReadStats(Env("RS14_PROFILE", "profile_PRFLDB"));
var outDir = Env("RS14_OUT", ".");
var an = new Analyzer();
int[] off = { 0, 5, 10, 15, 19, 24 };
var rows = new ConcurrentBag<string>();
string F(double x) => double.IsFinite(x) ? x.ToString("0.0000") : "";
Parallel.ForEach(SongLoader.FindSongFiles(root).ToList(), f =>
{
    try
    {
        foreach (var song in SongLoader.LoadAll(f))
        foreach (var a in song.Arrangements)
        {
            var r = an.Analyze(a);
            var ev = a.Events.Where(e => !e.Ignore && e.Notes.Count > 0).OrderBy(e => e.Time).ToList();
            if (ev.Count < 20) continue;
            double len = Math.Max(1, ev[^1].Time - ev[0].Time);
            // FHP per fretted event (anchor), shifts
            var anchors = a.Anchors.OrderBy(x => x.Time).ToList();
            int ai = -1;
            int lastFhp = -1, lastW = 4; double lastT = 0;
            int moves = 0, shifts = 0, bigShifts = 0, slowShifts = 0; double shiftDist = 0;
            var fhps = new List<int>();
            var visits = new List<(double T, int Fhp)>(); int new10 = 0, new30 = 0, newSong = 0; var seen = new HashSet<int>();
            int high = 0, mid = 0;
            foreach (var e in ev)
            {
                var fr = e.Notes.Where(n => n.Fret > 0).ToList();
                if (fr.Count == 0) continue;
                while (ai + 1 < anchors.Count && anchors[ai + 1].Time <= e.Time + 0.002) ai++;
                int fhp = ai >= 0 ? anchors[ai].Fret : fr.Min(n => n.Fret);
                int w = ai >= 0 ? Math.Max(4, anchors[ai].Width) : 4;
                fhps.Add(fhp);
                if (lastFhp >= 0)
                {
                    moves++;
                    bool fitsOld = fr.All(n => n.Fret >= lastFhp && n.Fret <= lastFhp + lastW - 1);
                    if (fhp != lastFhp && !fitsOld)
                    {
                        shifts++; shiftDist += Math.Abs(fhp - lastFhp);
                        if (Math.Abs(fhp - lastFhp) >= 3) bigShifts++;
                        if (e.Time - lastT >= 0.6) slowShifts++;
                        // R79: a shift to a position the hand hasn't been at lately (within one fret)
                        bool Near(double win) => visits.Any(v => e.Time - v.T <= win && Math.Abs(v.Fhp - fhp) <= 1);
                        if (!Near(10)) new10++;
                        if (!Near(30)) new30++;
                        if (!seen.Any(x => Math.Abs(x - fhp) <= 1)) newSong++;
                    }
                }
                lastFhp = fhp; lastW = w; lastT = e.Time;
                visits.Add((e.Time, fhp)); seen.Add(fhp);
                if (fhp >= 12) high++; else if (fhp >= 5) mid++;
            }
            double winDistinct = 0; int wins = 0;
            for (double t0 = ev[0].Time; t0 < ev[^1].Time; t0 += 30)
            {
                var vs = visits.Where(v => v.T >= t0 && v.T < t0 + 30).Select(v => v.Fhp).Distinct().Count();
                if (vs > 0) { winDistinct += vs; wins++; }
            }
            int nf = Math.Max(1, visits.Count);
            // distinct positions (entropy of FHP)
            double ent = 0; foreach (var gq in fhps.GroupBy(x => x)) { double p = (double)gq.Count() / fhps.Count; ent -= p * Math.Log2(p); }
            var frets = ev.SelectMany(e => e.Notes).Where(n => n.Fret > 0).Select(n => n.Fret).Order().ToList();
            double fretRange = frets.Count > 0 ? frets[(int)(frets.Count * 0.95)] - frets[(int)(frets.Count * 0.05)] : 0;
            // pitch jumps between consecutive single notes
            var singles = ev.Where(e => e.Notes.Count == 1).ToList();
            double jump = 0; int jn = 0, bigJ = 0;
            for (int i = 1; i < singles.Count; i++)
            {
                var p0 = singles[i - 1].Notes[0]; var p1 = singles[i].Notes[0];
                if (p0.String < 0 || p0.String > 5 || p1.String < 0 || p1.String > 5) continue;
                int a0 = off[p0.String] + a.Tuning[p0.String] + p0.Fret, a1 = off[p1.String] + a.Tuning[p1.String] + p1.Fret;
                jump += Math.Abs(a1 - a0); jn++; if (Math.Abs(a1 - a0) >= 5) bigJ++;
            }
            // tempo irregularity of the beat grid
            var bt = a.Beats.Select(b => b.Time).ToList();
            double irr = double.NaN, drift = double.NaN;
            if (bt.Count > 8)
            {
                var iv = Enumerable.Range(1, bt.Count - 1).Select(i => bt[i] - bt[i - 1]).Where(x => x > 0.05).ToList();
                var lr = Enumerable.Range(1, iv.Count - 1).Select(i => Math.Abs(Math.Log(iv[i] / iv[i - 1]))).Order().ToList();
                irr = lr.Average();
                var sorted = iv.Order().ToList();
                drift = (sorted[(int)(sorted.Count * 0.9)] - sorted[(int)(sorted.Count * 0.1)]) / sorted[sorted.Count / 2];
            }
            // novelty: share of events starting a 4-event pattern (pitches + IOI ratio class) not seen before in the chart
            var keys = new HashSet<string>(); int novel = 0, kn = 0;
            for (int i = 0; i + 4 < ev.Count; i++)
            {
                var parts = new List<string>();
                for (int k = 0; k < 4; k++)
                {
                    var e = ev[i + k];
                    string ns = string.Join(",", e.Notes.OrderBy(n => n.String).Select(n => n.String + ":" + n.Fret));
                    double ioi = ev[i + k + 1].Time - e.Time;
                    parts.Add(ns + "@" + Math.Round(Math.Log2(Math.Max(0.05, ioi)) * 2));
                }
                kn++; if (keys.Add(string.Join("|", parts))) novel++;
            }
            var st = stats.GetValueOrDefault(a.PersistentId);
            rows.Add(string.Join("\t", new object[] { a.PersistentId, song.Artist + " - " + song.Title, a.GamePath, a.IsAltOrBonus ? 1 : 0, song.Official == true ? 1 : 0,
                a.RsDifficulty?.ToString("0.000") ?? "", F(r.Difficulty),
                string.Join("\t", Enum.GetValues<Skill>().Select(k => F(r.SkillValue(k)))),
                r.CountedNotes, F(len), F(ev.Count / len),
                F((double)shifts / Math.Max(1, moves)), F((double)bigShifts / Math.Max(1, moves)), F((double)slowShifts / Math.Max(1, moves)), F(shiftDist / Math.Max(1, moves)),
                F(ent), F(fretRange), F(jn > 0 ? jump / jn : 0), F(jn > 0 ? (double)bigJ / jn : 0), F(irr), F(drift), F(kn > 0 ? (double)novel / kn : 0), F((double)new10 / Math.Max(1, moves)), F((double)new30 / Math.Max(1, moves)), F(new30 / (len / 60)), F(newSong), F(wins > 0 ? winDistinct / wins : 0), F((double)high / nf), F((double)mid / nf), F(visits.Count > 0 ? visits.Average(v => v.Fhp) : 0),
                st?.MasteryPeak ?? -1, st?.Streak ?? -1, st?.PlayedCount ?? -1, st?.LastPlayed ?? "" }));
        }
    }
    catch (Exception e) { Console.Error.WriteLine($"{f}: {e.Message}"); }
});
File.WriteAllLines(Path.Combine(outDir, "positions.tsv"), new[] { "pid\tsong\tpath\talt\tofficial\trs\tD\tPick\tFret\tShift\tChord\tTech\tnotes\tlen\teps\tshiftShare\tbigShift\tslowShift\tshiftDist\tposEnt\tfretRange\tjump\tbigJump\ttempoIrr\ttempoDrift\tnovelty\tnew10\tnew30\tnew30pm\tnewSong\twinDistinct\thigh\tmid\tmeanFhp\tmastery\tstreak\tplays\tlas" }.Concat(rows));
Console.WriteLine(rows.Count);
