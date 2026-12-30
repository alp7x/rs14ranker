using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using RsDiff.App;
using RsDiff.App.ViewModels;
using RsDiff.App.Views;

// End-to-end check of v0.60 in a headless window with a fake HOME (never the user's data): real PSARC files written
// here (XML arrangements inside), a crafted profile, scans, the R66 fixes, history, views, export, screenshots.
string home = Environment.GetEnvironmentVariable("HOME")!;
if (!home.StartsWith("/tmp/")) throw new Exception("Run with HOME=/tmp/...");
string songs = Path.Combine(home, "songs");
string shots = Path.Combine(home, "shots");
Directory.CreateDirectory(songs);
Directory.CreateDirectory(shots);
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

// ---------- Song files ----------
byte[] Psarc(Dictionary<string, byte[]> files)
{
    var names = files.Keys.ToList();
    var datas = new List<byte[]> { Encoding.UTF8.GetBytes(string.Join("\n", names)) };
    datas.AddRange(names.Select(n => files[n]));
    var blocks = new List<byte[]>();
    var entries = new List<(int Z, long Len)>();
    foreach (var d in datas)
    {
        entries.Add((blocks.Count, d.Length));
        for (int o = 0; o < Math.Max(1, d.Length); o += 65536)
        {
            var chunk = d.AsSpan(o, Math.Min(65536, d.Length - o)).ToArray();
            var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(chunk);
            blocks.Add(ms.ToArray());
        }
    }
    int tocLen = 32 + entries.Count * 30 + blocks.Count * 2;
    var outp = new MemoryStream();
    var head = new byte[32];
    "PSAR"u8.CopyTo(head);
    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(4), 0x00010004);
    "zlib"u8.CopyTo(head.AsSpan(8));
    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), (uint)tocLen);
    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(16), 30);
    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(20), (uint)entries.Count);
    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(24), 65536);
    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(28), 0);
    outp.Write(head);
    long offset = tocLen;
    var blockOffsets = new List<long>();
    foreach (var b in blocks) { blockOffsets.Add(offset); offset += b.Length; }
    foreach (var (z, len) in entries)
    {
        var e = new byte[30];
        BinaryPrimitives.WriteUInt32BigEndian(e.AsSpan(16), (uint)z);
        void U40(int at, long v) { for (int i = 0; i < 5; i++) e[at + i] = (byte)(v >> (8 * (4 - i))); }
        U40(20, len);
        U40(25, blockOffsets[z]);
        outp.Write(e);
    }
    foreach (var b in blocks) { var s = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)b.Length); outp.Write(s); }
    foreach (var b in blocks) outp.Write(b);
    return outp.ToArray();
}

string Xml(string title, string arr, int seed, int count)
{
    var r = new Random(seed);
    var sb = new StringBuilder();
    double t = 2;
    for (int i = 0; i < count; i++)
    {
        t += new[] { 0.25, 0.5, 0.125 }[r.Next(3)];
        sb.Append($"<note time=\"{t:0.000}\" string=\"{r.Next(arr == "Bass" ? 4 : 6)}\" fret=\"{r.Next(0, 9)}\" sustain=\"0\" />");
    }
    return $"""
        <?xml version="1.0" encoding="utf-8"?>
        <song version="7"><title>{title}</title><arrangement>{arr}</arrangement><songLength>{t + 2:0.000}</songLength>
        <tuning string0="0" string1="0" string2="0" string3="0" string4="0" string5="0" />
        <phrases><phrase name="riff" maxDifficulty="0" /></phrases>
        <phraseIterations><phraseIteration time="0.000" phraseId="0" /></phraseIterations>
        <sections><section name="verse" number="1" startTime="0.000" /></sections>
        <levels><level difficulty="0"><notes>{sb}</notes><anchors><anchor time="0.000" fret="1" width="4" /></anchors></level></levels>
        </song>
        """;
}

/// <summary>A CDLC file: arrangements (name → PersistentID), notes from a seed (same seed = same notes).</summary>
void Song(string file, string artist, string title, int version, (string Arr, string Pid, int Seed)[] arrs, int notes = 120)
{
    var files = new Dictionary<string, byte[]>();
    string key = new(title.Where(char.IsLetterOrDigit).ToArray());
    foreach (var (arr, pid, seed) in arrs)
    {
        string b = $"{key.ToLowerInvariant()}_{arr.ToLowerInvariant().Replace(" ", "")}";
        var attrs = new Dictionary<string, object>
        {
            ["ArrangementName"] = arr, ["PersistentID"] = pid, ["SongKey"] = key, ["SongName"] = title, ["ArtistName"] = artist,
            ["AlbumName"] = "Album", ["SongYear"] = 1990 + seed % 30, ["SongDifficulty"] = 0.5,
            ["ArrangementProperties"] = new Dictionary<string, int> { ["bonusArr"] = arr.StartsWith("Bonus") ? 1 : 0, ["pathLead"] = arr.Contains("Lead") ? 1 : 0, ["pathRhythm"] = arr == "Rhythm" ? 1 : 0, ["pathBass"] = arr == "Bass" ? 1 : 0 },
        };
        files[$"manifests/songs_dlc_{key}/{b}.json"] = JsonSerializer.SerializeToUtf8Bytes(new { Entries = new Dictionary<string, object> { [pid] = new { Attributes = attrs } } });
        files[$"songs/bin/generic/{b}.sng"] = "not an sng"u8.ToArray();
        files[$"songs/arr/{b}.xml"] = Encoding.UTF8.GetBytes(Xml(title, arr, seed, notes));
    }
    files["toolkit.version"] = Encoding.UTF8.GetBytes($"Toolkit version: 3\nPackage Author: Charter\nPackage Version: {version}\n");
    File.WriteAllBytes(Path.Combine(songs, file), Psarc(files));
}

