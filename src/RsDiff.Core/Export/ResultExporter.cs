using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using RsDiff.Core.Analysis;

namespace RsDiff.Core.Export;

/// <summary>One analysed arrangement together with its song, ready for display or export.</summary>
public sealed record ResultRow(Song Song, ArrangementResult Result)
{
    public Arrangement Arr => Result.Arrangement;
    public string Artist => Song.Artist;
    public string Title => Song.Title;
    public string Path => Arr.DisplayName;
    public string Tuning => (Arr.ChartedAs.Length > 0 ? Tunings.BassName(Arr.Tuning, Arr.StringCount, Arr.CentOffset)
        : Tunings.Name(Arr.Tuning, Arr.StringCount, Arr.CentOffset, bass: Arr.GamePath == "Bass")) + (Arr.Capo > 0 ? $" (capo {Arr.Capo})" : "");
    public string Type => Library.LibraryEntry.SourceOf(Song.SourceFile, Song.Official);
    public string Author => Song.Official == false ? (Song.Author.Length > 0 ? Song.Author : "unknown") : "";
    /// <summary>CDLC package version (toolkit.version, else the file name's _v1_2 part); empty for official songs.</summary>
    public string Version => Song.Official != false ? "" : Song.PackageVersion.Length > 0 ? Song.PackageVersion : VersionFromFileName(FileName);

