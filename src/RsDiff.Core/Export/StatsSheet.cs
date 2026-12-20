using ClosedXML.Excel;

namespace RsDiff.Core.Export;

/// <summary>The Stats sheet (R57, after the player's old "STATS" sheet): a cross-table of the Library sheet's rows.
/// The player picks in yellow cells what goes in the rows and columns (path, tuning, decade, difficulty, mastery,
/// source, own columns…), what to show (charts, full combos, full-combo rate, EXP, EXP to gain, length, averages),
/// a path and a mastery range. Everything is ordinary COUNTIFS/SUMIFS/AVERAGEIFS over two hidden sheets, so it works
/// in any Excel and in LibreOffice and doesn't depend on which columns the Library sheet has:
/// <list type="bullet">
/// <item>StatsData: one row per exported chart, every grouping as a text label and the numbers to add up.</item>
/// <item>StatsLists: per grouping its labels in a sensible order (tunings like the table, decades by year …).</item>
/// </list></summary>
internal static class StatsSheet
{
    private sealed record Dim(string Name, Func<ExportRow, string> Label, Func<IEnumerable<string>, IEnumerable<string>> Order);

    private static readonly string[] Measures =
    [
        "Charts", "Full combos", "Full-combo rate", "Played charts", "EXP", "EXP to gain", "Length",
        "Average difficulty", "Average mastery (played)",
    ];

    private const string NoGrouping = "(none)";
    private const int MaxRows = 160;

    private static string MasteryBand(ArrangementProgressView p) => p switch
    {
        { Played: false } => "Not played",
        { FullCombo: true } => "Full combo",
        { Mastery: >= 0.99 } => "99% or more",
        { Mastery: >= 0.95 } => "95–99%",
        { Mastery: >= 0.90 } => "90–95%",
        { Mastery: >= 0.80 } => "80–90%",
        { Mastery: >= 0.50 } => "50–80%",
        _ => "Under 50%",
    };

    private static readonly string[] MasteryOrder =
        ["Full combo", "99% or more", "95–99%", "90–95%", "80–90%", "50–80%", "Under 50%", "Not played"];

    private readonly record struct ArrangementProgressView(bool Played, bool FullCombo, double Mastery);

    private static ArrangementProgressView View(ExportRow x) => x.P is { } p && (p.Played > 0 || p.Mastery > 0)
        ? new(true, p.FullCombo, p.Mastery) : new(false, false, 0);

    private static string DifficultyBand(double d)
    {
        int b = (int)Math.Floor(Math.Max(0, d));
        return b >= 12 ? "12 or more" : $"{b}–{b + 1}";
    }

    private static IEnumerable<string> ByList(IEnumerable<string> labels, IReadOnlyList<string> order) =>
        labels.OrderBy(l => Array.IndexOf(order.ToArray(), l) is var i and >= 0 ? i : int.MaxValue).ThenBy(l => l, StringComparer.CurrentCultureIgnoreCase);

    private static int PathRank(string path) =>
        (path.Contains("Lead") ? 0 : path.Contains("Rhythm") ? 10 : path.Contains("Bass") ? 20 : 30)
        + (path.StartsWith("Alt.") ? 1 : path.StartsWith("Bonus") ? 2 : 0);

    private static readonly System.Text.RegularExpressions.Regex TuningExtras = new(@"(: A\d+)|( \(capo \d+\))");

    private static string BaseTuning(string name) =>
        name.Length == 0 ? "(unknown)" : TuningExtras.Replace(name, "").Trim();