Song("Band_First-Song_v1_p.psarc", "Band", "First Song", 1, [("Lead", "P1L", 11), ("Rhythm", "P1R", 12), ("Bass", "P1B", 13)]);
Song("Band_Second-Song_v1_p.psarc", "Band", "Second Song", 1, [("Lead", "P2L", 21)]);
Song("Band_Third-Song_v1_p.psarc", "Band", "Third Song", 1, [("Lead", "P3L", 31), ("Bass", "P3B", 32)]);
Song("Other_Fourth-Song_v1_p.psarc", "Other", "Fourth Song", 1, [("Lead", "P4L", 41)]);
Song("Other_Fourth-Song_v2_p.psarc", "Other", "Fourth Song", 2, [("Lead", "P4L2", 41)]);
for (int i = 5; i <= 12; i++)
    Song($"Many_Song-{i}_v1_p.psarc", i % 2 == 0 ? "Many" : "Some", $"Song {i}", 1, [("Lead", $"P{i}L", i * 10 + 1), ("Rhythm", $"P{i}R", i * 10 + 2), ("Bass", $"P{i}B", i * 10 + 3)], 80 + i * 20);

// ---------- Profile ----------
string remote = Path.Combine(home, ".steam/steam/userdata/1/221680/remote");
Directory.CreateDirectory(remote);
string profile = Path.Combine(remote, "ABCD1234_PRFLDB");
void Profile(Dictionary<string, (double M, int S, int P, string D)> stats)
{
    var songsJ = stats.ToDictionary(kv => kv.Key, kv => (object)new { MasteryPeak = kv.Value.M, Streak = kv.Value.S, PlayedCount = kv.Value.P, DateLAS = kv.Value.D });
    var json = JsonSerializer.SerializeToUtf8Bytes(new { Stats = new { Songs = songsJ } });
    var ms = new MemoryStream();
    using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) { z.Write(json); z.WriteByte(0); }
    var zb = ms.ToArray();
    var padded = new byte[(zb.Length + 15) / 16 * 16];
    zb.CopyTo(padded, 0);
    using var aes = Aes.Create();
    aes.Key = Convert.FromHexString("728B369E24ED0134768511021812AFC0A3C25D02065F166B4BCC58CD2644F29E");
    var enc = aes.EncryptEcb(padded, PaddingMode.None);
    var data = new byte[20 + enc.Length];
    "EVAS"u8.CopyTo(data);
    BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), json.Length + 1);
    enc.CopyTo(data, 20);
    File.WriteAllBytes(profile, data);
}
var stats = new Dictionary<string, (double M, int S, int P, string D)>();
Profile(stats);

// ---------- App ----------
AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont().SetupWithoutStarting();
void Pump(Func<bool> until, int ms = 60000)
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    while (!until() && sw.ElapsedMilliseconds < ms)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(5);
    }
}
void Wait(Task t) { Pump(() => t.IsCompleted, 120000); t.GetAwaiter().GetResult(); Settle(); }
void Settle() => Pump(() => false, 400);

var vm = new MainViewModel();
var window = new MainWindow { DataContext = vm, Width = 1500, Height = 900 };
window.Show();
Pump(() => vm.Profiles.Count > 0 && !vm.IsBusy, 30000);
Settle();
Wait(vm.AddPathsAsync([songs]));
var rows = vm.AllRows;
Check(rows.Count == 3 + 1 + 2 + 1 + 1 + 8 * 3, $"rows after the first scan: {rows.Count}");
RowViewModel R(string pid) => rows.First(r => r.Entry.PersistentId == pid);
int N(string pid) => R(pid).Entry.Notes;

// Scores: FCs, a 100% bug, partials, and the 100%-bug-alias case (Fourth Song v1 broken, v2 valid; same notes).
string Ago(int days) => DateTime.Now.AddDays(-days).ToString("yyyy-MM-ddTHH:mm:ss");
stats["P1L"] = (0.92, 40, 5, Ago(30));
stats["P1R"] = (1.0, N("P1R"), 3, Ago(30));
stats["P2L"] = (0.9, 30, 4, Ago(30));
stats["P3L"] = (1.0, 7, 2, Ago(30));          // 100% bug
stats["P4L"] = (1.0, 5, 2, Ago(30));          // old version: 100% bug
stats["P4L2"] = (0.98, N("P4L2") - 3, 6, Ago(30));
for (int i = 5; i <= 12; i++)
{
    stats[$"P{i}L"] = (i % 3 == 0 ? 1.0 : 0.6 + i * 0.03, i % 3 == 0 ? N($"P{i}L") : 20, 2, Ago(30));
    if (i % 2 == 0) stats[$"P{i}R"] = (i == 8 ? 1.0 : 0.7, i == 8 ? 9 : 30, 1, Ago(30));   // Song 8 Rhythm: 100% bug
}
Profile(stats);
Wait(vm.LoadProfileAsync());
Check(vm.Lead.Exp > 0 && vm.Lead.FullCombos > 0, $"profile read: Lead {vm.Lead.Level} / {vm.Lead.Exp:0} EXP / {vm.Lead.FullCombos} FC");