    private static string VersionFromFileName(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(System.IO.Path.GetFileNameWithoutExtension(name),
            @"_v(\d+(?:_\d+)*)(?=_|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace('_', '.') : "";
    }
    public string FileName => System.IO.Path.GetFileName(Song.SourceFile);
    public double Length => Arr.SongLength;
}

/// <summary>Text that sorts by a number (R51): a tuning name is written to Excel as its place in the table's order,
/// shown as the name through the cell's number format, so sorting the column in Excel goes like the table. Copy and
/// CSV give the text.</summary>
public sealed record PitchText(string Text, double Key)
{
    public override string ToString() => Text;
}

/// <summary>One exported row: a library entry and, when a profile is loaded, the player's progress on it, plus what
/// the app adds (tags, last played, favourite, the player's own columns by id).</summary>
public sealed record ExportRow(Library.LibraryEntry E, Library.ArrangementProgress? P = null, string Tags = "",
    DateTime? LastPlayed = null, bool Favorite = false, IReadOnlyDictionary<string, string>? Custom = null,
    string? PathOverride = null, bool OldVersion = false)
{
    /// <summary>Deleted / Disabled / Old version, like the table's Status column.</summary>
    public string StatusText => string.Join(" · ", new[] { E.FileStatus, OldVersion ? "Old version" : "" }.Where(t => t.Length > 0));
    /// <summary>Lead / Rhythm / Bass, the player's choice first.</summary>
    public string Kind => PathOverride ?? E.PathKind;
    /// <summary>The path as shown in the table ("Bonus Rhythm", or with the player's choice "Bonus Bass").</summary>
    public string PathText => PathOverride is null ? E.Path : Library.LibraryEntry.PathWithKind(E.Path, E.PathKind, PathOverride);
}

/// <summary>One exported column: header, value of a row, an Excel number format, and how the sheet shows it like the
/// table does (R50): text columns left-aligned and at most MaxWidth wide (longer values wrap), the rest centred; Tick
/// columns hold TRUE/FALSE shown as Excel's own cell checkboxes.</summary>
public sealed record ExportColumn(string Header, Func<ExportRow, object?> Value, string? NumberFormat = null,
    bool Left = false, double MaxWidth = 45, bool Tick = false);

/// <summary>One level line of the Progress sheet.</summary>
public sealed record TrackSummary(string Track, int Level, double Exp, int FullCombos, double Level100, double ExpToNext);

/// <summary>The player's progress for the Progress sheet. AllPlayed: every played arrangement in the library
/// (not only the exported rows), for the per-path stats and hardest full combos.</summary>
/// AllCharts: every chart in the library that can be played (not deleted or disabled), each once, for the time totals.
public sealed record ProgressSummary(string Profile, IReadOnlyList<TrackSummary> Tracks, IReadOnlyList<ExportRow> AllPlayed,
    IReadOnlyList<ExportRow>? AllCharts = null);

public static class ResultExporter
{
    /// <summary>Every column the export knows, by the table's header names (the app exports the table's shown
    /// columns in its order; the CLI uses <see cref="DefaultColumns"/>).</summary>
    private static readonly Dictionary<string, ExportColumn> Catalogue = new ExportColumn[]
    {
        new("Artist", x => x.E.Artist, Left: true, MaxWidth: 30), new("Title", x => x.E.Title, Left: true, MaxWidth: 40),
        new("Path", x => x.PathText, Left: true, MaxWidth: 24),
        new("Tags", x => x.Tags.Length > 0 ? x.Tags : null, Left: true, MaxWidth: 30), new("Source", x => x.E.Source),
        new("Tuning", x => TuningValue(x.E.Tuning), Left: true, MaxWidth: 26),
        // A real time (R50): sums and averages work in Excel. Whole seconds, like the table shows it.
        new("Notes", x => x.E.Notes), new("Ignored", x => x.E.Ignored), new("Length", x => Duration(x.E.Length), TimeFormat),
        new("Year", x => x.E.Year == 0 ? null : x.E.Year), new("Album", x => x.E.Album.Length > 0 ? x.E.Album : null, Left: true, MaxWidth: 30),
        new("Difficulty", x => Math.Round(x.E.Difficulty, 2), "0.00"), new("FC EXP", x => Math.Round(x.E.FcExp), "#,##0"),
        new("Mastery", x => x.P is { } p ? Math.Floor(p.Mastery * 10000) / 10000 : null, "0.00%"),
        new("FC", x => x.P is { FullCombo: true } ? "Yes" : x.P is { Broken: true } ? "100% bug" : null),
        new("EXP", x => x.P is { Exp: > 0 } q ? Math.Round(q.Exp) : null, "#,##0"),
        new("To gain", x => x.E.FcExp - (x.P?.Exp ?? 0) is >= 0.5 and var left ? Math.Round(left) : null, "#,##0"),
        new("Last played", x => x.LastPlayed, "yyyy-mm-dd"), new("♥", x => x.Favorite ? "♥" : null),
        new("Picking", x => Math.Round(x.E.Picking, 2), "0.00"), new("Fretting", x => Math.Round(x.E.Fretting, 2), "0.00"),
        new("Shifting", x => Math.Round(x.E.Shifting, 2), "0.00"), new("Chords", x => Math.Round(x.E.Chords, 2), "0.00"),
        new("Articulation", x => Math.Round(x.E.Technique, 2), "0.00"),
        new("RS diff", x => x.E.RsDifficulty is { } d ? Math.Round(d, 3) : null, "0.000"),
        new("Version", x => x.E.Version.Length > 0 ? x.E.Version : null),
        new("Author", x => x.E.Author.Length > 0 ? x.E.Author : null, Left: true, MaxWidth: 22),
        new("Status", x => x.StatusText.Length > 0 ? x.StatusText : null), new("File", x => x.E.FileName, Left: true),
    }.ToDictionary(c => c.Header);

    /// <summary>Minutes and seconds, no hours (a 65-minute total shows 65:00).</summary>
    public const string TimeFormat = "[m]:ss";
    /// <summary>Hours for the long totals of the Progress sheet.</summary>
    public const string LongTimeFormat = "[h]:mm:ss";

    /// <summary>A song length as a time value, in whole seconds like the table shows it.</summary>
    public static TimeSpan Duration(double seconds) => TimeSpan.FromSeconds(Math.Floor(Math.Max(0, seconds)));

    /// <summary>A tuning for the sheet: a number in the table's tuning order (Z–A in Excel = the table's first click),
    /// shown as its name. The number is set when the sheet is written.</summary>
    private static PitchText TuningValue(string name) => new(name, 0);