    private static List<Dim> Dims(IReadOnlyList<ExportColumn> columns)
    {
        var dims = new List<Dim>
        {
            new("Path", x => x.Kind, l => ByList(l, ["Lead", "Rhythm", "Bass"])),
            new("Arrangement", x => x.PathText, l => l.OrderBy(PathRank).ThenBy(p => p, StringComparer.CurrentCultureIgnoreCase)),
            // Tuning without A reference or capo (E Standard: A446 counts as E Standard), and the exact names.
            new("Tuning", x => BaseTuning(x.E.Tuning), l => l.Order(Comparer<string>.Create(Tunings.Compare))),
            new("Tuning (exact)", x => x.E.Tuning.Length > 0 ? x.E.Tuning : "(unknown)", l => l.Order(Comparer<string>.Create(Tunings.Compare))),
            new("Decade", x => x.E.Year > 0 ? $"{x.E.Year / 10 * 10}s" : "No year", l => l.OrderBy(d => d == "No year" ? 1 : 0).ThenBy(d => d)),
            new("Difficulty", x => DifficultyBand(x.E.Difficulty), l => l.OrderBy(d => d.StartsWith("12") ? 99 : int.Parse(d.Split('–')[0]))),
            new("Mastery", x => MasteryBand(View(x)), l => ByList(l, MasteryOrder)),
            new("Source", x => x.E.Source, l => ByList(l, ["Disc", "RS1", "DLC", "CDLC"])),
            new("Favorite", x => x.Favorite ? "♥" : "Not favorite", l => ByList(l, ["♥", "Not favorite"])),
        };
        // The player's own columns: ticks as ✓ / –, lists and short texts by value (not long free text).
        foreach (var col in columns.Where(c => ResultExporter.Column(c.Header) is null))
        {
            if (dims.Any(d => d.Name == col.Header)) continue;
            if (col.Tick)
                dims.Add(new(col.Header, x => col.Value(x) is true ? "✓" : "–", l => ByList(l, ["✓", "–"])));
            else
                dims.Add(new(col.Header, x => col.Value(x) is { } v && v.ToString() is { Length: > 0 } s ? s : "(empty)",
                    l => l.OrderBy(v => v == "(empty)" ? 1 : 0).ThenBy(v => v, StringComparer.CurrentCultureIgnoreCase)));
        }
        dims.Add(new(NoGrouping, _ => "All", l => l));
        return dims;
    }