// B11: the valid 98 % on v2 is kept; the old version's 100%-bug score doesn't replace it.
Check(R("P4L2").Progress is { Mastery: > 0.97 and < 0.99, Broken: false }, $"B11 carried score: v2 shows {R("P4L2").Progress?.Mastery:P2}, broken={R("P4L2").Progress?.Broken}");

// Q5: 100% bug filter and sort.
vm.OnlyBroken = true;
Settle();
var broken = vm.Rows.Select(r => r.Entry.PersistentId).Order().ToList();
// P4L (old version) shows the better score of its identical v2 now, so it isn't a 100%-bug row any more.
Check(broken.SequenceEqual(new[] { "P3L", "P8R" }), "100% bug filter: " + string.Join(",", broken));
Check(vm.FiltersButtonText.Contains("(1)"), "Filters button counts it: " + vm.FiltersButtonText);
vm.OnlyBroken = false;
Settle();
var bySort = rows.Where(r => r.MasterySort != null).OrderByDescending(r => r.MasterySort).ToList();
int lastFc = bySort.FindLastIndex(r => r.Progress!.FullCombo), firstBroken = bySort.FindIndex(r => r.IsBroken),
    lastBroken = bySort.FindLastIndex(r => r.IsBroken), firstOther = bySort.FindIndex(r => !r.Progress!.FullCombo && !r.IsBroken);
Check(lastFc < firstBroken && lastBroken < firstOther, $"Mastery sort: full combos, then 100% bug, then the rest ({lastFc}<{firstBroken}, {lastBroken}<{firstOther})");

// Q4: tags on several rows, one undo step.
var two = new List<RowViewModel> { R("P1L"), R("P2L") };
vm.ChangeTag(two, "practice", add: true);
Check(R("P1L").Tags.Contains("practice") && R("P2L").Tags.Contains("practice"), "tag added to two rows");
vm.Undo();
Check(!R("P1L").Tags.Contains("practice") && !R("P2L").Tags.Contains("practice"), "one undo removes both");
vm.Redo();
vm.ChangeTag([R("P2L")], "solo", add: true);
vm.ChangeTag([R("P2L")], "practice", add: false);
Check(R("P2L").Tags == "solo", "remove keeps the other tags: " + R("P2L").Tags);

// Q1: masteries parse like the ✎ box, Turkish percent too.
Check(MainViewModel.TryParseMastery("%99,5", out var m1) && Math.Abs(m1!.Value - 0.995) < 1e-9, "paste parse %99,5");
Check(MainViewModel.TryParseMastery("", out var m2) && m2 is null, "paste parse empty = game's");
Check(!MainViewModel.TryParseMastery("NaN", out _) && !MainViewModel.TryParseMastery("150", out _), "paste refuses NaN / 150");

// B2: First Song overwritten in place with new PersistentIDs (same notes): tags follow.
vm.ChangeTag([R("P1L")], "favourite riff", add: true);
var t0 = File.GetLastWriteTimeUtc(Path.Combine(songs, "Band_First-Song_v1_p.psarc"));
Song("Band_First-Song_v1_p.psarc", "Band", "First Song", 2, [("Lead", "Q1L", 11), ("Rhythm", "Q1R", 12), ("Bass", "Q1B", 13)]);
File.SetLastWriteTimeUtc(Path.Combine(songs, "Band_First-Song_v1_p.psarc"), t0.AddMinutes(5));
Wait(vm.RefreshAsync());
rows = vm.AllRows;
Check(rows.Any(r => r.Entry.PersistentId == "Q1L") && !rows.Any(r => r.Entry.PersistentId == "P1L"), "B2 overwritten file read again");
Check(R("Q1L").Tags.Contains("favourite riff"), "B2 tags moved to the overwritten chart: '" + R("Q1L").Tags + "'");
Check(R("Q1L").Progress is { Mastery: > 0.9 }, "B2 score carried (identical notes)");

// B1: Second Song v1 → v2 (new id, same notes), then v2 deleted too: kept as Deleted with its EXP.
Song("Band_Second-Song_v2_p.psarc", "Band", "Second Song", 2, [("Lead", "P2L2", 21)]);
File.Delete(Path.Combine(songs, "Band_Second-Song_v1_p.psarc"));
Wait(vm.RefreshAsync());
rows = vm.AllRows;
Check(!rows.Any(r => r.Entry.PersistentId == "P2L") && R("P2L2").Progress is { Mastery: > 0.8 }, "B1 v1 gone, v2 carries the score");
double expBefore = vm.Lead.Exp;
File.Delete(Path.Combine(songs, "Band_Second-Song_v2_p.psarc"));
Wait(vm.RefreshAsync());
rows = vm.AllRows;
Check(rows.Any(r => r.Entry.PersistentId == "P2L2" && r.Entry.Deleted), "B1 deleted v2 kept (its EXP stays)");
Check(Math.Abs(vm.Lead.Exp - expBefore) < 0.5, $"B1 Lead EXP unchanged: {expBefore:0} → {vm.Lead.Exp:0}");

