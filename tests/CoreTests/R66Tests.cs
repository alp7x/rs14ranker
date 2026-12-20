using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Export;
using RsDiff.Core.Formats;
using RsDiff.Core.Library;
using RsDiff.Core.Profile;

namespace CoreTests;

public class R66Tests
{
    private static string TempDir()
    {
        string d = Path.Combine(Path.GetTempPath(), "rs66-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    // ---------- Progress (B11, B12, B13) ----------

    [Fact]
    public void FullComboAt9996_EarnsWholeFcExp()
    {
        var e = new LibraryEntry { Difficulty = 1.5, FcExp = 1000, Notes = 200 };
        var p = Progress.For(e, new ArrangementStats(0.9996, 200, 3, ""))!;
        Assert.True(p.FullCombo);
        Assert.Equal(1000, p.Exp, 6);
    }

    [Fact]
    public void NaNTypedMastery_IsIgnored()
    {
        var e = new LibraryEntry { Difficulty = 5, FcExp = 1000, Notes = 200 };
        var p = Progress.For(e, new ArrangementStats(0.8, 50, 3, ""), null, double.NaN)!;
        Assert.False(double.IsNaN(p.Exp));
        Assert.False(p.Edited);
        Assert.Equal(0, Progress.Exp(5, 1000, double.NaN));
    }

    [Fact]
    public void CarriedBrokenScore_DoesNotBeatValidScore()
    {
        var e = new LibraryEntry { Difficulty = 5, FcExp = 1000, Notes = 400 };
        var valid = new ArrangementStats(0.98, 400 - 10, 5, "");
        var broken = new ArrangementStats(1.0, 10, 2, "");
        Assert.False(Progress.IsBetter(e, valid, broken));
        Assert.True(Progress.IsBetter(e, broken, valid));
        Assert.True(Progress.IsBetter(e, null, broken));
        // A real full combo still beats a 98 %.
        Assert.True(Progress.IsBetter(e, valid, new ArrangementStats(1.0, 400, 1, "")));
    }

    // ---------- Saved data (B3, B17, B6) ----------

    [Fact]
    public void UserData_NullTags_KeepsTheRest()
    {
        string d = TempDir();
        string f = Path.Combine(d, "userdata.json");
        File.WriteAllText(f, "{\"Tags\":null,\"Mastery\":{\"ID1\":0.95}}");
        var u = UserData.Load(f);
        Assert.Null(u.LoadProblem);
        Assert.Equal(0.95, u.Mastery["id1"]);
    }

    [Fact]
    public void UserData_AfterUnreadableFile_SaveKeepsTheGoodBackup()
    {
        string d = TempDir();
        string f = Path.Combine(d, "userdata.json"), backup = Path.Combine(d, "userdata.backup.json");
        File.WriteAllText(backup, "{\"Mastery\":{\"A\":0.5}}");
        File.WriteAllText(f, "{ damaged");
        var u = UserData.Load(f);
        Assert.NotNull(u.LoadProblem);
        u.Save(f);
        Assert.Equal("{\"Mastery\":{\"A\":0.5}}", File.ReadAllText(backup));
        Assert.Single(Directory.GetFiles(d, "userdata.json.unreadable-*"));
    }

    [Fact]
    public void UserData_NaN_DoesNotBlockSaving()
    {
        string d = TempDir();
        string f = Path.Combine(d, "userdata.json");
        var u = new UserData();
        u.Mastery["X"] = double.NaN;
        u.Save(f);
        Assert.True(double.IsNaN(UserData.Load(f).Mastery["X"]));
    }

    [Fact]
    public void LibraryStore_NullLists_KeepRootsAndAliases()
    {
        string d = TempDir();
        string f = Path.Combine(d, "library.json");
        File.WriteAllText(f, "{\"Roots\":[\"C:\\\\Songs\"],\"Entries\":null,\"Aliases\":{\"C1\":[\"P1\"]}}");
        var s = LibraryStore.Load(f);
        Assert.Single(s.Roots);
        Assert.Empty(s.Entries);
        Assert.True(s.Aliases.ContainsKey("c1"));
        File.WriteAllText(f, "{\"Roots\":null,\"Entries\":[],\"Aliases\":{}}");
        Assert.NotNull(LibraryStore.Load(f).Roots);
    }

    [Fact]
    public void LibraryStore_NaNDifficulty_StillSaves()
    {
        string d = TempDir();
        string f = Path.Combine(d, "library.json");
        var s = new LibraryStore();
        s.Entries.Add(new LibraryEntry { File = "x.psarc", Difficulty = double.NaN });
        s.Save(f);
        Assert.Single(LibraryStore.Load(f).Entries);
    }

    [Fact]
    public void SafeFile_ReplacesWhileAnotherReaderHasItOpen()
    {
        string d = TempDir();
        string f = Path.Combine(d, "library.json");
        File.WriteAllText(f, "old");
        var t = Task.Run(() =>
        {
            using var h = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Thread.Sleep(300);
        });
        Thread.Sleep(50);
        SafeFile.WriteAllText(f, "new");
        t.Wait();
        Assert.Equal("new", File.ReadAllText(f));
    }

    // ---------- Backups (B7) ----------

    [Fact]
    public void RestoreArguments_AreNotStartupPaths()
    {
        Assert.Equal(["a.psarc"], Backups.WithoutRestoreArgs(["--restore-after", "1234", "a.psarc"]));
        Assert.Empty(Backups.WithoutRestoreArgs(["--restore-after", "1234"]));
        Assert.Contains("history.json", Backups.Files);
    }

    [Fact]
    public void Backup_IncludesHistory_AndRoundTrips()
    {
        string d = TempDir();
        File.WriteAllText(Path.Combine(d, "library.json"), "{}");
        File.WriteAllText(Path.Combine(d, "history.json"), "{}");
        string zip = Path.Combine(d, "b.zip");
        var files = Backups.Create(zip, "0.60.0", d);
        Assert.Contains("history.json", files);
        Assert.Contains("history.json", Backups.Read(zip).Files);
    }

    // ---------- Song files (B16, B18, B20, B21) ----------

    [Fact]
    public void Psarc_BadFile_IsNotLockedAfterwards()
    {
        string d = TempDir();
        string f = Path.Combine(d, "bad.psarc");
        File.WriteAllBytes(f, Encoding.ASCII.GetBytes("not a psarc at all, just text padding......"));
        Assert.Throws<PsarcException>(() => new Psarc(f));
        File.Delete(f);   // would fail on Windows if the file were still open
        Assert.False(File.Exists(f));
    }

    [Fact]
    public void Psarc_HugeBlockSize_IsAPsarcException()
    {
        var h = new byte[64];
        "PSAR"u8.CopyTo(h);
        "zlib"u8.CopyTo(h.AsSpan(8));
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(12), 32);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(16), 30);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(20), 0);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(24), 0xFFFFFFFF);
        Assert.Throws<PsarcException>(() => new Psarc(new MemoryStream(h)));
    }

    [Fact]
    public void Sng_TooShort_IsAnSngException()
    {
        var d = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(d, 0x4A);
        Assert.Throws<SngException>(() => Sng.Unpack(d));
    }

    [Fact]
    public void Sng_NegativeOrHugeCount_IsAnSngException()
    {
        var d = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(d, -5);
        Assert.Throws<SngException>(() => Sng.Parse(d));
        BinaryPrimitives.WriteInt32LittleEndian(d, int.MaxValue);
        Assert.Throws<SngException>(() => Sng.Parse(d));
    }

    [Fact]
    public void Dds_BadSize_IsInvalidData()
    {
        var d = new byte[200];
        "DDS "u8.CopyTo(d);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(12), 65536);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(16), 65536);
        Assert.Throws<InvalidDataException>(() => Dds.Decode(d));
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(12), -4);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(16), -4);
        Assert.Throws<InvalidDataException>(() => Dds.Decode(d));
    }

    private static Arrangement Simple()
    {
        var a = new Arrangement { Name = "Lead", Path = "Lead" };
        for (int i = 0; i < 40; i++)
            a.Events.Add(new Event { Time = 1 + i * 0.25, Notes = [new Note { Time = 1 + i * 0.25, String = i % 6, Fret = 3 + i % 4 }] });
        return a;
    }

    [Fact]
    public void Analyzer_DamagedNotes_DoNotCrashOrGiveNaN()
    {
        var an = new Analyzer();
        var a = Simple();
        a.Templates.Add(new ChordTemplate("x", [1, 1, 1, 1, 1, 1], [1, 1, 1, 1, 1, 1], false));
        a.HandShapes.Add(new HandShape(0, 0, 100, false));
        a.Events.Add(new Event { Time = 20, Notes = [new Note { Time = 20, String = -1, Fret = 2 }] });           // negative string
        a.Events.Add(new Event { Time = 21, ChordId = 0, Notes =                                                // one string twice
            [new Note { Time = 21, String = 0, Fret = 2 }, new Note { Time = 21, String = 0, Fret = 3 }, new Note { Time = 21, String = 1, Fret = 1 }] });
        a.Events.Add(new Event { Time = double.NaN, Notes = [new Note { Time = double.NaN, String = 1, Fret = 1 }] });
        var r = an.Analyze(a);
        Assert.True(double.IsFinite(r.Difficulty));
    }

    [Fact(Timeout = 10000)]
    public async Task Analyzer_HugeTremolo_DoesNotHang()
    {
        await Task.Run(() =>
        {
            var a = Simple();
            a.Events.Add(new Event { Time = 12, Notes = [new Note { Time = 12, String = 2, Fret = 5, Tech = Tech.Tremolo, Sustain = 1e9 }] });
            Assert.True(double.IsFinite(new Analyzer().Analyze(a).Difficulty));
        });
    }

    [Fact]
    public void ArrangementXml_EmptyMeasure_AndDtd()
    {
        string xml = """
            <?xml version="1.0"?>
            <!DOCTYPE song [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">]>
            <song><title>T</title><arrangement>Lead</arrangement>
              <ebeats><ebeat time="1.0" measure="" /><ebeat time="1.5" measure="1" /></ebeats>
              <levels><level difficulty="0"><notes><note time="1.0" string="0" fret="3" /></notes></level></levels>
            </song>
            """;
        var (arr, meta) = ArrangementXml.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        Assert.Equal(2, arr.Beats.Count);
        Assert.Equal("T", meta.Title);
    }

    // ---------- Export (B8, B9, B10, B22, B23, B25) ----------

    private static ExportRow Row(string artist, string path, string tuning, bool played, IReadOnlyDictionary<string, string>? custom = null, bool old = false)
    {
        var e = new LibraryEntry
        {
            File = $"/x/{artist}.psarc", Artist = artist, Title = "T", Path = path, PathKind = path, Tuning = tuning,
            Difficulty = 3, FcExp = 500, Notes = 300, Length = 180, Official = false, Version = "1",
        };
        var p = played ? new ArrangementProgress(1, true, 300, 2, "", 500) : null;
        return new ExportRow(e, p, Custom: custom, OldVersion: old);
    }

    [Fact]
    public void Csv_Defuses_Formulas_AndShowsOldVersion()
    {
        string d = TempDir();
        string f = Path.Combine(d, "x.csv");
        var rows = new[] { Row("=1+1", "Lead", "E Standard", false, old: true), Row("-M-", "Lead", "E Standard", false) };
        ResultExporter.WriteCsv(f, rows);
        string text = File.ReadAllText(f);
        Assert.Contains("'=1+1", text);
        Assert.Contains("'-M-", text);
        Assert.Contains("Old version", text);
    }

    /// <summary>Writes an XLSX with a Stats sheet; LibreOffice (if installed) recalculates it into values.</summary>
    private static string? Recalculate(string xlsx)
    {
        string? soffice = new[] { "/usr/bin/soffice", "/usr/bin/libreoffice" }.FirstOrDefault(File.Exists);
        if (soffice is null) return null;
        string outDir = Path.Combine(Path.GetDirectoryName(xlsx)!, "calc");
        Directory.CreateDirectory(outDir);
        var psi = new System.Diagnostics.ProcessStartInfo(soffice, ["--headless", "--calc", "--convert-to", "xlsx", "--outdir", outDir, xlsx])
            { RedirectStandardOutput = true, RedirectStandardError = true };
        psi.Environment["HOME"] = Path.GetDirectoryName(xlsx);
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit(120_000);
        string result = Path.Combine(outDir, Path.GetFileName(xlsx));
        return File.Exists(result) ? result : null;
    }

    [Fact]
    public void Stats_EmptySortValues_AreAllShownOnce_AndWildcardsAreLiteral()
    {
        string d = TempDir();
        string f = Path.Combine(d, "s.xlsx");
        var cols = ResultExporter.DefaultColumns.ToList();
        var own = new ExportColumn("Mood", x => x.Custom?.GetValueOrDefault("m"));
        cols.Add(own);
        // Lead in one tuning only; two bass-only tunings (no Lead value → empty sort keys); "*" and "Rock"/"rock" values.
        var rows = new List<ExportRow>
        {
            Row("A", "Lead", "E Standard", true, new Dictionary<string, string> { ["m"] = "*" }),
            Row("B", "Bass", "D Standard", true, new Dictionary<string, string> { ["m"] = "Rock" }),
            Row("C", "Bass", "C Standard", false, new Dictionary<string, string> { ["m"] = "rock" }),
            Row("D", "Rhythm", "B Standard", false, new Dictionary<string, string> { ["m"] = "Normal" }),
            Row("E", "Rhythm", "B Standard", true, new Dictionary<string, string> { ["m"] = "Normal" }),
        };
        ResultExporter.WriteXlsx(f, rows, null, cols);
        using (var wb = new XLWorkbook(f))
        {
            var ws = wb.Worksheet("Stats");
            // Full-combo rate by Tuning, sorted by the Lead column: three tunings have no Lead value.
            ws.Cell("D3").Value = "Full-combo rate";
            ws.Cell("I3").Value = "Lead";
            wb.Save();
        }
        var calc = Recalculate(f);
        Assert.NotNull(calc);   // LibreOffice recalculates the sheet
        using (var wb = new XLWorkbook(calc))
        {
            var ws = wb.Worksheet("Stats");
            var shown = Enumerable.Range(7, 6).Select(r => ws.Cell(r, 1).GetString()).Where(s => s.Length > 0).ToList();
            Assert.Equal(4, shown.Count);
            Assert.Equal(4, shown.Distinct().Count());   // was: one tuning twice, another hidden
            Assert.Equal("E Standard", shown[0]);
        }
        using (var wb = new XLWorkbook(f))
        {
            var ws = wb.Worksheet("Stats");
            ws.Cell("A3").Value = "Mood";
            ws.Cell("B3").Value = "(none)";
            ws.Cell("D3").Value = "Charts";
            ws.Cell("I3").Value = "List order";
            wb.Save();
        }
        calc = Recalculate(f)!;
        using (var wb = new XLWorkbook(calc))
        {
            var ws = wb.Worksheet("Stats");
            var map = Enumerable.Range(7, 6).Where(r => ws.Cell(r, 1).GetString().Length > 0)
                .ToDictionary(r => ws.Cell(r, 1).GetString(), r => ws.Cell(r, 2).GetDouble());
            Assert.Equal(3, map.Count);              // "Rock"/"rock" are one row
            Assert.Equal(1, map["*"]);                // was 5: "*" matched every chart
            Assert.Equal(2, map.First(kv => kv.Key.Equals("rock", StringComparison.OrdinalIgnoreCase)).Value);
            Assert.Equal(5, ws.Cell(6, 2).GetDouble());
        }
    }

    [Fact]
    public void Xlsx_ExportOverAnOpenFile_LeavesNoHalfFile()
    {
        string d = TempDir();
        string f = Path.Combine(d, "x.xlsx");
        ResultExporter.WriteXlsx(f, [Row("A", "Lead", "E Standard", true)]);
        Assert.True(File.Exists(f));
        Assert.Empty(Directory.GetFiles(d, "~*"));
        using var _ = new XLWorkbook(f);
    }

    // ---------- Progress history (F4) ----------

    private static Dictionary<string, TrackState> Tracks(int lead) => new() { ["Lead"] = new TrackState { Level = lead, Exp = lead * 1000 } };

    [Fact]
    public void History_StartsQuietly_ThenRecordsOnlyBetterScores()
    {
        var h = new ProgressHistory();
        var day1 = new DateTime(2026, 12, 1, 20, 0, 0);
        var charts = new List<ChartState>
        {
            new() { Key = "a", Name = "A – x", Path = "Lead", Mastery = 0.9, Exp = 400 },
            new() { Key = "b", Name = "B – y", Path = "Lead", Mastery = 0.5, Exp = 100, LastPlayed = day1.AddYears(-1) },
        };
        Assert.True(h.Record("p1", "Player", day1, charts, Tracks(40)));
        Assert.Single(h.Profiles["p1"].Days);
        Assert.True(h.Profiles["p1"].Days[0].Start);
        // Nothing better: nothing written.
        Assert.False(h.Record("p1", "Player", day1.AddHours(1), charts, Tracks(40)));
        // Next day: A becomes a full combo; B's EXP drops (model change) without a better score: no gain for B.
        var day2 = day1.AddDays(1);
        var charts2 = new List<ChartState>
        {
            new() { Key = "a", Name = "A – x", Path = "Lead", Mastery = 1, Exp = 500, FullCombo = true },
            new() { Key = "b", Name = "B – y", Path = "Lead", Mastery = 0.5, Exp = 80 },
            // A chart seen for the first time, played long ago (a newly added folder): not today's progress.
            new() { Key = "c", Name = "C – z", Path = "Lead", Mastery = 0.7, Exp = 50, LastPlayed = day1.AddYears(-2) },
            // ...and one played just now.
            new() { Key = "d", Name = "D – w", Path = "Lead", Mastery = 0.6, Exp = 30, LastPlayed = day2 },
        };
        Assert.True(h.Record("p1", "Player", day2, charts2, Tracks(41)));
        var day = h.Profiles["p1"].Days[^1];
        Assert.False(day.Start);
        Assert.Equal(2, day.Charts.Count);
        Assert.Equal(130, day.Exp, 6);
        Assert.Equal(1, day.FullCombos);
        Assert.Equal(40, day.TracksBefore["Lead"].Level);
        Assert.Equal(41, day.Tracks["Lead"].Level);
        // Later the same day: B gets better; merged into the same day.
        charts2[1] = new() { Key = "b", Name = "B – y", Path = "Lead", Mastery = 0.8, Exp = 200 };
        Assert.True(h.Record("p1", "Player", day2.AddHours(2), charts2, Tracks(41)));
        Assert.Equal(2, h.Profiles["p1"].Days.Count);
        Assert.Equal(3, h.Profiles["p1"].Days[^1].Charts.Count);
        Assert.Equal((250.0, 1, 3), h.Profiles["p1"].Since(day2));

        // Round trip through the file.
        string dir = TempDir();
        string f = Path.Combine(dir, "history.json");
        h.Save(f);
        var back = ProgressHistory.Load(f);
        Assert.Equal(250, back.Profiles["P1"].Since(day2).Exp, 6);
        // A damaged file starts again (kept aside).
        File.WriteAllText(f, "{ nope");
        Assert.Empty(ProgressHistory.Load(f).Profiles);
        Assert.Single(Directory.GetFiles(dir, "history.json.unreadable-*"));
    }

    // ---------- Culture ----------

    [Fact]
    public void StatsFormulas_SameUnderTurkish()
    {
        string d = TempDir();
        string Write(string culture)
        {
            var old = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            try
            {
                string f = Path.Combine(d, culture + ".xlsx");
                ResultExporter.WriteXlsx(f, [Row("A", "Lead", "E Standard", true), Row("B", "Bass", "D Standard", false)]);
                using var wb = new XLWorkbook(f);
                return string.Join("\n", wb.Worksheet("Stats").CellsUsed().Select(c => c.Address + "=" + c.FormulaA1));
            }
            finally { CultureInfo.CurrentCulture = old; }
        }
        Assert.Equal(Write(""), Write("tr-TR"));
    }
}