    /// <summary>Writes the Stats sheet and its two hidden sheets.</summary>
    public static void Write(XLWorkbook wb, IReadOnlyList<ExportRow> rows, IReadOnlyList<ExportColumn> columns)
    {
        var dims = Dims(columns);
        // Own text columns with many different values make poor groupings: leave them out.
        // Labels are compared without case, like Excel's SUMIFS does ("Rock" and "rock" are one row, R66).
        dims.RemoveAll(d => d.Name != NoGrouping && rows.Select(d.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count() > MaxRows);
        var groupNames = dims.Select(d => d.Name).ToList();
        string Col(int c) => XLHelper.GetColumnLetterFromNumber(c);
        void Name(string name, string range) => wb.DefinedNames.Add(name, range);

        // ---- StatsLists: the labels of each grouping in order, the choices and the helper cells ----
        var lists = wb.AddWorksheet("StatsLists");
        var labelsOf = new Dictionary<string, List<string>>();
        for (int d = 0; d < dims.Count; d++)
        {
            var labels = dims[d].Order(rows.Select(dims[d].Label).Distinct(StringComparer.OrdinalIgnoreCase)).ToList();
            labelsOf[dims[d].Name] = labels;
            lists.Cell(1, d + 1).Value = dims[d].Name;
            for (int i = 0; i < labels.Count; i++) lists.Cell(i + 2, d + 1).Value = labels[i];
        }
        int longest = Math.Max(1, labelsOf.Where(kv => kv.Key != NoGrouping).Select(kv => kv.Value.Count).DefaultIfEmpty(1).Max());
        string lastDim = Col(dims.Count);
        Name("sl_Labels", $"StatsLists!$A$2:${lastDim}${longest + 1}");
        Name("sl_Names", $"StatsLists!$A$1:${lastDim}$1");
        int cc = dims.Count + 2;
        void Choices(string name, IReadOnlyList<string> items)
        {
            lists.Cell(1, cc).Value = name;
            for (int i = 0; i < items.Count; i++) lists.Cell(i + 2, cc).Value = items[i];
            Name(name, $"StatsLists!${Col(cc)}$2:${Col(cc)}${items.Count + 1}");
            cc++;
        }
        Choices("sl_RowChoices", groupNames.Where(g => g != NoGrouping).ToList());
        Choices("sl_ColumnChoices", groupNames);
        Choices("sl_Measures", Measures);
        Choices("sl_Paths", ["All", "Lead", "Rhythm", "Bass"]);
        Choices("sl_Orders", [Ascending, Descending]);
        // Grid size: the longest grouping, both ways (R60: classic formulas in a grid sized when the file is made,
        // so the sheet works in any Excel, LibreOffice and Google Sheets; no column limit).
        int maxCols = Math.Max(1, labelsOf.Values.Select(l => l.Count).DefaultIfEmpty(1).Max());
        // "Sort by" choices: List order, Name, Total and the current column labels (formulas, so they follow the
        // Columns choice); the dropdown takes the filled ones.
        int sortCol = cc++;
        string S = Col(sortCol);
        lists.Cell(1, sortCol).Value = "Sort by choices";
        lists.Cell(2, sortCol).Value = "List order";
        lists.Cell(3, sortCol).Value = "Name";
        lists.Cell(4, sortCol).Value = "Total";
        for (int k = 1; k <= maxCols; k++)
            lists.Cell(4 + k, sortCol).FormulaA1 = $"=IF(sl_Same,\"\",IFERROR(IF(INDEX(sl_Labels,{k},sl_ColIdx)=\"\",\"\",INDEX(sl_Labels,{k},sl_ColIdx)),\"\"))";
        string sortRange = $"StatsLists!${S}$2:${S}${4 + maxCols}";
        // Helper cells: the chosen groupings, the measure, whether it is a rate/average, the mastery limits as
        // fractions, the order, the sort column.
        int h = cc++;
        string H = Col(h);
        (string Name, string Formula)[] helpers =
        [
            ("sl_RowIdx", "=IFERROR(MATCH(Stats!$A$3,sl_Names,0),1)"),
            ("sl_ColIdx", $"=IFERROR(MATCH(Stats!$B$3,sl_Names,0),{dims.Count})"),
            // Rows and Columns the same: the table falls back to one column of totals and says so (R60).
            ("sl_Same", "=Stats!$A$3=Stats!$B$3"),
            ("sl_Measure", "=IFERROR(MATCH(Stats!$D$3,sl_Measures,0),1)"),
            ("sl_Ratio", "=OR(sl_Measure=3,sl_Measure=8,sl_Measure=9)"),
            // 55 and 55 % mean the same (R59): a value up to 1 was typed with a % sign (Excel stores 0.55).
            ("sl_MasteryFrom", "=IF(AND(Stats!$G$3>0,Stats!$G$3<=1),Stats!$G$3,Stats!$G$3/100)"),
            ("sl_MasteryTo", "=IF(AND(Stats!$H$3>0,Stats!$H$3<=1),Stats!$H$3,Stats!$H$3/100)"),
            ("sl_Order", $"=IF(Stats!$K$3=\"{Descending}\",-1,1)"),
            ("sl_SortIndex", $"=IFERROR(MATCH(Stats!$I$3,{sortRange},0),1)"),
        ];
        lists.Cell(1, h).Value = "Helpers";
        for (int i = 0; i < helpers.Length; i++)
        {
            lists.Cell(i + 2, h).FormulaA1 = helpers[i].Formula;
            lists.Cell(i + 2, h + 1).Value = helpers[i].Name;
            Name(helpers[i].Name, $"StatsLists!${H}${i + 2}");
        }
        lists.Hide();

        // ---- StatsData: one row per chart; Num and Den are what the table adds up and divides by for the chosen
        // measure, already 0 for charts the Path and Mastery choices leave out ----
        var data = wb.AddWorksheet("StatsData");
        int n = rows.Count, last = n + 1;
        string[] numbers = ["Mastery value", "Played (1/0)", "Full combo (1/0)", "EXP value", "To gain value", "Length value", "Difficulty value", "Num", "Den"];
        for (int d = 0; d < dims.Count; d++) data.Cell(1, d + 1).Value = dims[d].Name;
        for (int k = 0; k < numbers.Length; k++) data.Cell(1, dims.Count + 1 + k).Value = numbers[k];
        string Nc(int k) => Col(dims.Count + 1 + k);   // number column letter
        string M = Nc(0), Pl = Nc(1), Fc = Nc(2), Ex = Nc(3), Tg = Nc(4), Ln = Nc(5), Df = Nc(6);
        for (int r = 0; r < n; r++)
        {
            var x = rows[r];
            int R = r + 2;
            for (int d = 0; d < dims.Count; d++) data.Cell(R, d + 1).Value = dims[d].Label(x);
            var v = View(x);
            int c = dims.Count + 1;
            data.Cell(R, c++).Value = v.Mastery;
            data.Cell(R, c++).Value = v.Played ? 1 : 0;
            data.Cell(R, c++).Value = v.FullCombo ? 1 : 0;
            data.Cell(R, c++).Value = Math.Round(x.P?.Exp ?? 0);
            data.Cell(R, c++).Value = Math.Max(0, Math.Round(x.E.FcExp - (x.P?.Exp ?? 0)));
            data.Cell(R, c++).Value = ResultExporter.Duration(x.E.Length).TotalDays;
            data.Cell(R, c++).Value = Math.Round(x.E.Difficulty, 2);
            string keep = $"(OR(Stats!$F$3=\"All\",$A{R}=Stats!$F$3))*({M}{R}>=sl_MasteryFrom)*({M}{R}<=sl_MasteryTo)";
            data.Cell(R, c++).FormulaA1 = $"={keep}*CHOOSE(sl_Measure,1,{Fc}{R},{Fc}{R},{Pl}{R},{Ex}{R},{Tg}{R},{Ln}{R},{Df}{R},{M}{R}*{Pl}{R})";
            data.Cell(R, c).FormulaA1 = $"={keep}*CHOOSE(sl_Measure,1,1,1,1,1,1,1,1,{Pl}{R})";
        }
        Name("sd_Groups", $"StatsData!$A$2:${lastDim}${last}");
        Name("sd_GroupNames", $"StatsData!$A$1:${lastDim}$1");
        Name("sd_Num", $"StatsData!${Nc(7)}$2:${Nc(7)}${last}");
        Name("sd_Den", $"StatsData!${Nc(8)}$2:${Nc(8)}${last}");
        data.Hide();

        // ---- Stats ----
        // Top (R59): title + note, a row of small labels, a row of yellow boxes, a thin gap; frozen with the
        // header and Total rows (6 rows).
        //   A3 Rows · B3:C3 Columns · D3:E3 Show · F3 Path · G3 H3 Mastery from/to · I3:J3 Sort by · K3:L3 Order
        var ws = wb.AddWorksheet("Stats");
        ws.ShowGridLines = false;
        var accent = XLColor.FromHtml("#2B3A55");
        var yellow = XLColor.FromHtml("#FFF2CC");
        var gold = XLColor.FromHtml("#BF9000");
        ws.Cell(1, 1).Value = "Stats";
        ws.Cell(1, 1).Style.Font.FontSize = 16;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontColor = accent;
        ws.Cell(1, 2).Value = $"The {n:#,##0} charts from the Library sheet by changing the yellow boxes.";
        ws.Cell(1, 2).Style.Font.FontColor = XLColor.Gray;
        ws.Cell(1, 2).Style.Font.Italic = true;
        ws.Row(1).Height = 26;
        ws.Row(1).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        IXLRange Box(string labelRange, string label, string boxRange, object value)
        {
            var l = ws.Range(labelRange);
            if (l.ColumnCount() > 1) l.Merge();
            l.FirstCell().Value = label.ToUpperInvariant();
            l.Style.Font.FontSize = 8;
            l.Style.Font.Bold = true;
            l.Style.Font.FontColor = XLColor.FromHtml("#7F7F7F");
            l.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            l.Style.Alignment.Vertical = XLAlignmentVerticalValues.Bottom;
            var b = ws.Range(boxRange);
            if (b.ColumnCount() > 1) b.Merge();
            b.FirstCell().Value = value switch { double d => d, var o => o.ToString() };
            b.Style.Fill.BackgroundColor = yellow;
            b.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            b.Style.Border.OutsideBorderColor = gold;
            b.Style.Font.Bold = true;
            b.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            b.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            return b;
        }
        // Tuning is left out when there are too many base tunings (MaxRows): start with another grouping then.
        string firstRows = groupNames.Contains("Tuning") ? "Tuning" : groupNames.FirstOrDefault(g => g != NoGrouping) ?? NoGrouping;
        string firstColumns = groupNames.Contains("Path") && firstRows != "Path" ? "Path" : NoGrouping;
        Box("A2", "Rows", "A3", firstRows).FirstCell().CreateDataValidation().List("=sl_RowChoices", true);
        Box("B2:C2", "Columns", "B3:C3", firstColumns).FirstCell().CreateDataValidation().List("=sl_ColumnChoices", true);
        Box("D2:E2", "Show", "D3:E3", "Charts").FirstCell().CreateDataValidation().List("=sl_Measures", true);
        Box("F2", "Path", "F3", "All").FirstCell().CreateDataValidation().List("=sl_Paths", true);
        // Mastery: two boxes reading "from 0%" "to 100%". Typed as plain numbers (55 = 55 %); a value up to 1 came
        // from typing "55%", and is shown as a percentage too (a conditional format; Excel only).
        Box("G2:H2", "Mastery", "G3", 0.0);
        Box("G2:H2", "Mastery", "H3", 100.0);
        foreach (var (address, word) in new[] { ("G3", "from"), ("H3", "to") })
        {
            var cell = ws.Cell(address);
            cell.Style.NumberFormat.Format = $"\"{word} \"0\"%\"";
            cell.AddConditionalFormat().WhenIsTrue($"=AND({address}>0,{address}<=1)").NumberFormat.Format = $"\"{word} \"0%";
            var dv = cell.CreateDataValidation();
            dv.Decimal.Between(0, 100);
            dv.ErrorTitle = "Mastery";
            dv.ErrorMessage = "Enter a number from 0 to 100 (55 and 55% both work).";
        }
        Box("I2:J2", "Sort by", "I3:J3", "List order").FirstCell().CreateDataValidation()
            .List($"=OFFSET(StatsLists!${S}$2,0,0,MAX(1,COUNTIF({sortRange},\"?*\")),1)", true);
        Box("K2:L2", "Order", "K3:L3", Ascending).FirstCell().CreateDataValidation().List("=sl_Orders", true);
        ws.Row(2).Height = 14;
        ws.Row(3).Height = 20;
        ws.Row(4).Height = 8;

        // The table: header row 5, Total row 6, then one row per label of the Rows grouping. Column B holds the
        // totals. Every cell is an ordinary formula (INDEX/MATCH/SUMIFS/LARGE).
        const int head = 5, totalRow = 6, first = 7;
        int lastRow = first + longest - 1, lastCol = 2 + maxCols;
        // SUMIFS reads * ? ~ in a criterion as wildcards and a leading = < > as a comparison: an own-column value "*"
        // counted every chart (R66). Each label is turned into an exact "equals" criterion once, in hidden cells:
        // column labels in a hidden row under the table, row labels in a hidden column (see the sort helpers).
        static string Exact(string cell) =>
            $"IF({cell}=\"\",\"\",\"=\"&SUBSTITUTE(SUBSTITUTE(SUBSTITUTE({cell},\"~\",\"~~\"),\"*\",\"~*\"),\"?\",\"~?\"))";
        int critRow = lastRow + 2;
        const string rowGroup = "INDEX(sd_Groups,0,sl_RowIdx)";
        const string colGroup = "INDEX(sd_Groups,0,sl_ColIdx)";
        // The shown value for some criteria: a sum, or for rates/averages the ratio of two sums.
        static string Measure(string crit) =>
            $"IF(sl_Ratio,IFERROR(SUMIFS(sd_Num,{crit})/SUMIFS(sd_Den,{crit}),\"\"),SUMIFS(sd_Num,{crit}))";

        ws.Cell(head, 1).FormulaA1 = "=IF(sl_Same,\"⚠ Rows and Columns are the same\",$A$3&\"  ╲  \"&$B$3)";
        ws.Cell(head, 2).Value = "Total";
        ws.Cell(totalRow, 1).Value = "Total";
        ws.Cell(totalRow, 2).FormulaA1 = "=IF(sl_Ratio,IFERROR(SUM(sd_Num)/SUM(sd_Den),\"\"),SUM(sd_Num))";
        for (int c = 3; c <= lastCol; c++)
        {
            string L = Col(c);
            int k = c - 2;
            ws.Cell(head, c).FormulaA1 =
                $"=IF(sl_Same,\"\",IFERROR(IF(INDEX(sl_Labels,{k},sl_ColIdx)=\"\",\"\",INDEX(sl_Labels,{k},sl_ColIdx)),\"\"))";
            ws.Cell(critRow, c).FormulaA1 = "=" + Exact($"{L}${head}");
            ws.Cell(totalRow, c).FormulaA1 = $"=IF({L}${head}=\"\",\"\",{Measure($"{colGroup},{L}${critRow}")})";
        }
        ws.Row(critRow).Hide();
        string critHeaders = $"$C${critRow}:${Col(lastCol)}${critRow}";

        // Sorting (R59/R60): hidden helper columns hold, for the i-th label of the Rows grouping, its label, the value
        // of the Sort by column and a key; the table's k-th row shows the label with the k-th largest key. Keys:
        // list order, name (its alphabetical rank), or the value; ascending = negated; ties keep the list order;
        // empty values last; empty labels below everything (and not shown).
        int hl = lastCol + 2, hv = lastCol + 3, hk = lastCol + 4, hc = lastCol + 5, he = lastCol + 6;
        string HL = Col(hl), HV = Col(hv), HK = Col(hk), HC = Col(hc), HE = Col(he);
        string keys = $"${HK}${first}:${HK}${lastRow}", labelCells = $"${HL}${first}:${HL}${lastRow}";
        for (int i = 1; i <= longest; i++)
        {
            int r = first + i - 1;
            ws.Cell(r, hl).FormulaA1 =
                $"=IFERROR(IF(INDEX(sl_Labels,{i},sl_RowIdx)=\"\",\"\",INDEX(sl_Labels,{i},sl_RowIdx)),\"\")";
            ws.Cell(r, hc).FormulaA1 = "=" + Exact($"${HL}{r}");
            ws.Cell(r, hv).FormulaA1 =
                $"=IF(OR(${HL}{r}=\"\",sl_SortIndex<3),\"\",IF(sl_SortIndex=3,{Measure($"{rowGroup},${HC}{r}")}," +
                $"IFERROR({Measure($"{rowGroup},${HC}{r},{colGroup},INDEX({critHeaders},sl_SortIndex-3)")},\"\")))";
            // Every key is different (R66): rows with no value in the sort column (a rate with nothing to divide)
            // all got -1E+299, and MATCH then showed the first of them again and again and hid the others.
            ws.Cell(r, hk).FormulaA1 =
                $"=IF(${HL}{r}=\"\",-1E+300,IF(sl_SortIndex=1,-sl_Order*{i}," +
                $"IF(sl_SortIndex=2,-sl_Order*COUNTIF(INDEX(sl_Labels,0,sl_RowIdx),\"<\"&${HL}{r})-{i}*1E-6," +
                $"IF(ISNUMBER(${HV}{r}),-sl_Order*${HV}{r}-{i}*(ABS(${HV}{r})+1)*1E-12,-1E+299*(1+{i}*1E-12)))))";
        }
        for (int r = first; r <= lastRow; r++) ws.Cell(r, he).FormulaA1 = "=" + Exact($"$A{r}");
        foreach (int c in new[] { hl, hv, hk, hc, he }) ws.Column(c).Hide();

        for (int r = first; r <= lastRow; r++)
        {
            int k = r - first + 1;
            ws.Cell(r, 1).FormulaA1 =
                $"=IFERROR(IF(LARGE({keys},{k})<-5E+299,\"\",INDEX({labelCells},MATCH(LARGE({keys},{k}),{keys},0))),\"\")";
            ws.Cell(r, 2).FormulaA1 = $"=IF($A{r}=\"\",\"\",{Measure($"{rowGroup},${HE}{r}")})";
            for (int c = 3; c <= lastCol; c++)
            {
                string L = Col(c);
                ws.Cell(r, c).FormulaA1 = $"=IF(OR($A{r}=\"\",{L}${head}=\"\"),\"\",{Measure($"{rowGroup},${HE}{r},{colGroup},{L}${critRow}")})";
            }
        }

        // Look: header band, grey totals and row lines where there is something (the spills change size), a heatmap
        // over the values, the number format of the measure.
        var grey = XLColor.FromHtml("#E7EBF2");
        var header = ws.Range(head, 1, head, lastCol);
        header.Style.Font.Bold = true;
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        header.Style.Alignment.WrapText = true;
        ws.Range(head, 1, head, 2).Style.Fill.BackgroundColor = accent;
        ws.Range(head, 1, head, 2).Style.Font.FontColor = XLColor.White;
        ws.Cell(head, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        ws.Row(head).Height = 32;
        var heads = ws.Range(head, 3, head, lastCol).AddConditionalFormat().WhenIsTrue($"=C${head}<>\"\"");
        heads.Fill.BackgroundColor = accent;
        heads.Font.FontColor = XLColor.White;
        ws.Range(totalRow, 1, totalRow, 2).Style.Fill.BackgroundColor = grey;
        ws.Range(totalRow, 1, totalRow, lastCol).Style.Font.Bold = true;
        ws.Range(first, 1, lastRow, 2).Style.Font.Bold = true;
        ws.Range(totalRow, 3, totalRow, lastCol).AddConditionalFormat().WhenIsTrue($"=C${head}<>\"\"").Fill.BackgroundColor = grey;
        ws.Range(first, 2, lastRow, 2).AddConditionalFormat().WhenIsTrue($"=$A{first}<>\"\"").Fill.BackgroundColor = grey;
        var lines = ws.Range(totalRow, 1, lastRow, lastCol).AddConditionalFormat().WhenIsTrue($"=AND($A{totalRow}<>\"\",A${head}<>\"\")");
        lines.Border.BottomBorder = XLBorderStyleValues.Thin;
        lines.Border.BottomBorderColor = XLColor.FromHtml("#D9D9D9");
        var body = ws.Range(totalRow, 2, lastRow, lastCol);
        body.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(head, 1, lastRow, lastCol).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        body.Style.NumberFormat.Format = "#,##0;-#,##0;–";
        foreach (var (measure, format) in new[]
                 {
                     ("Full-combo rate", "0.00%;-0.00%;–"), ("Average mastery (played)", "0.00%;-0.00%;–"),
                     ("Length", "[h]:mm:ss;;–"), ("Average difficulty", "0.00;-0.00;–"),
                 })
            body.AddConditionalFormat().WhenIsTrue($"=$D$3=\"{measure}\"").NumberFormat.Format = format;
        // Rows and Columns the same: the Columns box and the corner turn red.
        var same = ws.Range("B3:C3").AddConditionalFormat().WhenIsTrue("=$A$3=$B$3");
        same.Fill.BackgroundColor = XLColor.FromHtml("#F4CCCC");
        same.Font.FontColor = XLColor.FromHtml("#C00000");
        ws.Cell(head, 1).AddConditionalFormat().WhenIsTrue("=$A$3=$B$3").Fill.BackgroundColor = XLColor.FromHtml("#C00000");
        ws.Range(first, 3, lastRow, lastCol).AddConditionalFormat().ColorScale()
            .LowestValue(XLColor.FromHtml("#FFFFFF")).HighestValue(XLColor.FromHtml("#6FA8DC"));

        ws.Column(1).Width = 30;
        ws.Column(2).Width = 14;
        for (int c = 3; c <= Math.Max(lastCol, 12); c++) ws.Column(c).Width = 12;
        ws.SheetView.Freeze(totalRow, 2);
        ws.SetTabColor(XLColor.FromHtml("#00A8D8"));   // the app's Bass blue (Library orange, Progress green)
    }

    private const string Ascending = "Ascending ↑";
    private const string Descending = "Descending ↓";
}