// B26: Third Song damaged by an update: its charts stay.
File.WriteAllBytes(Path.Combine(songs, "Band_Third-Song_v1_p.psarc"), new byte[5000]);
Wait(vm.RefreshAsync());
rows = vm.AllRows;
Check(rows.Any(r => r.Entry.PersistentId == "P3L") && rows.Any(r => r.Entry.PersistentId == "P3B"), "B26 unreadable file keeps its charts");
Check(vm.Errors.Contains("Band_Third-Song_v1_p.psarc"), "B26 the problem is listed");
vm.ClearProblems();
Check(vm.Errors.Length == 0, "Q6 Clear problems");

// B7: a stray path isn't added as a library folder.
Wait(vm.AddPathsAsync([Path.Combine(home, "no-such-folder")]));
Check(!vm.LibraryRoots.Any(r => r.Contains("no-such-folder")), "B7 missing path not added as a folder");
vm.ClearProblems();

// F4: history. The first read started it; make that a week ago, then play better on two days.
var ph = vm.ProfileHistory!;
Check(ph.Days.Count == 1 && ph.Days[0].Start, "history started at the first profile read");
ph.Days[0].Date = DateTime.Today.AddDays(-7);
ph.Recorded = DateTime.Now.AddDays(-7);
stats["P5L"] = (0.92, 50, 3, Ago(3));
stats["P7L"] = (1.0, N("P7L"), 4, Ago(3));
stats["P10R"] = (0.95, 60, 2, Ago(3));
Profile(stats);
Wait(vm.LoadProfileAsync());
ph = vm.ProfileHistory!;
Check(ph.Days.Count == 2 && ph.Days[^1].Charts.Count == 3, $"history day 1: {ph.Days[^1].Charts.Count} charts, +{ph.Days[^1].Exp:0} EXP");
ph.Days[^1].Date = DateTime.Today.AddDays(-3);
stats["P5L"] = (1.0, N("P5L"), 5, Ago(0));
stats["P11L"] = (0.85, 40, 1, Ago(0));
stats["P12R"] = (1.0, N("P12R"), 2, Ago(0));
Profile(stats);
Wait(vm.LoadProfileAsync());
ph = vm.ProfileHistory!;
Check(ph.Days.Count == 3 && ph.Days[^1].FullCombos == 2, $"history today: {ph.Days[^1].Charts.Count} charts, {ph.Days[^1].FullCombos} new FCs, +{ph.Days[^1].Exp:0} EXP");
vm.SetMastery(R("P3L"), 0.97);   // fixing a 100%-bug chart by hand: today, marked typed
ph = vm.ProfileHistory!;
Check(ph.Days[^1].Charts.Any(c => c.Typed), "typed mastery shows in today's history");
Check(File.Exists(Path.Combine(home, ".local/share/RS14Ranker/history.json")), "history.json written");
// R73: past gains follow the current model (here: an old value is put back as if from an earlier model).
var oldGain = ph.Days[1].Charts[0];
oldGain.ExpGained = 1;
Wait(vm.LoadProfileAsync());
ph = vm.ProfileHistory!;
var g0 = ph.Days[1].Charts.First(c => c.Key == oldGain.Key);
RsDiff.Core.Library.LibraryEntry EntryOf(RsDiff.Core.Library.ChartGain c) =>
    rows.Where(r => $"{r.Artist} – {r.Title}" == c.Name && r.PathKind == c.Path && r.Progress != null).OrderByDescending(r => r.Progress!.Exp).First().Entry;
var e0 = EntryOf(g0);
Console.WriteLine($"   repriced {g0.Name}: {g0.ExpGained:0.00} (FC EXP {e0.FcExp:0.00})");
Check(Math.Abs(g0.ExpGained - RsDiff.Core.Library.ProfileHistory.GainExp(g0, e0.Difficulty, e0.FcExp)) < 1e-6 && g0.ExpGained > 1, "R73 old gain's EXP follows the current model");
Check(ph.Days.Skip(1).All(d => d.Charts.All(c => Math.Abs(c.ExpGained - RsDiff.Core.Library.ProfileHistory.GainExp(c, EntryOf(c).Difficulty, EntryOf(c).FcExp)) < 1e-6)),
      "R73 every gain matches the current model");
Check(window.FindControl<Button>("ProgressButton")!.Content as string == "Progress…", "Progress button shows no numbers");

