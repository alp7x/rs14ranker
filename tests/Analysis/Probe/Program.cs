// One chart in detail: rsdiff-style skills, hard spots and the first N events from a time on.
//   dotnet run -c Release -- <song file> <PersistentID> [events] [from seconds]     (env ROLL / HB override RollGap / HeldBend)
using System.Globalization;
using RsDiff.Core;
using RsDiff.Core.Analysis;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string file = args[0], pid = args[1]; int n = args.Length > 2 ? int.Parse(args[2]) : 40; double from = args.Length > 3 ? double.Parse(args[3]) : 0;
var a = SongLoader.LoadAll(file).SelectMany(s => s.Arrangements).First(x => x.PersistentId == pid);
var r = new Analyzer(new Weights { RollGap = double.Parse(Environment.GetEnvironmentVariable("ROLL") ?? new Weights().RollGap.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), HeldBend = double.Parse(Environment.GetEnvironmentVariable("HB") ?? new Weights().HeldBend.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) }).Analyze(a);
Console.WriteLine($"D {r.Difficulty:0.00} " + string.Join(" ", r.Skills.Select(s => $"{s.Skill} {s.Value:0.00} (pk {s.Peak:0.00} avg {s.Average:0.00})")));
Console.WriteLine("hard spots: " + string.Join(" | ", r.HardSpots.Take(6).Select(h => $"{h.Time:0.0}s {h.Skill} {h.Strain:0.0} {h.Description}")));
string S(int s) => new[] { "R", "Y", "B", "O", "G", "P" }[Math.Clamp(s, 0, 5)];
foreach (var e in a.Events.Where(e => e.Time >= from).Take(n))
    Console.WriteLine($"{e.Time,8:0.000} {(e.IsChord ? "chord" : "note ")} " + string.Join(" ", e.Notes.Select(x => $"{S(x.String)}{x.Fret}{(x.Sustain > 0.3 ? $"~{x.Sustain:0.0}" : "")}{(x.Tech != 0 ? "[" + x.Tech + (x.Bend > 0 ? $" {x.Bend}{(x.PreBend ? " pre" : "")}{(x.EndsBent ? " held" : "")}" : "") + "]" : "")}")));