    /// <summary>A value as plain text (CSV, Ctrl+C): times as m:ss, ticks as ✓, tunings by name.</summary>
    public static string? Text(object? v) => v switch
    {
        PitchText p => p.Text,
        TimeSpan t => Analyzer.FormatTime(t.TotalSeconds),
        bool b => b ? "✓" : "",
        _ => null,
    };

    /// <summary>The sheet with the table's rows (R50: was "Difficulty", but it holds the whole table).</summary>
    public const string SheetName = "Library";

    /// <summary>A built-in column by its table header (null if unknown).</summary>
    public static ExportColumn? Column(string header) => Catalogue.GetValueOrDefault(header);

    /// <summary>Song details on the left, the difficulty numbers and progress on the right, Rocksmith's rating and the file last.</summary>
    public static IReadOnlyList<ExportColumn> DefaultColumns { get; } =
    [
        .. new[] { "Artist", "Title", "Path", "Tags", "Source", "Tuning", "Notes", "Ignored", "Length", "Year", "Album",
            "Difficulty", "FC EXP", "Mastery", "FC", "EXP", "Picking", "Fretting", "Shifting", "Chords", "Articulation",
            "RS diff", "Version", "Author", "Status", "File" }.Select(h => Catalogue[h]),
    ];

    public static void WriteCsv(string path, IEnumerable<ResultRow> rows) =>
        WriteCsv(path, rows.Select(r => new ExportRow(Library.LibraryEntry.From(r, 0, ""))));

    public static void WriteXlsx(string path, IEnumerable<ResultRow> rows) =>
        WriteXlsx(path, rows.Select(r => new ExportRow(Library.LibraryEntry.From(r, 0, ""))));

    public static void WriteCsv(string path, IEnumerable<ExportRow> rows, IReadOnlyList<ExportColumn>? columns = null)
    {
        columns ??= DefaultColumns;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", columns.Select(c => Escape(c.Header))));
        foreach (var r in rows)
            sb.AppendLine(string.Join(",", columns.Select(c => c.Value(r) is var v ? Escape(Defuse(v, Format(v))) : "")));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true)); // BOM so Excel reads UTF-8

        static string Format(object? v) => v switch
        {
            null => "",
            TimeSpan or bool or PitchText => Text(v)!,
            double d => d.ToString(CultureInfo.InvariantCulture),
            DateTime t => t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => v.ToString() ?? "",
        };

        // Text from song files or the player's own columns that Excel would run as a formula when it opens the CSV
        // (=, +, -, @ at the start) gets a leading apostrophe (R66). Numbers stay as they are.
        static string Defuse(object? v, string s) =>
            v is string && s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + s : s;

        static string Escape(string s) =>
            s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    public static void WriteXlsx(string path, IEnumerable<ExportRow> rowsEnumerable, ProgressSummary? progress = null,
        IReadOnlyList<ExportColumn>? columns = null)
    {
        columns ??= DefaultColumns;
        var rows = rowsEnumerable.ToList();
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName);
        int n = Math.Max(1, columns.Count);