// R74: two new full combos one after another while the app runs, read only through the file watcher (like the game
// saving after each song).
{
    var fresh = rows.Where(r => r.Progress == null && !r.Entry.Deleted && r.Entry.Notes > 0 && !stats.ContainsKey(r.Entry.PersistentId))
        .Select(r => r.Entry.PersistentId).Distinct().Take(2).ToList();
    int before = vm.ProfileHistory!.Days[^1].Charts.Count;
    Console.WriteLine($"   fresh: {string.Join(", ", fresh)}; before {before}; recorded {vm.ProfileHistory.Recorded:HH:mm:ss.fff}");
    foreach (var pid in fresh)
    {
        System.Threading.Thread.Sleep(1100);
        Console.WriteLine($"   before {pid}: in Last {vm.ProfileHistory!.Last.Values.Any(v => v.Name == $"{R(pid).Artist} – {R(pid).Title}" && v.Path == R(pid).PathKind)}; last={R(pid).LastPlayed?.ToString("o")}; progress={R(pid).Progress != null}");
        stats[pid] = (1.0, N(pid), 1, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        Profile(stats);
        Wait(vm.LoadProfileAsync());
        Console.WriteLine($"   after {pid} ({R(pid).Artist} – {R(pid).Title} {R(pid).PathKind}): today {vm.ProfileHistory!.Days[^1].Charts.Count} charts [{string.Join("; ", vm.ProfileHistory.Days[^1].Charts.Select(c => c.Name + " " + c.Path))}]; recorded {vm.ProfileHistory.Recorded:HH:mm:ss.fff}; row progress {R(pid).Progress?.Mastery} raw '{R(pid).Progress?.LastPlayed}' parse {RsDiff.Core.Profile.ProfileDates.Parse(R(pid).Progress?.LastPlayed):yyyy-MM-dd HH:mm:ss} culture {System.Globalization.CultureInfo.CurrentCulture.Name} last {R(pid).LastPlayed?.ToString("o")}; in Last {vm.ProfileHistory.Last.Values.Any(v => v.Name == $"{R(pid).Artist} – {R(pid).Title}" && v.Path == R(pid).PathKind)}");
    }
    Check(vm.ProfileHistory!.Days[^1].Charts.Count == before + fresh.Count, $"R74 both new full combos recorded ({fresh.Count})");
    Check(fresh.All(pid => R(pid).LastPlayed is { } lp && lp.TimeOfDay.TotalSeconds > 0), "R74 Last played keeps its time after the table shows it");
}

{
    var days = vm.ProfileHistory!.Days;
    Check(days.Zip(days.Skip(1)).All(p => p.Second.TracksBefore.All(kv => p.First.Tracks[kv.Key].Level == kv.Value.Level)),
          "R77 each day starts at the level the day before ended");
    Check(days[^1].Tracks["Rocksmith"].Level == vm.Overall.Level && days[^1].Tracks["Bass"].Level == vm.Bass.Level, "R77 the last day ends at today's levels");
}

// F9: views.
vm.OnlyBroken = false;
vm.ShowBass = false;
vm.MinMastery = 95;
vm.Search = "song";
Settle();
vm.SaveView("Near FC");
vm.ResetFilters();
vm.Search = "";
Settle();
Check(vm.ActiveFilterCount == 0 && vm.ShowBass, "Q2 reset filters");
vm.ApplyView(vm.Views.First(v => v.Name == "Near FC"));
Settle();
Check(!vm.ShowBass && vm.MinMastery == 95 && vm.Search == "song", "F9 view applied");
var settingsJson = File.ReadAllText(Path.Combine(home, ".local/share/RS14Ranker/settings.json"));
Check(settingsJson.Contains("Near FC"), "view saved in settings.json");
vm.ResetFilters();
vm.Search = "";
Settle();

// Q7: export in the background.
string xlsx = Path.Combine(home, "out.xlsx");
var exp = vm.ExportAsync(xlsx);
Check(vm.IsExporting, "export runs in the background");
Wait(exp);
Check(File.Exists(xlsx) && !vm.IsBusy, "export done: " + vm.Status);

// R67: the × on the Filters button resets the filters with a real mouse click, without opening/closing the panel.
vm.FiltersOpen = false;
vm.MinMastery = 50;
vm.Search = "song";
vm.FlushPendingFilter();
Settle(); Settle();
var fx = window.FindControl<Button>("FiltersClear")!;
var sx = window.FindControl<Button>("SearchClear")!;
Check(fx.IsVisible && sx.IsVisible, $"× shown on the Filters button and in the search box ({fx.IsVisible}/{sx.IsVisible}, count {vm.ActiveFilterCount}, has {vm.HasActiveFilters}, open {vm.FiltersOpen})");
window.CaptureRenderedFrame()?.Save(Path.Combine(shots, "toolbar-x.png"));
foreach (var b in new[] { fx, sx })
{
    var path = b.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().FirstOrDefault();
    Console.WriteLine($"   {b.Name}: path {(path == null ? "none" : $"stroke {path.Stroke} bounds {path.Bounds} visible {path.IsEffectivelyVisible}")} parentCP fg {b.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().FirstOrDefault()?.Foreground}");
}
var fxCenter = fx.TranslatePoint(new Point(fx.Bounds.Width / 2, fx.Bounds.Height / 2), window)!.Value;
window.MouseMove(fxCenter);
Settle();
window.CaptureRenderedFrame()?.Save(Path.Combine(shots, "toolbar-x-hover.png"));
window.MouseDown(fxCenter, MouseButton.Left);
window.MouseUp(fxCenter, MouseButton.Left);
Settle(); Settle();
Check(vm.MinMastery == 0 && vm.ActiveFilterCount == 0 && vm.Search == "song", "× reset the filters, search kept");
Check(!vm.FiltersOpen, "× didn't open the filters panel");
Check(!fx.IsVisible, "× hidden when no filter is on");
var fb = window.FindControl<ToggleButton>("FiltersButton")!;
var fbPoint = fb.TranslatePoint(new Point(8, fb.Bounds.Height / 2), window)!.Value;
window.MouseDown(fbPoint, MouseButton.Left);
window.MouseUp(fbPoint, MouseButton.Left);
Settle();
Check(vm.FiltersOpen, "clicking the Filters text still opens the panel");
vm.FiltersOpen = false;
var sxCenter = sx.TranslatePoint(new Point(sx.Bounds.Width / 2, sx.Bounds.Height / 2), window)!.Value;
var box = window.FindControl<TextBox>("SearchBox")!;
var boxTop = box.TranslatePoint(new Point(0, 0), window)!.Value;
Console.WriteLine($"   search box y {boxTop.Y:0.0}..{boxTop.Y + box.Bounds.Height:0.0}, × center y {sxCenter.Y:0.0}");
Check(Math.Abs(sxCenter.Y - (boxTop.Y + box.Bounds.Height / 2)) < 1.5, "search × centred vertically");
window.MouseDown(sxCenter, MouseButton.Left);
window.MouseUp(sxCenter, MouseButton.Left);
Settle();
Check(vm.Search == "", "search × clears the search");
Settle();

// ---------- Screenshots ----------
vm.FiltersOpen = true;
vm.Selected = R("Q1L");
Settle();
Settle();
window.CaptureRenderedFrame()?.Save(Path.Combine(shots, "main.png"));
var progressButton = window.FindControl<Button>("ProgressButton")!;
progressButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
Settle();
var pw = (Window)window.OwnedWindows.First(w => w.Title?.StartsWith("Progress") == true);
Settle();
pw.CaptureRenderedFrame()?.Save(Path.Combine(shots, "progress-overview.png"));
var tabs = (TabControl)pw.Content!;
tabs.SelectedIndex = 1;
Settle();
pw.CaptureRenderedFrame()?.Save(Path.Combine(shots, "progress-history.png"));
pw.Close();
window.Close();
Settle();
var s = File.ReadAllText(Path.Combine(home, ".local/share/RS14Ranker/settings.json"));
Check(s.Contains("\"DetailWidth\":400") || s.Contains("\"DetailWidth\""), "Q9 window placement saved");

// ---------- R81: the 14 bugs of the December 2026 review ----------
{
    string data = Path.Combine(home, ".local/share/RS14Ranker"), song2 = Path.Combine(songs, "A_p.psarc");
    string D(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ss");
    var ago = DateTime.Now.AddDays(-30);
    var st = new Dictionary<string, (double M, int S, int P, string D)>();
    MainViewModel v = vm;
    void Fresh()
    {
        foreach (var d in new[] { data, songs }) { if (Directory.Exists(d)) Directory.Delete(d, true); }
        Directory.CreateDirectory(songs);
        st.Clear();
    }
    void Start() { v = new MainViewModel(); Wait(v.InitializeAsync()); }
    void Read() { Profile(st); Wait(v.LoadProfileAsync()); }
    void Add() { Profile(st); Start(); Wait(v.AddPathsAsync([songs])); }
    RowViewModel? O(string pid) => v.AllRows.FirstOrDefault(r => r.Entry.PersistentId == pid);
    bool Same(double a, double b) => Math.Abs(a - b) < 0.01;
    void Later(string file, int minutes) => File.SetLastWriteTimeUtc(Path.Combine(songs, file), DateTime.UtcNow.AddMinutes(minutes));
    List<RsDiff.Core.Library.ChartGain> Gains() => v.ProfileHistory!.Days.SelectMany(d => d.Charts).ToList();

    // 1: a deleted chart with progress survives a start without a profile, and another profile.
    Fresh();
    st["AL"] = (0.95, 50, 5, D(ago)); st["BL"] = (0.9, 50, 5, D(ago));
    Song("A_p.psarc", "A", "Alpha", 1, [("Lead", "AL", 1)]);
    Song("B_p.psarc", "B", "Beta", 1, [("Lead", "BL", 2)]);
    Add();
    File.Delete(Path.Combine(songs, "B_p.psarc"));
    Wait(v.RefreshAsync());
    double both = v.Lead.Exp;
    File.Move(profile, profile + ".x");
    Start();
    Check(v.SelectedProfile is null && O("BL") is { Entry.Deleted: true }, "R81-1 start without a profile keeps the deleted chart");
    File.Move(profile + ".x", profile);
    Start();
    Check(Same(v.Lead.Exp, both), "R81-1 its EXP is back with the profile");
    string other = Path.Combine(remote, "FFFF_PRFLDB");
    var mine = File.ReadAllBytes(profile);
    Profile([]);
    File.Move(profile, other);
    File.WriteAllBytes(profile, mine);
    Start();
    v.SelectedProfile = v.Profiles.First(p => p.File == other);
    Wait(v.LoadProfileAsync());
    Wait(v.RefreshAsync());
    v.SelectedProfile = v.Profiles.First(p => p.File == profile);
    Wait(v.LoadProfileAsync());
    Check(Same(v.Lead.Exp, both), "R81-1 another profile in between doesn't drop it either");
    File.Delete(other);

    // 3: an unreadable library is reported and kept.
    File.WriteAllText(Path.Combine(data, "library.json"), "{ broken");
    Start();
    Check(v.Errors.Contains("Couldn't read your saved library") && Directory.GetFiles(data, "library.json.unreadable-*").Length == 1, "R81-3 unreadable library.json: message and copy");

    // 2: overwritten in place with other notes and ids, twice; survives a restart; goes when the old chart is back.
    Fresh();
    st["AL"] = (0.95, 50, 5, D(ago));
    Song("A_p.psarc", "A", "Alpha", 1, [("Lead", "AL", 1)]);
    Add();
    double old = v.Lead.Exp;
    var firstVersion = File.ReadAllBytes(song2);
    O("AL")!.Tags = "keep me";
    Song("A_p.psarc", "A", "Alpha", 2, [("Lead", "AL2", 98)]); Later("A_p.psarc", 5);
    Wait(v.RefreshAsync());
    Check(old > 0 && Same(v.Lead.Exp, old) && O("AL2")!.Tags == "keep me", $"R81-2 replaced chart keeps its EXP ({old:0} → {v.Lead.Exp:0})");
    Song("A_p.psarc", "A", "Alpha", 3, [("Lead", "AL3", 99)]); Later("A_p.psarc", 9);
    Wait(v.RefreshAsync());
    Start();
    Check(Same(v.Lead.Exp, old) && O("AL") is { Entry: { Replaced: true, Deleted: true } } && O("AL2") is null && O("AL3") is { Entry.Deleted: false },
        "R81-2 after another update and a restart too; an unplayed old chart goes");
    Check(v.Status.Contains("nothing new"), "R81-2 the file isn't analyzed again at every start: " + v.Status);
    File.WriteAllBytes(song2, firstVersion); Later("A_p.psarc", 12);
    Wait(v.RefreshAsync());
    Check(v.AllRows.Count == 1 && O("AL") is { Entry.Deleted: false } && Same(v.Lead.Exp, old), "R81-2 the first version put back: one live chart");

    // 5: typed masteries undone.
    Fresh();
    st["AL"] = (0.90, 50, 5, D(ago)); st["CL"] = (1.0, 5, 5, D(ago));   // Gamma: 100% bug
    Song("A_p.psarc", "A", "Alpha", 1, [("Lead", "AL", 1)]);
    Song("B_p.psarc", "B", "Beta", 1, [("Lead", "BL", 2)]);
    Song("C_p.psarc", "C", "Gamma", 1, [("Lead", "CL", 3)]);
    Add();
    double startExp = v.Lead.Exp;
    foreach (var pid in new[] { "AL", "BL", "CL" }) v.SetMastery(O(pid)!, 1.0);
    Check(Gains().Count == 3 && Gains().All(g => g.NewFullCombo), "R81-5 three typed full combos logged");
    v.SetMastery(O("CL")!, 0.96);
    Check(Gains().Single(g => g.Name.Contains("Gamma")) is { NewFullCombo: false } g96 && Same(g96.MasteryAfter, 0.96)
        && Same(g96.ExpGained, O("CL")!.Exp!.Value), "R81-5 a typed value corrected downwards corrects its gain");
    for (int i = 0; i < 4; i++) v.Undo();
    Check(Gains().Count == 0 && v.ProfileHistory!.Days.Count == 1 && Same(v.ProfileHistory.Days[0].Tracks["Lead"].Exp, startExp), "R81-5 undone: no gains left, start level right");
    v.SetMastery(O("AL")!, 0.8);
    v.Undo();
    Check(Gains().Count == 0, "R81-5 typed lower and undone isn't a gain");
    v.SetMastery(O("AL")!, 1.0); v.Undo(); v.Redo();
    Check(Gains().Count == 1, "R81-5 redo logs it again, once");
    v.Undo();
    System.Threading.Thread.Sleep(1100);
    st["BL"] = (1.0, O("BL")!.Notes, 3, D(DateTime.Now));
    Read();
    Check(Gains() is [{ NewFullCombo: true, Typed: false }], "R81-5 the real full combo later is logged");

    // 6: first plays of a new file, together with a better old chart, both before the app was started.
    Fresh();
    st["AL"] = (0.90, 50, 5, D(ago));
    Song("A_p.psarc", "A", "Alpha", 1, [("Lead", "AL", 1)]);
    Add();
    v.ProfileHistory!.Recorded = v.ProfileHistory.Days[0].Updated = DateTime.Now.AddDays(-1);
    v.ProfileHistory.Days[0].Date = DateTime.Today.AddDays(-1);
    v.History.Save();
    Song("N_p.psarc", "N", "New", 1, [("Lead", "NL", 5)]);
    Song("P_p.psarc", "P", "Past", 1, [("Lead", "PL", 6)]);
    st["AL"] = (0.95, 60, 6, D(DateTime.Now.AddHours(-1))); st["NL"] = (0.97, 100, 2, D(DateTime.Now.AddHours(-1))); st["PL"] = (0.97, 100, 2, D(ago));
    Profile(st);
    Start();
    Check(Gains().Select(g => g.Name).Order().SequenceEqual(["A – Alpha", "N – New"]), "R81-6 the new song's first plays are logged, old plays aren't: " + string.Join(", ", Gains().Select(g => g.Name)));
    Start();
    Check(Gains().Count == 2, "R81-6 and only once");

    // 7: two bonus leads in one CDLC are two charts; an update keeps them apart.
    Fresh();
    Song("A_v1_p.psarc", "A", "Alpha", 1, [("Lead", "AL", 1), ("Bonus Lead 1", "B1", 2), ("Bonus Lead 2", "B2", 3)]);
    Add();
    foreach (var r in v.AllRows) st[r.Entry.PersistentId] = (1.0, r.Notes, 1, D(ago));
    Read();
    double sum = v.AllRows.Sum(r => r.Exp ?? 0);
    Check(v.Lead.FullCombos == 3 && Same(v.Lead.Exp, sum) && v.AllRows.All(r => r.ExpCounted), "R81-7 two bonus leads both count");
    Song("A_v2_p.psarc", "A", "Alpha", 2, [("Lead", "XL", 1), ("Bonus Lead 1", "X1", 2), ("Bonus Lead 2", "X2", 33)]);
    Wait(v.RefreshAsync());
    Check(v.Lead.FullCombos == 3 && Same(v.Lead.Exp, sum) && v.AllRows.Count(r => r.IsOldVersion) == 3, "R81-7 a newer version doesn't count them twice");

    // 8, 9: masteries as shown.
    st["AL"] = (0.99994, 10, 3, D(ago)); st["B1"] = (0.9996, O("B1")!.Notes, 1, D(ago));
    Read();
    v.MaxMastery = 99.99; v.FlushPendingFilter();
    Check(v.Rows.Any(r => r.Entry.PersistentId == "AL") && v.Rows.All(r => r.Progress?.FullCombo != true), "R81-9 up to 99.99 %: 99.994 % shown, full combos hidden");
    v.MaxMastery = 100; v.MinMastery = 100; v.FlushPendingFilter();
    Check(v.Rows.Count > 0 && v.Rows.All(r => r.Progress!.FullCombo), "R81-9 at 100 %: full combos");
    v.ResetFilters();
    int low = Enumerable.Range(0, 10001).Count(i => { MainViewModel.TryParseMastery((i / 100.0).ToString("0.00"), out var m); return (int)Math.Round(RsDiff.Core.Library.Progress.Shown(m!.Value) * 10000) != i; });
    Check(low == 0 && RsDiff.Core.Library.Progress.Shown(0.99996) == 0.9999, "R81-8 every two-decimal mastery shows as typed");

    // 10, 11
    Fresh();
    Song("A_v1_p.psarc", "A", "Alpha", 1, [("Lead", "AL", 1)]);
    Add();
    O("AL")!.Tags = "todo";
    Song("A_v2_p.psarc", "A", "Alpha", 2, [("Lead", "AL2", 9)]);
    Wait(v.RefreshAsync());
    bool carried = O("AL2")!.Tags == "todo";
    O("AL2")!.Tags = "";
    Later("A_v2_p.psarc", 9);
    Wait(v.RefreshAsync());
    Check(carried && O("AL2")!.Tags == "", "R81-10 tags carried to v2 once; cleared ones stay cleared");
    Later("A_v2_p.psarc", 19);
    var scan = v.RefreshAsync();
    v.Clear();
    Check(v.StatusIsError, "R81-11 Clear library refused while loading");
    Wait(scan);
    Check(v.AllRows.Count == 2 && v.LibraryRoots.Count == 1, "R81-11 library whole after it");
    v.Clear();
    Check(v.AllRows.Count == 0 && v.LibraryRoots.Count == 0, "R81-11 and cleared when idle");

    // 14
    Check(MainViewModel.TryParseTick("DOĞRU", out var on) && on && MainViewModel.TryParseTick("YANLIŞ", out on) && !on && !MainViewModel.TryParseTick("maybe", out _), "R81-14 Turkish ticks");
    var slider = new RsDiff.App.Controls.RangeSlider { Maximum = 100, UpperValue = 100, Step = 1, Width = 300 };
    var elsewhere = new Border { Height = 100, Width = 300, Background = Avalonia.Media.Brushes.Black };
    var sw = new Window { Width = 320, Height = 200, Content = new StackPanel { Children = { slider, elsewhere } } };
    IPointer? pointer = null;
    slider.PointerPressed += (_, e) => pointer = e.Pointer;
    sw.Show();
    Settle();
    var at = slider.TranslatePoint(new Point(60, 11), sw)!.Value;
    sw.MouseDown(at, MouseButton.Left);
    double pressed = slider.LowerValue;
    pointer!.Capture(elsewhere);   // what a window switch does
    pointer.Capture(null);
    sw.MouseMove(at + new Point(60, 0));
    Check(pressed > 0 && slider.LowerValue == pressed, "R81-14 slider lets go when the pointer is taken away");
    sw.Close();
    Check(new MainWindow { DataContext = v }.Title == $"RS14Ranker v{typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}", "R81-13 full version in the title");
}
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures;
