using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using RsDiff.Core.Export;
using RsDiff.Core.Library;

namespace RsDiff.App.ViewModels;

/// <summary>R66 additions: resetting the filters, saved views (F9), the progress history (F4), the progress overview,
/// exporting without freezing the window, clearing the problems list, showing a file in Explorer.</summary>
public partial class MainViewModel
{
    // ---------- Filters: reset all (Q2) ----------

    /// <summary>Every filter back to "show everything" (the search stays; it has its own ×).</summary>
    public void ResetFilters()
    {
        _batch = true;
        ShowLead = ShowRhythm = ShowBass = true;
        ShowMain = ShowAltBonus = true;
        ShowDisc = ShowRs1 = ShowDlc = ShowCdlc = true;
        ShowPresent = ShowDisabled = true;
        ShowDeleted = false;
        OnlyDuplicates = false;
        OnlyBroken = false;
        ResetRanges();
        _batch = false;
        SetTagFilter([]);   // filters the table once
        Status = "All filters reset.";
    }

    // ---------- Saved views (F9) ----------

    /// <summary>Raised when a saved view wants the table sorted (column header, or null for unsorted; descending).</summary>
    public event Action<string?, bool>? SortRequested;

    public IReadOnlyList<SavedView> Views => Settings.Views;

    /// <summary>Saves the search, filters and sort under a name (replacing a view of the same name).</summary>
    public void SaveView(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        var view = new SavedView
        {
            Name = name, Search = Search, FilterButtons = FilterButtonsNow(), FilterRanges = FilterRangesNow(),
            TagFilter = [.. _tagFilter], SortColumn = Settings.SortColumn, SortDescending = Settings.SortDescending,
        };
        int i = Settings.Views.FindIndex(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) Settings.Views[i] = view; else Settings.Views.Add(view);
        Settings.Save();
        Status = $"Saved view \"{name}\". Use Views ▾ to load it.";
    }

    public void DeleteView(SavedView view)
    {
        if (!Settings.Views.Remove(view)) return;
        Settings.Save();
        Status = $"Deleted view \"{view.Name}\".";
    }

    /// <summary>Puts a saved view's search, filters and sort back.</summary>
    public void ApplyView(SavedView view)
    {
        var b = view.FilterButtons;
        bool B(string name, bool fallback) => b.TryGetValue(name, out var v) ? v : fallback;
        var r = view.FilterRanges;
        double R(string name, double fallback, double max) => r.TryGetValue(name, out var v) && double.IsFinite(v) ? Math.Clamp(v, 0, max) : fallback;
        _batch = true;
        ShowLead = B("Lead", true); ShowRhythm = B("Rhythm", true); ShowBass = B("Bass", true);
        ShowMain = B("Main", true); ShowAltBonus = B("AltBonus", true);
        ShowDisc = B("Disc", true); ShowRs1 = B("Rs1", true); ShowDlc = B("Dlc", true); ShowCdlc = B("Cdlc", true);
        ShowPresent = B("Present", true); ShowDisabled = B("Disabled", true); ShowDeleted = B("Deleted", false);
        OnlyDuplicates = B("Duplicates", false); OnlyBroken = B("Broken", false);
        MinDifficulty = R("MinDifficulty", 0, DifficultyCap); MaxDifficulty = R("MaxDifficulty", DifficultyCap, DifficultyCap);
        MinMastery = R("MinMastery", 0, 100); MaxMastery = R("MaxMastery", 100, 100);
        MinExp = R("MinExp", 0, ExpCap); MaxExp = R("MaxExp", ExpCap, ExpCap);
        Search = view.Search;
        _batch = false;
        SortRequested?.Invoke(view.SortColumn, view.SortDescending);
        SetTagFilter(view.TagFilter);   // filters the table once
        Status = $"Loaded view \"{view.Name}\".";
    }

    // ---------- Progress history (F4) ----------

    private ProgressHistory? _history;
    public ProgressHistory History => _history ??= ProgressHistory.Load();

    /// <summary>The history of the chosen profile (null without one).</summary>
    public ProfileHistory? ProfileHistory =>
        SelectedProfile is { } p && History.Profiles.TryGetValue(HistoryId(p.File), out var h) ? h : null;