        for (int c = 0; c < columns.Count; c++) ws.Cell(1, c + 1).Value = columns[c].Header;
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < columns.Count; c++)
                ws.Cell(r + 2, c + 1).Value = columns[c].Value(rows[r]) switch
                {
                    null => Blank.Value,
                    bool b => b,
                    TimeSpan t => t,
                    PitchText p => p.Key,
                    double d => d,
                    int i => i,
                    DateTime t => t,
                    string s => s,
                    var o => o.ToString(),
                };

        var header = ws.Range(1, 1, 1, n);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#2B3A55");
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 22;
        ws.SheetView.FreezeRows(1);
        ws.SetTabColor(XLColor.FromHtml("#F07830"));   // R58: the app's colours — Lead orange (Progress green, Stats blue)

        // Pitch-sorted text shows its text through the cell's format (all four sections, so no minus sign shows).
        var shownLength = new Dictionary<int, int>();   // column → longest such text (Excel can't fit a format's text)
        for (int c = 0; c < columns.Count; c++)
        {
            var cells = Enumerable.Range(0, rows.Count).Select(r => (Row: r, Value: columns[c].Value(rows[r]) as PitchText))
                .Where(x => x.Value != null).ToList();
            if (cells.Count == 0) continue;
            // Each name's place in the table's order (R56: grouped by root note, so pitch alone isn't the order):
            // 0 for the first, −1 for the next … so Z→A in Excel equals the table's first click.
            var ordered = cells.Select(x => x.Value!.Text).Distinct().Order(Comparer<string>.Create(Tunings.Compare)).ToList();
            var value = ordered.Select((text, i) => (text, i)).ToDictionary(x => x.text, x => -(double)x.i);
            foreach (var (r, pt) in cells)
            {
                var cell = ws.Cell(r + 2, c + 1);
                cell.Value = value[pt!.Text];
                string q = "\"" + pt.Text.Replace("\"", "") + "\"";
                cell.Style.NumberFormat.Format = $"{q};{q};{q};{q}";
                shownLength[c] = Math.Max(shownLength.GetValueOrDefault(c), pt.Text.Length);
            }
        }

        int last = Math.Max(2, rows.Count + 1);
        int Col(string name) => columns.ToList().FindIndex(c => c.Header == name) + 1;   // 0 = not exported
        for (int c = 0; c < columns.Count; c++)
            if (columns[c].NumberFormat is { } f) ws.Range(2, c + 1, last, c + 1).Style.NumberFormat.Format = f;
        if (Col("Difficulty") > 0) ws.Column(Col("Difficulty")).Style.Font.Bold = true;
        if (Col("♥") > 0) ws.Range(2, Col("♥"), last, Col("♥")).Style.Font.FontColor = XLColor.FromHtml("#E0405A");
        // Mastery coloured like the table (R50): green full combo, red 100% bug (no EXP unless typed in).
        if (Col("Mastery") is > 0 and var mc)
            for (int r = 0; r < rows.Count; r++)
                if (rows[r].P is { } p && (p.FullCombo || p.Broken))
                {
                    var font = ws.Cell(r + 2, mc).Style.Font;
                    font.FontColor = XLColor.FromHtml(p.FullCombo ? "#1E9E3A" : "#D83030");
                    font.Bold = true;
                }

        if (rows.Count > 0)
        {
            if (Col("Difficulty") is > 0 and var dc)
                ws.Range(2, dc, last, dc).AddConditionalFormat().ColorScale()
                    .LowestValue(XLColor.FromHtml("#63BE7B")).Midpoint(XLCFContentType.Percentile, 50, XLColor.FromHtml("#FFEB84"))
                    .HighestValue(XLColor.FromHtml("#F8696B"));
            if (Col("FC EXP") is > 0 and var fc)
                ws.Range(2, fc, last, fc).AddConditionalFormat().DataBar(XLColor.FromHtml("#5B9BD5"), showBarOnly: false)
                    .LowestValue().HighestValue();
            ws.Range(1, 1, rows.Count + 1, n).SetAutoFilter();
        }
        LayOutColumns(ws, columns, rows.Count, shownLength);

        if (progress != null) WriteProgressSheet(wb, progress);
        if (rows.Count > 0) StatsSheet.Write(wb, rows, columns);   // R57: the player's own cross-tables
        // Written beside the target and moved over it when complete (R66): the checkbox step rewrites the file, and a
        // failure half-way must not leave a broken file, nor replace a good older export. A file open in Excel fails
        // at the move, with the old file untouched.
        string tmp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"~{Path.GetFileNameWithoutExtension(path)}.saving.xlsx");
        try
        {
            wb.SaveAs(tmp);
            if (rows.Count > 0 && columns.Any(c => c.Tick)) CellCheckboxes.Add(tmp);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(tmp); } catch (Exception) { /* nothing left to tidy */ }
        }
    }

    /// <summary>Alignment, widths and wrapping like the table (R50). Text columns are left-aligned, the rest centred,
    /// headers like their column. Each column fits its content but leaves room in the header for Excel's filter
    /// button (a centred header needs it on both sides to stay clear of it). Text longer than the column's MaxWidth
    /// wraps; the rows have no set height, so Excel sizes them to the wrapped text (and again after sorting).</summary>
    private static void LayOutColumns(IXLWorksheet ws, IReadOnlyList<ExportColumn> columns, int rowCount,
        IReadOnlyDictionary<int, int> shownLength)
    {
        int last = Math.Max(2, rowCount + 1);
        ws.Range(2, 1, last, Math.Max(1, columns.Count)).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        for (int c = 0; c < columns.Count; c++)
        {
            var def = columns[c];
            var col = ws.Column(c + 1);
            var align = def.Left ? XLAlignmentHorizontalValues.Left : XLAlignmentHorizontalValues.Center;
            ws.Cell(1, c + 1).Style.Alignment.Horizontal = align;
            var data = ws.Range(2, c + 1, last, c + 1);
            data.Style.Alignment.Horizontal = align;
            if (def.Left) data.Style.Alignment.Indent = 0;
            // The marker CellCheckboxes looks for (hiding formulas only matters on a protected sheet).
            if (def.Tick) data.Style.Protection.Hidden = true;

            // Bold header text is about one width unit per character; the filter button is ~2.2 wide, and a centred
            // header needs that room on both sides.
            double header = def.Header.Length * 1.0 + (def.Left ? 3.5 : 5.5);
            double content = 0;
            if (shownLength.TryGetValue(c, out int chars)) content = chars * 1.0 + 2;   // ~1 width unit per character
            else if (rowCount > 0 && !def.Tick)
            {
                col.AdjustToContents(2, Math.Min(rowCount + 1, 1000));
                content = col.Width + 1;
            }
            double width = Math.Max(header, content);
            // A number shown as text can't wrap (Excel would show ####): such a column is never capped.
            if (width > def.MaxWidth && content > def.MaxWidth && !shownLength.ContainsKey(c))
            {
                width = Math.Max(def.MaxWidth, header);
                data.Style.Alignment.WrapText = true;
            }
            col.Width = Math.Round(width, 1);
        }
    }

    /// <summary>Second sheet: levels per path, full combos and plays per path, hardest full combos.</summary>
    private static void WriteProgressSheet(XLWorkbook wb, ProgressSummary p)
    {
        var ws = wb.AddWorksheet("Progress");
        ws.SetTabColor(XLColor.FromHtml("#18C030"));   // the app's Rhythm green
        var head = XLColor.FromHtml("#1B2B47");
        void Header(int row, params string[] names)
        {
            for (int c = 0; c < names.Length; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = names[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontColor = XLColor.White;
                cell.Style.Fill.BackgroundColor = head;
            }
        }

        ws.Cell(1, 1).Value = $"Rocksmith progress · profile {p.Profile} · {DateTime.Now:yyyy-MM-dd HH:mm}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;

        var colours = new Dictionary<string, string>
        {
            ["Rocksmith"] = "#34507F", ["Guitar"] = "#7A4FD0", ["Lead"] = "#F07830", ["Rhythm"] = "#18A030", ["Bass"] = "#0090C0",
        };
        XLColor Colour(string track) => XLColor.FromHtml(colours.GetValueOrDefault(track, "#34507F"));
        // A 20-character text bar driven by a 0–1 share in another cell (a formula, so it follows edits).
        void Bar(int row, int col, string shareCell, string track)
        {
            var c = ws.Cell(row, col);
            c.FormulaA1 = $"REPT(\"█\",ROUND(MAX(0,MIN(1,{shareCell}))*20,0))&REPT(\"░\",20-ROUND(MAX(0,MIN(1,{shareCell}))*20,0))";
            c.Style.Font.FontName = "Consolas";
            c.Style.Font.FontColor = Colour(track);
        }
        void TrackCell(int row, string track)
        {
            ws.Cell(row, 1).Value = track;
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontColor = XLColor.White;
            ws.Cell(row, 1).Style.Fill.BackgroundColor = Colour(track);
        }

        // Levels
        Header(3, "Track", "Level", "Progress to next level", "", "EXP", "EXP to next level", "Full combos",
            "EXP for Level 100", "Progress to Level 100", "");
        int r = 4;
        foreach (var t in p.Tracks)
        {
            double share = t.Level >= 100 ? 1 : 1 - t.ExpToNext / Math.Max(1, ExpBetween(t));
            TrackCell(r, t.Track);
            ws.Cell(r, 2).Value = t.Level;
            ws.Cell(r, 2).Style.Font.FontSize = 16;
            ws.Cell(r, 2).Style.Font.Bold = true;
            ws.Cell(r, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Cell(r, 4).Value = Math.Clamp(share, 0, 1);
            Bar(r, 3, $"D{r}", t.Track);
            ws.Cell(r, 5).Value = Math.Round(t.Exp);
            ws.Cell(r, 6).Value = t.Level >= 100 ? Blank.Value : Math.Round(t.ExpToNext);
            ws.Cell(r, 7).Value = t.FullCombos;
            ws.Cell(r, 8).Value = Math.Round(t.Level100);
            ws.Cell(r, 10).FormulaA1 = $"IF(H{r}>0,E{r}/H{r},0)";
            Bar(r, 9, $"J{r}", t.Track);
            ws.Row(r).Height = 24;
            r++;
        }
        ws.Range(4, 1, r - 1, 10).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Range(4, 4, r - 1, 4).Style.NumberFormat.Format = "0%";
        ws.Range(4, 10, r - 1, 10).Style.NumberFormat.Format = "0.0%";
        ws.Range(4, 5, r - 1, 8).Style.NumberFormat.Format = "#,##0";

        // Per path
        r += 1;
        int pathHeader = r;
        Header(r, "Path", "Played", "Full-combo rate", "", "Full combos", "CDLCs with 100% bug", "Average mastery",
            "Average FC difficulty", "Hardest full combo", "");
        r++;
        int firstPath = r;
        foreach (var path in new[] { "Lead", "Rhythm", "Bass" })
        {
            // Opened and quit without finishing (0 plays, under 50%) doesn't count as played. The 50% keeps charts
            // whose play count never goes up (a rare game bug, e.g. La Lugubre Gondola).
            var rows = p.AllPlayed.Where(x => x.Kind == path && x.P is { } pr && (pr.Played > 0 || pr.Mastery >= 0.5)).ToList();
            var fcs = rows.Where(x => x.P!.FullCombo).ToList();
            TrackCell(r, path);
            ws.Cell(r, 2).Value = rows.Count;
            ws.Cell(r, 4).FormulaA1 = $"IF(B{r}>0,E{r}/B{r},0)";
            Bar(r, 3, $"D{r}", path);
            ws.Cell(r, 5).Value = fcs.Count;
            ws.Cell(r, 6).Value = rows.Count(x => x.P!.Broken);
            ws.Cell(r, 7).Value = rows.Count > 0 ? rows.Average(x => x.P!.Mastery) : 0;
            ws.Cell(r, 8).Value = fcs.Count > 0 ? Math.Round(fcs.Average(x => x.E.Difficulty), 2) : 0;
            var top = fcs.MaxBy(x => x.E.Difficulty);
            ws.Cell(r, 9).Value = top is null ? "" : $"{top.E.Artist} – {top.E.Title} ({top.E.Difficulty:0.00})";
            ws.Row(r).Height = 20;
            r++;
        }
        ws.Range(firstPath, 1, r - 1, 10).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Range(firstPath, 4, r - 1, 4).Style.NumberFormat.Format = "0%";
        ws.Range(firstPath, 7, r - 1, 7).Style.NumberFormat.Format = "0.0%";
        ws.Range(firstPath, 8, r - 1, 8).Style.NumberFormat.Format = "0.00";
        ws.Range(firstPath, 9, r - 1, 9).Style.Alignment.Indent = 1;

        // Time (R50): song lengths added up per path. Real times, so they can be used in formulas.
        r += 1;
        int timeHeader = r;
        Header(r, "Time", "In library", "Full-combo share of library time", "", "Played charts", "Full combos",
            "Left to FC", "Estimated play time");
        r++;
        int firstTime = r;
        var all = p.AllCharts ?? [];
        foreach (var path in new[] { "Lead", "Rhythm", "Bass" })
        {
            var played = p.AllPlayed.Where(x => x.Kind == path && x.P is { } pr && (pr.Played > 0 || pr.Mastery >= 0.5)).ToList();
            TrackCell(r, path);
            ws.Cell(r, 2).Value = Duration(all.Where(x => x.Kind == path).Sum(x => Math.Floor(x.E.Length)));
            ws.Cell(r, 4).FormulaA1 = $"IF(B{r}>0,F{r}/B{r},0)";
            Bar(r, 3, $"D{r}", path);
            ws.Cell(r, 5).Value = Duration(played.Sum(x => Math.Floor(x.E.Length)));
            // Only charts that are in the library now, like "In the library" (a deleted full combo made the share over 100 %).
            ws.Cell(r, 6).Value = Duration(played.Where(x => x.P!.FullCombo && !x.E.Deleted && !x.E.Disabled).Sum(x => Math.Floor(x.E.Length)));
            ws.Cell(r, 7).FormulaA1 = $"MAX(0,B{r}-F{r})";
            // Length × times played: restarting without quitting counts as one play, so it is on the low side.
            ws.Cell(r, 8).Value = Duration(played.Sum(x => Math.Floor(x.E.Length) * x.P!.Played));
            ws.Row(r).Height = 20;
            r++;
        }
        TrackCell(r, "Total");
        foreach (int c in new[] { 2, 5, 6, 7, 8 })
        {
            string L = XLHelper.GetColumnLetterFromNumber(c);
            ws.Cell(r, c).FormulaA1 = $"SUM({L}{firstTime}:{L}{r - 1})";
            ws.Cell(r, c).Style.Font.Bold = true;
        }
        ws.Cell(r, 4).FormulaA1 = $"IF(B{r}>0,F{r}/B{r},0)";
        Bar(r, 3, $"D{r}", "Rocksmith");
        ws.Row(r).Height = 20;
        r++;
        ws.Range(firstTime, 1, r - 1, 10).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Range(firstTime, 4, r - 1, 4).Style.NumberFormat.Format = "0%";
        foreach (int c in new[] { 2, 5, 6, 7, 8 }) ws.Range(firstTime, c, r - 1, c).Style.NumberFormat.Format = LongTimeFormat;
        ws.Range(firstTime, 2, r - 1, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Cell(r, 1).Value = "Estimated play time = each song's length × times played (restarts without quitting count as one play).";
        ws.Cell(r, 1).Style.Font.Italic = true;
        ws.Cell(r, 1).Style.Font.FontColor = XLColor.Gray;
        r++;

        // Hardest full combos
        r += 1;
        int hardHeader = r;
        Header(r, "Hardest full combos", "Artist", "Path", "Difficulty", "EXP", "Tuning", "Tags", "Length");
        r++;
        int firstHard = r;
        foreach (var x in p.AllPlayed.Where(x => x.P?.FullCombo == true).OrderByDescending(x => x.E.Difficulty).Take(15))
        {
            ws.Cell(r, 1).Value = x.E.Title;
            ws.Cell(r, 2).Value = x.E.Artist;
            ws.Cell(r, 3).Value = x.PathText;
            ws.Cell(r, 3).Style.Font.FontColor = Colour(x.Kind);
            ws.Cell(r, 3).Style.Font.Bold = true;
            ws.Cell(r, 4).Value = Math.Round(x.E.Difficulty, 2);
            ws.Cell(r, 5).Value = Math.Round(x.P!.Exp);
            ws.Cell(r, 6).Value = x.E.Tuning;
            ws.Cell(r, 7).Value = x.Tags;
            ws.Cell(r, 8).Value = Duration(x.E.Length);
            r++;
        }
        if (r > firstHard)
        {
            ws.Range(firstHard, 4, r - 1, 4).Style.NumberFormat.Format = "0.00";
            ws.Range(firstHard, 5, r - 1, 5).Style.NumberFormat.Format = "#,##0";
            ws.Range(firstHard, 8, r - 1, 8).Style.NumberFormat.Format = TimeFormat;
            ws.Range(firstHard, 4, r - 1, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Range(firstHard, 8, r - 1, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Range(firstHard, 6, r - 1, 6).Style.Alignment.Indent = 1;
            ws.Range(firstHard, 1, r - 1, 8).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            // Fixed scale (not relative to this list): 2 green, 4 yellow, 6+ red.
            ws.Range(firstHard, 4, r - 1, 4).AddConditionalFormat().ColorScale()
                .Minimum(XLCFContentType.Number, 2, XLColor.FromHtml("#63BE7B"))
                .Midpoint(XLCFContentType.Number, 4, XLColor.FromHtml("#FFEB84"))
                .Maximum(XLCFContentType.Number, 6, XLColor.FromHtml("#F8696B"));
        }

        foreach (int hr in new[] { 3, pathHeader, timeHeader, hardHeader })
        {
            ws.Row(hr).Height = 30;
            ws.Row(hr).Style.Alignment.WrapText = true;
            ws.Row(hr).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }
        // Moderate widths that fit a 1080p screen; longer text wraps and its row grows.
        double[] widths = [28, 20, 24, 7, 11, 14, 13, 13, 30, 7];
        for (int c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c];
        double Fit(int col, int fromRow, int toRow) => Enumerable.Range(fromRow, Math.Max(0, toRow - fromRow))
            .Select(row => ws.Cell(row, col).GetString().Length).DefaultIfEmpty(0).Max() * 1.1 + 2;
        // Text columns shrink to their content when it is short, never grow past the width above.
        ws.Column(1).Width = Math.Clamp(Fit(1, firstHard, r), 16, 28);
        ws.Column(2).Width = Math.Clamp(Fit(2, firstHard, r), 18, 20);
        ws.Column(6).Width = Math.Clamp(Fit(6, firstHard, r), 14, 18);
        ws.Column(7).Width = Math.Clamp(Fit(7, firstHard, r), 13, 22);

        // The hardest-FC line of each path spans I:J and wraps.
        for (int row = firstPath; row < firstPath + 3; row++) ws.Range(row, 9, row, 10).Merge();
        WrapRows(firstPath, firstPath + 3, [(9, ws.Column(9).Width + ws.Column(10).Width)], 20);
        if (r > firstHard)
            WrapRows(firstHard, r, new[] { 1, 2, 6, 7 }.Select(c => (c, ws.Column(c).Width)).ToArray(), 15);

        // Wrapped rows get a height for their line count (Excel doesn't grow rows with a set height).
        void WrapRows(int from, int to, (int Col, double Width)[] cols, double minHeight)
        {
            for (int row = from; row < to; row++)
            {
                int lines = 1;
                foreach (var (col, width) in cols)
                {
                    var cell = ws.Cell(row, col);
                    cell.Style.Alignment.WrapText = true;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    int chars = Math.Max(1, (int)((width - 2) / 1.1));
                    lines = Math.Max(lines, (int)Math.Ceiling(cell.GetString().Length / (double)chars));
                }
                ws.Row(row).Height = Math.Max(minHeight, 15 * lines + 3);
            }
        }
        ws.SheetView.FreezeRows(3);
    }

    // EXP between the current level and the next (Gentle curve: level n costs Level100 × 2n / 10,100).
    private static double ExpBetween(TrackSummary t) => t.Level100 * 2 * (t.Level + 1) / (100.0 * 101.0);
}