    private static string HistoryId(string profileFile) => Path.GetFileName(profileFile);

    /// <summary>Raised when the history got a new gain (the window updates the History button).</summary>
    public event Action? HistoryChanged;

    /// <summary>Notes better scores in history.json (every chart with a score, each once, after the levels). Charts
    /// with the "100% bug" are included, so typing their real mastery later counts as a gain.</summary>
    private void RecordHistory()
    {
        if (!_initialized || SelectedProfile is not { } p || !_profileRead || !string.Equals(_statsFile, p.File, StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            var charts = OnePerChart(_all.Where(r => r.Progress != null)).Select(r => new ChartState
            {
                Key = ChartKey(r.Entry), Name = $"{r.Artist} – {r.Title}", Path = r.PathKind, Mastery = r.Progress!.Mastery,
                Exp = r.Progress.Exp, FullCombo = r.Progress.FullCombo, Broken = r.Progress.Broken, Typed = r.Progress.Edited,
                // R74: the profile's own date and time, not the table's value (that one is for showing).
                LastPlayed = Core.Profile.ProfileDates.Parse(r.Progress.LastPlayed), Played = r.Progress.Played, Carried = r.Progress.Carried,
            }).ToList();
            var tracks = new[] { Overall, Guitar, Lead, Rhythm, Bass }.ToDictionary(t => t.Name,
                t => new TrackState { Level = t.Level, Exp = t.Exp, FullCombos = t.FullCombos });
            // Charts without any score now: a typed mastery that was undone takes its gain back (R81).
            var scored = _all.Where(r => r.Progress != null).Select(r => ChartKey(r.Entry)).ToHashSet();
            var unscored = _all.Where(r => r.Progress == null).Select(r => ChartKey(r.Entry)).Where(k => !scored.Contains(k)).Distinct().ToList();
            bool recorded = History.Record(HistoryId(p.File), p.Name, DateTime.Now, charts, tracks, unscored);
            recorded |= History.RepairFirstPlays(HistoryId(p.File), charts, tracks);
            // R73: past gains (and the one just recorded) are worth what today's model says, like everything else in
            // the app — after a model change or a re-analysed chart too.
            // The same chart file as the levels count (the CDLC version with the score), else any file of it.
            var byKey = new Dictionary<string, LibraryEntry>();
            foreach (var r in OnePerChart(_all.Where(r => r.Progress != null)).Concat(_all)) byKey.TryAdd(ChartKey(r.Entry), r.Entry);
            bool repriced = History.Profiles.TryGetValue(HistoryId(p.File), out var ph)
                && ph.Reprice(k => byKey.TryGetValue(k, out var e) && e.Difficulty > 0 ? (e.Difficulty, e.FcExp) : null);
            // R77: and each day's levels follow from today's levels and those gains.
            if (ph != null) repriced |= ph.Relevel(tracks);
            if (!recorded && !repriced) return;
            History.Save();
            HistoryChanged?.Invoke();
        }
        catch (Exception e) { AddErrors([$"Couldn't save your progress history: {e.Message}"]); }
    }

    // ---------- Progress overview (the Progress sheet in the app) ----------

    public sealed record PathOverview(string Path, int Charts, int Played, int FullCombos, int Broken, double AverageMastery,
        double AverageFcDifficulty, string HardestFc, double LibrarySeconds, double FcSeconds);

    /// <summary>Per path, like the export's Progress sheet: played charts, full combos, the 100% bug, average mastery,
    /// hardest full combo, and how much of the library's playing time is full-combo'd. Each chart once.</summary>
    public List<PathOverview> Overview()
    {
        var withProgress = OnePerChart(_all.Where(r => r.Progress != null)).ToList();
        var present = OnePerChart(_all.Where(r => !r.Entry.Deleted && !r.Entry.Disabled)).ToList();
        var list = new List<PathOverview>();
        foreach (var path in new[] { "Lead", "Rhythm", "Bass" })
        {
            // Opened and quit without finishing (0 plays, under 50%) doesn't count as played (like the Progress sheet).
            var played = withProgress.Where(r => r.PathKind == path && r.Progress is { } p && (p.Played > 0 || p.Mastery >= 0.5)).ToList();
            var fcs = played.Where(r => r.Progress!.FullCombo).ToList();
            var top = fcs.MaxBy(r => r.Difficulty);
            list.Add(new PathOverview(path, present.Count(r => r.PathKind == path), played.Count, fcs.Count,
                played.Count(r => r.IsBroken),
                played.Count > 0 ? played.Average(r => r.Progress!.Mastery) : 0,
                fcs.Count > 0 ? fcs.Average(r => r.Difficulty) : 0,
                top is null ? "" : $"{top.Artist} – {top.Title} ({top.Difficulty:0.00})",
                present.Where(r => r.PathKind == path).Sum(r => Math.Floor(r.Entry.Length)),
                fcs.Where(r => !r.Entry.Deleted && !r.Entry.Disabled).Sum(r => Math.Floor(r.Entry.Length))));
        }
        return list;
    }

    /// <summary>The hardest full combos (each chart once).</summary>
    public List<RowViewModel> HardestFullCombos(int count) =>
        OnePerChart(_all.Where(r => r.Progress?.FullCombo == true)).OrderByDescending(r => r.Difficulty).Take(count).ToList();

    public IReadOnlyList<TrackLevel> Tracks => [Overall, Guitar, Lead, Rhythm, Bass];

    // ---------- Export without freezing the window (Q7) ----------

    [ObservableProperty] private bool _isExporting;

    /// <summary>Like Export, but the file is written in the background (an export of the whole library takes seconds).</summary>
    public async Task ExportAsync(string path, IReadOnlyList<ExportColumn>? columns = null, IEnumerable<RowViewModel>? ordered = null)
    {
        if (IsBusy) { ShowError("Still loading your library. Wait until it finishes to export."); return; }
        // What to write is gathered here (the rows can change once the window is free again); only writing waits.
        var rows = (ordered ?? Rows).Select(ToExport).ToList();
        ProgressSummary? summary = SelectedProfile is null || path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? null : new ProgressSummary(
            SelectedProfile.Name,
            new[] { Overall, Guitar, Lead, Rhythm, Bass }.Select(t => new TrackSummary(t.Name, t.Level, t.Exp, t.FullCombos,
                t.Level100, Math.Max(0, Core.Library.Progress.ExpForLevel(t.Level + 1, t.Level100) - t.Exp))).ToList(),
            OnePerChart(_all.Where(r => r.Progress != null)).Select(ToExport).ToList(),
            OnePerChart(_all.Where(r => !r.Entry.Deleted && !r.Entry.Disabled)).Select(ToExport).ToList());
        IsBusy = true;
        IsExporting = true;
        Status = $"Exporting {rows.Count:#,##0} rows to {Path.GetFileName(path)}…";
        try
        {
            await Task.Run(() =>
            {
                if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) ResultExporter.WriteCsv(path, rows, columns);
                else ResultExporter.WriteXlsx(path, rows, summary, columns);
            });
            Status = $"Exported {rows.Count:#,##0} rows to {Path.GetFileName(path)}";
        }
        catch (Exception e) { ShowError($"Export failed: {e.Message}"); }
        finally
        {
            IsExporting = false;
            IsBusy = false;
        }
    }

    /// <summary>On closing: a slider moved in the last moment is saved too (the filter waits for the thumb to rest).</summary>
    public void FlushPendingFilter()
    {
        if (_filterTimer?.IsEnabled == true) ApplyFilter();
    }

    // ---------- Problems list (Q6) ----------

    /// <summary>Empties the problems list (they come back at the next refresh if they still apply).</summary>
    public void ClearProblems()
    {
        Errors = "";
        Status = "Problems cleared. Files that still can't be read will reappear on the next Refresh.";
    }

    // ---------- Explorer (Q3) ----------

    /// <summary>Opens Windows Explorer at the file (selected), or at its folder when the file is gone. Read only.</summary>
    public void ShowInExplorer(RowViewModel row)
    {
        string file = row.Entry.File;
        try
        {
            if (File.Exists(file))
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", file }, UseShellExecute = false });
            else if (Path.GetDirectoryName(file) is { } dir && Directory.Exists(dir))
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { dir }, UseShellExecute = false });
            else ShowError($"File and folder no longer exist: {file}");
        }
        catch (Exception e) { ShowError($"Couldn't open Explorer: {e.Message}"); }
    }
}
