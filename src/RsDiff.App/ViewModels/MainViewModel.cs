using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Export;
using RsDiff.Core.Library;
using RsDiff.Core.Profile;

namespace RsDiff.App.ViewModels;

/// <summary>User settings (%LOCALAPPDATA%\RS14Ranker\settings.json).</summary>
public sealed class AppSettings
{
    public List<string> HiddenColumns { get; set; } = [];
    /// <summary>Column headers in the order the user dragged them to (empty = the default order).</summary>
    public List<string> ColumnOrder { get; set; } = [];
    /// <summary>Widths the user dragged columns to, by header (others are fitted to their content).</summary>
    public Dictionary<string, double> ColumnWidths { get; set; } = [];
    public string? ProfileFile { get; set; }
    /// <summary>The panel with the other filters is open (the Filters button).</summary>
    public bool FiltersOpen { get; set; }
    /// <summary>The filters as they were when the app was closed (R50): buttons by name ("Lead", "Main", "Duplicates"…),
    /// slider ends ("MinDifficulty"…), the ticked tags. Missing = default.</summary>
    public Dictionary<string, bool> FilterButtons { get; set; } = [];
    public Dictionary<string, double> FilterRanges { get; set; } = [];
    public List<string> TagFilter { get; set; } = [];
    /// <summary>The column the table was last sorted by (header) and its direction (R50); null = unsorted.</summary>
    public string? SortColumn { get; set; }
    public bool SortDescending { get; set; }
    /// <summary>Filter views the player saved under a name (F9, R66).</summary>
    public List<SavedView> Views { get; set; } = [];
    /// <summary>Window size and place, and the width of the detail panel (Q9, R66); 0 = not saved yet.</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public bool WindowMaximized { get; set; }
    public double DetailWidth { get; set; }

    public static string FilePath => Path.Combine(Path.GetDirectoryName(LibraryStore.DefaultPath)!, "settings.json");

    public static AppSettings Load()
    {
        try { if (File.Exists(FilePath)) return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new()).Normalized(); }
        catch (Exception) { /* defaults */ }
        return new();
    }

    /// <summary>"null" lists in a hand-edited or damaged file would crash the start: empty instead.</summary>
    private AppSettings Normalized()
    {
        HiddenColumns ??= [];
        ColumnOrder ??= [];
        ColumnWidths ??= [];
        FilterButtons ??= [];
        FilterRanges ??= [];
        TagFilter ??= [];
        Views ??= [];
        Views.RemoveAll(v => v is null || string.IsNullOrWhiteSpace(v.Name));
        foreach (var v in Views) v.Normalize();
        return this;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception) { /* settings are a convenience */ }
    }
}

/// <summary>A saved filter view (F9, R66): search, filters and sort under a name, like Excel's sheet views.</summary>
public sealed class SavedView
{
    public string Name { get; set; } = "";
    public string Search { get; set; } = "";
    public Dictionary<string, bool> FilterButtons { get; set; } = [];
    public Dictionary<string, double> FilterRanges { get; set; } = [];
    public List<string> TagFilter { get; set; } = [];
    public string? SortColumn { get; set; }
    public bool SortDescending { get; set; }

    public void Normalize()
    {
        Search ??= "";
        FilterButtons ??= [];
        FilterRanges ??= [];
        TagFilter ??= [];
    }
}

/// <summary>Level of one track (Rocksmith, Guitar, Lead, Rhythm, Bass) for the player panel.</summary>
public sealed record TrackLevel(string Name, int Level, double Progress, string Detail, double Exp = 0, int FullCombos = 0,
    double Level100 = 0)
{
    public string LevelText => $"{Level}";
    public Avalonia.Media.Imaging.Bitmap? Icon => PathIcons.For(Name);
    public static TrackLevel Empty(string name) => new(name, 0, 0, "");
}

/// <summary>The shown rows. Replacing them all raises one "reset" instead of one event per row (filtering a library
/// of thousands of charts told the table about every single row).</summary>
public sealed class RowCollection : ObservableCollection<RowViewModel>
{
    public void ReplaceAll(IEnumerable<RowViewModel> rows)
    {
        Items.Clear();
        foreach (var r in rows) Items.Add(r);
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
            System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }
}

public partial class MainViewModel : ObservableObject
{
    private readonly List<RowViewModel> _all = [];
    private readonly Analyzer _analyzer = new();
    private readonly string _model = LibraryEntry.ModelVersion();
    private LibraryStore _store = new();
    private Dictionary<string, ArrangementStats> _stats = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private int _skipped; // archives without songs (dependency_*.psarc asset packs)
    private bool _initialized;

    public AppSettings Settings { get; } = AppSettings.Load();
    public MainViewModel()
    {
        _filtersOpen = Settings.FiltersOpen;
        RestoreFilters();
    }
    private readonly UserData _user = UserData.Load();
    public RowCollection Rows { get; } = [];
    /// <summary>Every row in the library (Rows is the filtered view); used to fit column widths.</summary>
    public IReadOnlyList<RowViewModel> AllRows => _all;
    public ObservableCollection<ProfileInfo> Profiles { get; } = [];

    [ObservableProperty] private RowViewModel? _selected;
    [ObservableProperty] private string _search = "";

    // Filter groups: paths, arrangement type, source, file state. A row shows when its button in every group is on.
    [ObservableProperty] private bool _showLead = true;
    [ObservableProperty] private bool _showRhythm = true;
    [ObservableProperty] private bool _showBass = true;
    [ObservableProperty] private bool _showMain = true;
    [ObservableProperty] private bool _showAltBonus = true;
    [ObservableProperty] private bool _showDisc = true;
    [ObservableProperty] private bool _showRs1 = true;
    [ObservableProperty] private bool _showDlc = true;
    [ObservableProperty] private bool _showCdlc = true;
    [ObservableProperty] private bool _showPresent = true;
    [ObservableProperty] private bool _showDisabled = true;
    [ObservableProperty] private bool _showDeleted;
    [ObservableProperty] private string _shownText = "";

    // Range filters (sliders). Difficulty at DifficultyCap means "no upper limit"; mastery in percent.
    public const double DifficultyCap = 15;
    [ObservableProperty] private double _minDifficulty;
    [ObservableProperty] private double _maxDifficulty = DifficultyCap;
    [ObservableProperty] private double _minMastery;
    [ObservableProperty] private double _maxMastery = 100;
    // FC EXP range (what a full combo is worth); at ExpCap = no upper limit.
    public const double ExpCap = 5000;
    [ObservableProperty] private double _minExp;
    [ObservableProperty] private double _maxExp = ExpCap;
    public string ExpRangeText => $"{MinExp:#,##0} – {(MaxExp >= ExpCap ? $"{ExpCap:#,##0}+" : MaxExp.ToString("#,##0"))}";
    public string DifficultyRangeText => $"{MinDifficulty:0.0} – {(MaxDifficulty >= DifficultyCap ? $"{DifficultyCap:0}+" : MaxDifficulty.ToString("0.0"))}";
    public string MasteryRangeText => $"{Percent(MinMastery)} – {Percent(MaxMastery)}";
    private static string Percent(double v) => Math.Abs(v - Math.Round(v)) > 1e-9 ? $"{v:0.00}%" : $"{v:0}%"; // 0.01% / 99.99% edge steps
    private DispatcherTimer? _filterTimer;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private double _progress;
    /// <summary>The status line shows a failure (R63): red with a warning sign, until the next normal message.</summary>
    [ObservableProperty] private bool _statusIsError;
    private bool _settingError;
    partial void OnStatusChanged(string value) { if (!_settingError) StatusIsError = false; }

    /// <summary>Shows a failure in the status line, in red.</summary>
    public void ShowError(string message)
    {
        _settingError = true;
        Status = "⚠ " + message;
        StatusIsError = true;
        _settingError = false;
    }

    [ObservableProperty] private string _status = "Click Load my Rocksmith library, or drop .psarc / .xml files or folders onto the window.";
    [ObservableProperty] private string _errors = "";

    // Player
    [ObservableProperty] private ProfileInfo? _selectedProfile;
    [ObservableProperty] private bool _hasProfile;
    [ObservableProperty] private TrackLevel _overall = TrackLevel.Empty("Rocksmith");
    [ObservableProperty] private TrackLevel _guitar = TrackLevel.Empty("Guitar");
    [ObservableProperty] private TrackLevel _lead = TrackLevel.Empty("Lead");
    [ObservableProperty] private TrackLevel _rhythm = TrackLevel.Empty("Rhythm");
    [ObservableProperty] private TrackLevel _bass = TrackLevel.Empty("Bass");

    public bool IsEmpty => _all.Count == 0;
    public bool HasSelection => Selected != null;
    public bool HasErrors => Errors.Length > 0;

    partial void OnSearchChanged(string value) => ApplyFilterSoon();   // once typing pauses, not per letter
    partial void OnShowLeadChanged(bool value) => ApplyFilter();
    partial void OnShowRhythmChanged(bool value) => ApplyFilter();
    partial void OnShowBassChanged(bool value) => ApplyFilter();
    partial void OnShowMainChanged(bool value) => ApplyFilter();
    partial void OnShowAltBonusChanged(bool value) => ApplyFilter();
    partial void OnShowDiscChanged(bool value) => ApplyFilter();
    partial void OnShowRs1Changed(bool value) => ApplyFilter();
    partial void OnShowDlcChanged(bool value) => ApplyFilter();
    partial void OnShowCdlcChanged(bool value) => ApplyFilter();
    partial void OnShowPresentChanged(bool value) => ApplyFilter();
    partial void OnShowDisabledChanged(bool value) => ApplyFilter();
    partial void OnShowDeletedChanged(bool value) => ApplyFilter();
    /// <summary>On: only songs that are in the library more than once (several files with the same artist, title and path).</summary>
    [ObservableProperty] private bool _onlyDuplicates;
    partial void OnOnlyDuplicatesChanged(bool value) => ApplyFilter();
    /// <summary>On: only charts with the "100% bug" (R66): the game says 100 % but the streak doesn't cover every note.
    /// Typing your real mastery takes a chart off this list.</summary>
    [ObservableProperty] private bool _onlyBroken;
    partial void OnOnlyBrokenChanged(bool value) => ApplyFilter();

    // ---- The Filters button: opens the panel with every filter but the paths ----
    [ObservableProperty] private bool _filtersOpen;
    partial void OnFiltersOpenChanged(bool value)
    {
        if (Settings.FiltersOpen == value) return;
        Settings.FiltersOpen = value;
        Settings.Save();
    }

    /// <summary>How many filters of the panel narrow the table right now (a closed panel must not hide that some do).
    /// Groups and sliders count once each; the paths are not counted, they are always in view.</summary>
    public int ActiveFilterCount =>
        (ShowMain && ShowAltBonus ? 0 : 1) + (ShowDisc && ShowRs1 && ShowDlc && ShowCdlc ? 0 : 1) +
        (ShowPresent && ShowDisabled && !ShowDeleted ? 0 : 1) + (OnlyDuplicates ? 1 : 0) + (OnlyBroken ? 1 : 0) + (HasTagFilter ? 1 : 0) +
        (MinDifficulty <= 0 && MaxDifficulty >= DifficultyCap ? 0 : 1) + (MinMastery <= 0 && MaxMastery >= 100 ? 0 : 1) +
        (MinExp <= 0 && MaxExp >= ExpCap ? 0 : 1);
    public string FiltersButtonText => ActiveFilterCount is > 0 and var n ? $"Filters ({n})" : "Filters";
    /// <summary>Shows the × on the Filters button (R67).</summary>
    public bool HasActiveFilters => ActiveFilterCount > 0;

    // ---- Tag filter: rows with any of the chosen tags ----
    private List<string> _tagFilter = [];
    public IReadOnlyList<string> TagFilter => _tagFilter;
    public string TagFilterText => _tagFilter.Count == 0 ? "Tags…" : "Tags: " + string.Join(", ", _tagFilter);
    public bool HasTagFilter => _tagFilter.Count > 0;

    /// <summary>Shows only rows that have at least one of these tags (none = no tag filter). The chosen tags are then
    /// shown first in each row's tags, so sorting by Tags groups the rows by them (R45).</summary>
    public void SetTagFilter(IEnumerable<string> tags)
    {
        _tagFilter = tags.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var r in _all) r.SetTagsFirst(_tagFilter);
        OnPropertyChanged(nameof(TagFilterText));
        OnPropertyChanged(nameof(HasTagFilter));
        ApplyFilter();
    }

    private bool _batch;
    /// <summary>Right-click on a filter button: show only that one in its group (right-click again for all).</summary>
    public void Solo(string name)
    {
        string[][] groups =
        [
            ["Lead", "Rhythm", "Bass"], ["Main", "AltBonus"], ["Disc", "Rs1", "Dlc", "Cdlc"], ["Present", "Disabled", "Deleted"],
        ];
        var group = groups.FirstOrDefault(g => g.Contains(name));
        if (group is null) return;
        var props = group.ToDictionary(n => n, n => GetType().GetProperty("Show" + n)!);
        bool alreadySolo = group.All(n => (bool)props[n].GetValue(this)! == (n == name));
        _batch = true;
        foreach (var n in group) props[n].SetValue(this, alreadySolo || n == name);
        _batch = false;
        ApplyFilter();
    }
    partial void OnMinDifficultyChanged(double value) { OnPropertyChanged(nameof(DifficultyRangeText)); ApplyFilterSoon(); }
    partial void OnMaxDifficultyChanged(double value) { OnPropertyChanged(nameof(DifficultyRangeText)); ApplyFilterSoon(); }
    partial void OnMinMasteryChanged(double value) { OnPropertyChanged(nameof(MasteryRangeText)); ApplyFilterSoon(); }
    partial void OnMaxMasteryChanged(double value) { OnPropertyChanged(nameof(MasteryRangeText)); ApplyFilterSoon(); }
    partial void OnMinExpChanged(double value) { OnPropertyChanged(nameof(ExpRangeText)); ApplyFilterSoon(); }
    partial void OnMaxExpChanged(double value) { OnPropertyChanged(nameof(ExpRangeText)); ApplyFilterSoon(); }

    /// <summary>Right-click on a slider: back to its full range.</summary>
    public void ResetRange(string which)
    {
        switch (which)
        {
            case "Difficulty": MinDifficulty = 0; MaxDifficulty = DifficultyCap; break;
            case "Mastery": MinMastery = 0; MaxMastery = 100; break;
            case "Exp": MinExp = 0; MaxExp = ExpCap; break;
        }
    }

    public void ResetRanges()
    {
        MinDifficulty = 0; MaxDifficulty = DifficultyCap; MinMastery = 0; MaxMastery = 100; MinExp = 0; MaxExp = ExpCap;
    }

    /// <summary>Slider drags change the range many times a second: filter once the thumb rests for a moment.</summary>
    private void ApplyFilterSoon()
    {
        _filterTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) =>
        {
            _filterTimer!.Stop();
            ApplyFilter();
        });
        _filterTimer.Stop();
        _filterTimer.Start();
    }
    partial void OnErrorsChanged(string value) => OnPropertyChanged(nameof(HasErrors));

    // The row the player last picked: filtering may hide it (the first shown row is selected meanwhile), but when it
    // is shown again it is selected again and scrolled to (R36).
    private RowViewModel? _picked;
    private bool _selectingForFilter;

    partial void OnSelectedChanged(RowViewModel? value)
    {
        if (!_selectingForFilter && value != null && (IsUserSelecting?.Invoke() ?? true)) _picked = value;
        OnPropertyChanged(nameof(HasSelection));
        if (value is { Details: null, DetailsError: null } row && !row.Entry.Deleted) _ = LoadDetailsAsync(row);
    }

    partial void OnSelectedProfileChanged(ProfileInfo? value)
    {
        if (!_initialized) return;
        Settings.ProfileFile = value?.File;
        Settings.Save();
        _ = LoadProfileAsync();
    }

    // ---- The filters are remembered between runs (R50) ----

    /// <summary>Puts back the saved filters (the fields directly: nothing is shown yet, so nothing needs to know).</summary>
#pragma warning disable MVVMTK0034   // the fields on purpose: no change events before the window exists
    private void RestoreFilters()
    {
        var b = Settings.FilterButtons;
        bool B(string name, bool fallback) => b.TryGetValue(name, out var v) ? v : fallback;
        _showLead = B("Lead", true); _showRhythm = B("Rhythm", true); _showBass = B("Bass", true);
        _showMain = B("Main", true); _showAltBonus = B("AltBonus", true);
        _showDisc = B("Disc", true); _showRs1 = B("Rs1", true); _showDlc = B("Dlc", true); _showCdlc = B("Cdlc", true);
        _showPresent = B("Present", true); _showDisabled = B("Disabled", true); _showDeleted = B("Deleted", false);
        _onlyDuplicates = B("Duplicates", false);
        _onlyBroken = B("Broken", false);
        var r = Settings.FilterRanges;
        double R(string name, double fallback, double max) => r.TryGetValue(name, out var v) && double.IsFinite(v) ? Math.Clamp(v, 0, max) : fallback;
        _minDifficulty = R("MinDifficulty", 0, DifficultyCap); _maxDifficulty = R("MaxDifficulty", DifficultyCap, DifficultyCap);
        _minMastery = R("MinMastery", 0, 100); _maxMastery = R("MaxMastery", 100, 100);
        _minExp = R("MinExp", 0, ExpCap); _maxExp = R("MaxExp", ExpCap, ExpCap);
        if (_minDifficulty > _maxDifficulty) (_minDifficulty, _maxDifficulty) = (0, DifficultyCap);
        if (_minMastery > _maxMastery) (_minMastery, _maxMastery) = (0, 100);
        if (_minExp > _maxExp) (_minExp, _maxExp) = (0, ExpCap);
        _tagFilter = Settings.TagFilter.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }
#pragma warning restore MVVMTK0034

    /// <summary>Saves the filters when they differ from the saved ones (ApplyFilter runs for searches too).</summary>
    private Dictionary<string, bool> FilterButtonsNow() => new()
    {
        ["Lead"] = ShowLead, ["Rhythm"] = ShowRhythm, ["Bass"] = ShowBass, ["Main"] = ShowMain, ["AltBonus"] = ShowAltBonus,
        ["Disc"] = ShowDisc, ["Rs1"] = ShowRs1, ["Dlc"] = ShowDlc, ["Cdlc"] = ShowCdlc,
        ["Present"] = ShowPresent, ["Disabled"] = ShowDisabled, ["Deleted"] = ShowDeleted, ["Duplicates"] = OnlyDuplicates,
        ["Broken"] = OnlyBroken,
    };

    private Dictionary<string, double> FilterRangesNow() => new()
    {
        ["MinDifficulty"] = MinDifficulty, ["MaxDifficulty"] = MaxDifficulty, ["MinMastery"] = MinMastery,
        ["MaxMastery"] = MaxMastery, ["MinExp"] = MinExp, ["MaxExp"] = MaxExp,
    };

    private void SaveFilters()
    {
        var buttons = FilterButtonsNow();
        var ranges = FilterRangesNow();
        bool same = buttons.Count == Settings.FilterButtons.Count && buttons.All(kv => Settings.FilterButtons.GetValueOrDefault(kv.Key) == kv.Value)
            && ranges.Count == Settings.FilterRanges.Count && ranges.All(kv => Settings.FilterRanges.TryGetValue(kv.Key, out var v) && v == kv.Value)
            && Settings.TagFilter.SequenceEqual(_tagFilter);
        if (same) return;
        Settings.FilterButtons = buttons;
        Settings.FilterRanges = ranges;
        Settings.TagFilter = [.. _tagFilter];
        Settings.Save();
    }

    private void ApplyFilter()
    {
        if (_batch) return;
        SaveFilters();
        _filterTimer?.Stop();
        var keep = _picked;   // the player's choice; otherwise the first row in the table's order (R52)
        var filter = new RowFilter(ShowLead, ShowRhythm, ShowBass, ShowMain, ShowAltBonus,
            ShowDisc, ShowRs1, ShowDlc, ShowCdlc, ShowPresent, ShowDisabled, ShowDeleted,
            MinDifficulty, MaxDifficulty >= DifficultyCap ? double.MaxValue : MaxDifficulty, MinMastery / 100, MaxMastery / 100,
            MinExp, MaxExp >= ExpCap ? double.MaxValue : MaxExp,
            OnlyDuplicates, OnlyBroken, _tagFilter);
        var terms = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // From here on selections are automatic: while the rows are replaced the table selects a row by itself and
        // writes it back, which counted as the player's pick (R52: the start-up stuck to that row).
        _selectingForFilter = true;
        Rows.ReplaceAll(_all.Where(r => r.Matches(terms, filter)));
        UpdateShownText();
        OnPropertyChanged(nameof(FiltersButtonText));
        OnPropertyChanged(nameof(HasActiveFilters));
        // Otherwise the first row as the table shows it (sorted), not the first in loading order (R51).
        Selected = keep != null && Rows.Contains(keep) ? keep : FirstShown?.Invoke() ?? Rows.FirstOrDefault();
        _selectingForFilter = false;
        RowsFiltered?.Invoke();
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>The totals line under the table, like Excel's status bar: how many rows the filters show and, with a
    /// profile, their full combos, earned EXP and EXP still to gain. Each chart once (the best of its versions), like
    /// the levels.</summary>
    private void UpdateShownText()
    {
        if (_all.Count == 0) { ShownText = ""; return; }
        string text = $"{Rows.Count:#,##0} of {_all.Count:#,##0} shown";
        if (SelectedProfile != null && Rows.Count > 0)
        {
            var charts = OnePerChart(Rows).ToList();
            int fc = charts.Count(r => r.Progress?.FullCombo == true);
            double exp = charts.Sum(r => r.Progress?.Exp ?? 0), left = charts.Sum(r => r.ExpLeft ?? 0);
            text += $"  ·  {fc:#,##0} FC  ·  {exp:#,##0} EXP  ·  {left:#,##0} to gain";
        }
        ShownText = text;
    }

    // ---------- Start-up: saved library, profile, rescan ----------

    /// <summary>Shows the saved library at once, loads the profile, then checks the added folders for new,
    /// changed or deleted files and analyses only those.</summary>
    public async Task InitializeAsync()
    {
        if (_user.LoadProblem is { } problem) AddErrors([problem]);
        _store = await Task.Run(() =>
        {
            var store = LibraryStore.Load();
            foreach (var e in store.Entries) e.Deleted = e.Replaced || !File.Exists(e.File);
            return store;
        });
        if (_store.LoadProblem is { } libraryProblem)
        {
            AddErrors([libraryProblem]);
            ShowError("Couldn't read your saved library (see below).");
        }
        SetRows(_store.Entries);

        foreach (var p in await Task.Run(RocksmithProfile.Find)) Profiles.Add(p);
        // A profile file the player picked himself earlier (not in Steam's place).
        if (Settings.ProfileFile is { Length: > 0 } own && File.Exists(own)
            && !Profiles.Any(p => string.Equals(p.File, own, StringComparison.OrdinalIgnoreCase)))
            Profiles.Add(RocksmithProfile.FromFile(own));
        SelectedProfile = Profiles.FirstOrDefault(p => string.Equals(p.File, Settings.ProfileFile, StringComparison.OrdinalIgnoreCase))
                          ?? Profiles.FirstOrDefault();
        _initialized = true;
        await LoadProfileAsync();

        if (_store.Roots.Count > 0) await ScanAsync(_store.Roots.ToList(), addRoots: false);
        else Status = _all.Count > 0 ? StatusSummary() : Status;
        // Files dropped on the exe: added once the saved library is there (adding them first raced with loading it).
        _started = true;
        if (StartupPaths.Count > 0) await AddPathsAsync(StartupPaths.ToList());
    }

    private bool _started;

    /// <summary>Files or folders given to a second start of the app (R81: it hands them to this window).</summary>
    public Task OpenPathsAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return Task.CompletedTask;
        if (_started) return AddPathsAsync(paths);
        StartupPaths.AddRange(paths);   // still starting: added at the end of it
        return Task.CompletedTask;
    }

    /// <summary>Files or folders given on the command line (dropped on the exe); added at the end of start-up.</summary>
    public List<string> StartupPaths { get; } = [];

    /// <summary>Adds problem lines to the list shown at the bottom, each only once (a file that can't be read is tried
    /// again at every refresh).</summary>
    private void AddErrors(IEnumerable<string> lines)
    {
        var have = Errors.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var add = lines.SelectMany(l => l.Split('\n', StringSplitOptions.RemoveEmptyEntries)).Where(have.Add).ToList();
        if (add.Count > 0) Errors += string.Join("\n", add) + "\n";
    }

    /// <summary>For problems outside the view model (an unexpected error caught by the app).</summary>
    public void ReportProblem(string text) => AddErrors([text]);

    // ---- The profile is read again when Rocksmith (or Steam) saves it ----
    private FileSystemWatcher? _profileWatcher;
    private string? _watchedProfile;
    private DispatcherTimer? _profileTimer;

    private void WatchProfile(string? file)
    {
        if (string.Equals(file, _watchedProfile, StringComparison.OrdinalIgnoreCase)) return;
        _profileWatcher?.Dispose();
        _profileWatcher = null;
        _watchedProfile = file;
        if (file is null) return;
        try
        {
            var w = new FileSystemWatcher(Path.GetDirectoryName(file)!, Path.GetFileName(file))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
            };
            void Changed(object? s, FileSystemEventArgs e) => Dispatcher.UIThread.Post(ProfileChangedSoon);
            w.Changed += Changed;
            w.Created += Changed;
            w.Renamed += (s, e) => Changed(s, e);
            w.EnableRaisingEvents = true;
            _profileWatcher = w;
        }
        catch (Exception) { /* no watching (odd folder): Refresh still reads it */ }
    }

    /// <summary>A save is several writes: wait until they stop for two seconds.</summary>
    private void ProfileChangedSoon()
    {
        _profileTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, async (_, _) =>
        {
            _profileTimer!.Stop();
            if (IsBusy) { ProfileChangedSoon(); return; }   // after the scan
            await LoadProfileAsync();
            ApplyFilterSoon();
            if (_profileRead) Status = $"Profile updated and reloaded ({DateTime.Now:HH:mm}).";
        });
        _profileTimer.Stop();
        _profileTimer.Start();
    }

    public async Task LoadProfileAsync()
    {
        HasProfile = SelectedProfile != null;
        WatchProfile(SelectedProfile?.File);
        if (SelectedProfile is not { } p)
        {
            _stats = new(StringComparer.OrdinalIgnoreCase);
            _favorites = new(StringComparer.OrdinalIgnoreCase);
            _statsFile = null;
            _profileRead = true;
            UpdateProgress();
            ApplyFilter();
            return;
        }
        int seq = ++_profileLoads;
        try
        {
            var read = await Task.Run(() => RocksmithProfile.Read(p.File));
            if (seq != _profileLoads) return;   // another profile was chosen meanwhile: its read wins
            (_stats, _favorites) = read;
            _statsFile = p.File;
            _profileRead = true;
        }
        catch (Exception e)
        {
            if (seq != _profileLoads) return;
            // Couldn't read it (e.g. the game is saving): keep what was read before from the same profile, and don't
            // let the scan treat "no progress known" as "no progress" (it drops deleted charts without progress).
            if (!string.Equals(_statsFile, p.File, StringComparison.OrdinalIgnoreCase))
            {
                _stats = new(StringComparer.OrdinalIgnoreCase);
                _favorites = new(StringComparer.OrdinalIgnoreCase);
                _statsFile = null;
            }
            _profileRead = false;
            AddErrors([$"Profile {p.Name}: {e.Message}"]);
        }
        UpdateProgress();
        // Filter and sort again with the scores (R52): the mastery/EXP sliders and a sort by Mastery, EXP, To gain or
        // Last played were applied before the profile was read, and picked the first row then.
        ApplyFilter();
    }

    private string? _statsFile;      // the profile file _stats came from
    private int _profileLoads;       // counts profile reads: only the newest one is used
    private bool _profileRead;       // the selected profile was read (or there is none): _stats is the whole truth

    /// <summary>A deleted chart is kept in the library while the player has progress on it (profile or typed in), and
    /// while the profile couldn't be read. Progress made on an earlier, identical version counts too: its score is
    /// carried here (Aliases), and that version's own entry already left the library.</summary>
    private bool KeepDeleted(LibraryEntry e) =>
        !_profileRead || _stats.ContainsKey(e.PersistentId) || _user.Mastery.ContainsKey(UserData.Key(e))
        || e.ContentId.Length > 0 && _store.Aliases.TryGetValue(e.ContentId, out var ids) && ids.Any(_stats.ContainsKey)
        || ScoredElsewhere(e);

    /// <summary>R81: whether the chart may have a score in a profile that isn't the chosen one. Without a profile (Steam
    /// not found this time) nothing is known, so every deleted chart stays if there ever was one; with another profile
    /// chosen, that of each other profile's history. Those charts used to leave the library for good.</summary>
    private bool ScoredElsewhere(LibraryEntry e)
    {
        if (SelectedProfile is not { } p) return History.Profiles.Count > 0;
        string mine = HistoryId(p.File), key = ChartKey(e);
        return History.Profiles.Any(h => !h.Key.Equals(mine, StringComparison.OrdinalIgnoreCase)
            && h.Value.Last.TryGetValue(key, out var last) && last.Mastery > 0);
    }

    /// <summary>Mastery / full combo / EXP for every row, and the levels. EXP counts each arrangement once
    /// (several files can hold the same chart, e.g. an old disabled version).</summary>
    private void UpdateProgress()
    {
        foreach (var r in _all)
        {
            var s = r.Entry.PersistentId.Length > 0 && _stats.TryGetValue(r.Entry.PersistentId, out var st) ? st : null;
            // The same chart, note for note, under another PersistentID (an earlier version of the CDLC): its score
            // counts here too when it is the better one.
            bool carried = false;
            if (r.Entry.ContentId.Length > 0 && _store.Aliases.TryGetValue(r.Entry.ContentId, out var ids))
                foreach (var id in ids)
                    if (!id.Equals(r.Entry.PersistentId, StringComparison.OrdinalIgnoreCase) && _stats.TryGetValue(id, out var other)
                        && Core.Library.Progress.IsBetter(r.Entry, s, other))
                    {
                        s = other;
                        carried = true;
                    }
            double? edited = _user.Mastery.TryGetValue(UserData.Key(r.Entry), out var m) ? m : null;
            var progress = s is null && edited is null ? null : Core.Library.Progress.For(r.Entry, s, null, edited);
            r.Progress = carried && progress is { Edited: false } ? progress with { Carried = true } : progress;
            r.Favorite = r.Entry.SongKey.Length > 0 && _favorites.Contains(r.Entry.SongKey);
        }
        var played = OnePerChart(_all.Where(r => r.Progress is { Exp: > 0 })).ToList();
        var counted = played.ToHashSet();
        foreach (var r in _all) r.ExpCounted = r.Progress is not { Exp: > 0 } || counted.Contains(r);

        TrackLevel Track(string name, Func<RowViewModel, bool> include)
        {
            var rows = played.Where(include).ToList();
            double exp = rows.Sum(r => r.Progress!.Exp);
            int fcs = rows.Count(r => r.Progress!.FullCombo);
            double level100 = Core.Library.Progress.Level100(name);
            var (level, toNext) = Core.Library.Progress.Level(exp, level100);
            string next = $" · {Core.Library.Progress.ExpForLevel(level + 1, level100) - exp:#,##0} EXP to Level {level + 1}";
            return new TrackLevel(name, level, toNext * 100, $"{exp:#,##0} EXP · {fcs} FC{next}", exp, fcs, level100);
        }

        bool has = SelectedProfile != null;
        Overall = has ? Track("Rocksmith", _ => true) : TrackLevel.Empty("Rocksmith");
        Guitar = has ? Track("Guitar", r => r.PathKind is "Lead" or "Rhythm") : TrackLevel.Empty("Guitar");
        Lead = has ? Track("Lead", r => r.PathKind == "Lead") : TrackLevel.Empty("Lead");
        Rhythm = has ? Track("Rhythm", r => r.PathKind == "Rhythm") : TrackLevel.Empty("Rhythm");
        Bass = has ? Track("Bass", r => r.PathKind == "Bass") : TrackLevel.Empty("Bass");
        UpdateShownText();
        RecordHistory();
    }

    private RowViewModel NewRow(LibraryEntry e)
    {
        var row = new RowViewModel(e);
        if (_user.Tags.TryGetValue(UserData.Key(e), out var tags)) row.Tags = string.Join(", ", tags);
        row.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(RowViewModel.Tags)) SaveTags(row); };
        string key = UserData.Key(e);
        row.SetUpCustom(new CustomCells(id => _user.GetValue(key, id), (id, v) => SetCustomValue(key, id, v)), () => _user.Columns);
        row.Favorite = e.SongKey.Length > 0 && _favorites.Contains(e.SongKey);
        row.PathOverride = _user.PathOverride.TryGetValue(key, out var kind) ? kind : null;
        if (_tagFilter.Count > 0) row.SetTagsFirst(_tagFilter);
        return row;
    }

    // ---- The player's own columns ----

    /// <summary>The player's own columns, in the order they were added.</summary>
    public IReadOnlyList<CustomColumn> CustomColumns => _user.Columns;

    /// <summary>Raised after the shown rows changed (filter/search): the window scrolls to the selected row.</summary>
    public event Action? RowsFiltered;
    /// <summary>After the table has laid out its rows (it selects one by itself then): unless the player picked a row,
    /// the first row in the table's order is selected (R52).</summary>
    public void SelectFirstUnlessPicked()
    {
        if (_picked != null && Rows.Contains(_picked)) return;
        if (FirstShown?.Invoke() is not { } first || first == Selected) return;
        _selectingForFilter = true;
        Selected = first;
        _selectingForFilter = false;
    }

    /// <summary>Whether a selection now comes from the player (a click on a row or a key in the table, set by the
    /// window). The table also selects rows by itself while it lays them out; those aren't picks (R52).</summary>
    public Func<bool>? IsUserSelecting { get; set; }
    /// <summary>The first row in the table's current order (set by the window).</summary>
    public Func<RowViewModel?>? FirstShown { get; set; }

    /// <summary>Raised when a value the player edits changed (tags, own columns): the window refits widths/alignment.</summary>
    public event Action? ValuesChanged;

    /// <summary>Raised when a column is added, renamed or removed (the window rebuilds its table columns).</summary>
    public event Action? CustomColumnsChanged;

    public CustomColumn AddCustomColumn(string name, bool isCheck, List<string>? options = null)
    {
        var col = _user.AddColumn(name, isCheck, options);
        SaveUser("column");
        ColumnsChanged();
        return col;
    }

    public void RenameCustomColumn(CustomColumn col, string name)
    {
        string old = col.Name;
        col.Name = name.Trim();
        // Hidden columns and the column order are remembered by name.
        for (int i = 0; i < Settings.ColumnOrder.Count; i++) if (Settings.ColumnOrder[i] == old) Settings.ColumnOrder[i] = col.Name;
        if (Settings.HiddenColumns.Remove(old)) Settings.HiddenColumns.Add(col.Name);
        if (Settings.ColumnWidths.Remove(old, out var width)) Settings.ColumnWidths[col.Name] = width;
        if (Settings.SortColumn == old) Settings.SortColumn = col.Name;
        foreach (var v in Settings.Views) if (v.SortColumn == old) v.SortColumn = col.Name;
        Settings.Save();
        SaveUser("column");
        ColumnsChanged();
    }

    /// <summary>Changes a list column's choices (values already chosen stay, even if no longer a choice).</summary>
    public void SetListOptions(CustomColumn col, List<string> options)
    {
        col.Options = options;
        SaveUser("column");
        ColumnsChanged();
    }

    // ---- Path the player says a chart counts as ----

    /// <summary>Sets the path a chart counts as (Lead / Rhythm / Bass), or null for the detected one; levels follow.</summary>
    public void SetPathOverride(RowViewModel row, string? kind)
    {
        string key = UserData.Key(row.Entry);
        if (kind == row.Entry.PathKind) kind = null;   // same as detected: nothing to remember
        SetPathOverride(key, kind, $"{row.Title} ({row.Entry.Path})");
    }

    private void SetPathOverride(string key, string? kind, string what)
    {
        string? before = _user.PathOverride.TryGetValue(key, out var b) ? b : null;
        if (before == kind) return;
        if (kind is null) _user.PathOverride.Remove(key); else _user.PathOverride[key] = kind;
        SaveUser("path");
        foreach (var r in _all.Where(r => UserData.Key(r.Entry) == key)) r.PathOverride = kind;
        Record($"path of {what}", key, () => SetPathOverride(key, before, what), () => SetPathOverride(key, kind, what));
        UpdateProgress();
        ApplyFilterSoon();
    }

    // ---- Undo / redo (Ctrl+Z, Ctrl+Y / Ctrl+Shift+Z) of values the player changed ----

    private sealed record UndoStep(string What, string Key, Action Undo, Action Redo);
    private readonly Stack<UndoStep> _undo = new(), _redo = new();
    private bool _replaying;

    private void Record(string what, string key, Action undo, Action redo)
    {
        if (_replaying) return;
        if (_undoBatch != null) { _undoBatch.Add(new UndoStep(what, key, undo, redo)); return; }
        _undo.Push(new UndoStep(what, key, undo, redo));
        _redo.Clear();
    }

    private List<UndoStep>? _undoBatch;

    /// <summary>Runs several changes as one undo step (e.g. Delete on many selected rows).</summary>
    public void AsOneStep(string what, Action changes)
    {
        _undoBatch = [];
        try { changes(); }
        finally
        {
            var steps = _undoBatch;
            _undoBatch = null;
            if (steps.Count == 1) Record(steps[0].What, steps[0].Key, steps[0].Undo, steps[0].Redo);
            else if (steps.Count > 1)
                Record(what, steps[0].Key,
                    () => { for (int i = steps.Count - 1; i >= 0; i--) steps[i].Undo(); },
                    () => { foreach (var st in steps) st.Redo(); });
        }
    }

    public bool Undo() => Replay(_undo, _redo, "Undone");
    public bool Redo() => Replay(_redo, _undo, "Redone");

    private bool Replay(Stack<UndoStep> from, Stack<UndoStep> to, string verb)
    {
        if (from.Count == 0) { Status = verb == "Undone" ? "Nothing to undo." : "Nothing to redo."; return false; }
        var step = from.Pop();
        _replaying = true;
        try { (verb == "Undone" ? step.Undo : step.Redo)(); }
        finally { _replaying = false; }
        to.Push(step);
        Status = $"{verb}: {step.What}";
        // Show the chart that changed, like Excel jumps to the cell.
        if (Rows.FirstOrDefault(r => UserData.Key(r.Entry) == step.Key) is { } row) Selected = row;
        return true;
    }

    public void RemoveCustomColumn(CustomColumn col)
    {
        _user.RemoveColumn(col.Id);
        Settings.ColumnOrder.Remove(col.Name);
        Settings.HiddenColumns.Remove(col.Name);
        Settings.ColumnWidths.Remove(col.Name);
        Settings.Save();
        SaveUser("column");
        ColumnsChanged();
        foreach (var r in _all) r.Custom.Changed();
    }

    private void ColumnsChanged()
    {
        foreach (var r in _all) r.RefreshCustomFields();
        CustomColumnsChanged?.Invoke();
    }

    /// <summary>Saves a value in one of the player's columns; the same chart in other files shows it too.</summary>
    private void SetCustomValue(string key, string columnId, string? value)
    {
        // The column may be gone (removed after this edit, then Ctrl+Z): nothing to put back.
        if (!_user.Columns.Any(c => c.Id == columnId)) return;
        string before = _user.GetValue(key, columnId) ?? "";
        string after = (value ?? "").Trim();
        if (before == after) return;
        _user.SetValue(key, columnId, after);
        string name = _user.Columns.FirstOrDefault(c => c.Id == columnId)?.Name ?? "a column";
        var row = _all.FirstOrDefault(r => UserData.Key(r.Entry) == key);
        Record($"{name} of {(row is null ? "a chart" : Describe(row))}", key,
            () => SetCustomValue(key, columnId, before), () => SetCustomValue(key, columnId, after));
        SaveUser("value");
        foreach (var r in _all.Where(r => UserData.Key(r.Entry) == key)) r.Custom.Changed();
        ValuesChanged?.Invoke();
    }

    /// <summary>Writes the settings and your data now (before a backup is made of them).</summary>
    public void SaveNow()
    {
        Settings.Save();
        SaveUser("your data");
    }

    private void SaveUser(string what)
    {
        try { _user.Save(); }
        catch (Exception e) { AddErrors([$"Couldn't save {what}: {e.Message}"]); }
    }

    /// <summary>Saves a row's tags (the same chart in other files gets them too).</summary>
    private void SaveTags(RowViewModel row)
    {
        var tags = UserData.Parse(row.Tags);
        string key = UserData.Key(row.Entry);
        string before = _user.Tags.TryGetValue(key, out var old) ? string.Join(", ", old) : "";
        if (tags.Count == 0) _user.Tags.Remove(key); else _user.Tags[key] = tags;
        string text = string.Join(", ", tags);
        foreach (var r in _all.Where(r => r != row && UserData.Key(r.Entry) == key && r.Tags != text)) r.Tags = text;
        SaveUser("tags");
        if (before != text) ValuesChanged?.Invoke();
        if (before != text)
            Record($"tags of {Describe(row)}", key, () => SetTags(key, before), () => SetTags(key, text));
    }

    private void SetTags(string key, string text)
    {
        var rows = _all.Where(r => UserData.Key(r.Entry) == key).ToList();
        if (rows.Count > 0) rows[0].Tags = text;   // saves (and updates the other files)
        else
        {
            var tags = UserData.Parse(text);
            if (tags.Count == 0) _user.Tags.Remove(key); else _user.Tags[key] = tags;
            SaveUser("tags");
        }
    }

    /// <summary>Adds a tag to every chosen chart (or removes it), keeping their other tags. One undo step.</summary>
    public void ChangeTag(IReadOnlyList<RowViewModel> rows, string tag, bool add)
    {
        tag = tag.Trim().Trim(',').Trim();
        if (tag.Length == 0 || rows.Count == 0) return;
        int changed = 0;
        AsOneStep($"{(add ? "adding" : "removing")} the tag \"{tag}\" ({rows.Count} chart(s))", () =>
        {
            foreach (var key in rows.Select(r => UserData.Key(r.Entry)).Distinct())
            {
                var tags = _user.Tags.TryGetValue(key, out var t) ? [.. t] : new List<string>();
                bool has = tags.Any(x => x.Equals(tag, StringComparison.OrdinalIgnoreCase));
                if (add == has) continue;
                if (add) tags.Add(tag); else tags.RemoveAll(x => x.Equals(tag, StringComparison.OrdinalIgnoreCase));
                SetTags(key, string.Join(", ", tags));
                changed++;
            }
        });
        Status = changed == 0
            ? (add ? $"All selected charts already have the tag \"{tag}\"." : $"None of the selected charts have the tag \"{tag}\".")
            : $"{(add ? "Added" : "Removed")} the tag \"{tag}\" {(add ? "to" : "from")} {changed} chart(s). Press Ctrl+Z to undo.";
    }

    /// <summary>Reads a typed or pasted mastery: "99.5", "99,5", "99.5 %", "100"; empty = use the game's value (null).
    /// False for anything else.</summary>
    public static bool TryParseMastery(string? text, out double? mastery)
    {
        mastery = null;
        // "%99,5" is how a Turkish Windows writes a percentage (copied from the table or Excel).
        string t = (text ?? "").Trim().Trim('%').Trim().Replace(',', '.');
        if (t.Length == 0) return true;
        if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            || !double.IsFinite(v) || v < 0 || v > 100) return false;
        mastery = v / 100;
        return true;
    }

    /// <summary>Reads a pasted tick: ✓, 1, x, yes, TRUE; 0, no, FALSE or nothing = unticked. Excel in Turkish writes
    /// DOĞRU / YANLIŞ (R81). False for anything else.</summary>
    public static bool TryParseTick(string? text, out bool ticked)
    {
        string t = (text ?? "").Trim().ToLowerInvariant();
        ticked = t is "✓" or "1" or "x" or "yes" or "true" or "doğru" or "evet";
        return ticked || t is "" or "0" or "no" or "false" or "–" or "-" or "yanlış" or "yanliş" or "hayır" or "hayir";
    }

    private static string Describe(RowViewModel r) => $"{r.Title} ({r.Path})";

    /// <summary>Sets (or with null clears) the player's own mastery for a chart, then recomputes EXP and levels.</summary>
    public void SetMastery(RowViewModel row, double? mastery) => SetMastery(UserData.Key(row.Entry), mastery, Describe(row));

    private void SetMastery(string key, double? mastery, string what)
    {
        double? before = _user.Mastery.TryGetValue(key, out var b) ? b : null;
        if (mastery is { } bad && !double.IsFinite(bad)) return;   // "NaN" would break EXP and saving
        if (mastery is { } m) mastery = Math.Clamp(m, 0, 1);
        if (before == mastery) return;
        if (mastery is { } v) _user.Mastery[key] = v; else _user.Mastery.Remove(key);
        Record($"mastery of {what}", key, () => SetMastery(key, before, what), () => SetMastery(key, mastery, what));
        SaveUser("mastery");
        UpdateProgress();
        ApplyFilterSoon();
    }

    /// <summary>Every tag in use with the number of charts that have it, for the Tags window.</summary>
    public Dictionary<string, int> TagCounts => _user.Tags.Values.SelectMany(t => t.Distinct(StringComparer.OrdinalIgnoreCase))
        .GroupBy(t => t, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.First(), g => g.Count(), StringComparer.OrdinalIgnoreCase);

    /// <summary>All tags in use, for the tag filter.</summary>
    public IEnumerable<string> AllTags => _user.Tags.Values.SelectMany(t => t).Distinct(StringComparer.OrdinalIgnoreCase).Order();

    // ---- One count per chart: duplicates (same PersistentID in several files) and CDLC versions ----

    /// <summary>CDLC versions of one chart have different PersistentIDs (Kino – Calm Night v2 and v2.1, R37), so they
    /// are matched by artist, title, path and charter: the same song charted by someone else is a different chart and
    /// counts on its own (R39: The Warning by Shiroo and by Jessiecat). Official charts (and the rest) by PersistentID.</summary>
    private static string Norm(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string ChartKey(LibraryEntry e)
    {
        return e.Official == true || e.Source != "CDLC" ? "id:" + (e.PersistentId.Length > 0 ? e.PersistentId : UserData.Key(e))
            : $"cdlc:{Norm(e.Artist)}|{Norm(e.Title)}|{e.Path}|{Norm(e.Author)}" + (e.PathNumber > 1 ? $"#{e.PathNumber}" : "");   // R81: a second "Alt. Lead" is its own chart
    }

    private static Version VersionOf(LibraryEntry e) =>
        Version.TryParse(e.Version.Contains('.') ? e.Version : e.Version + ".0", out var v) ? v : new Version(0, 0);

    /// <summary>Each chart once: the file whose progress earned the most EXP (user R37: "best of the versions"), the
    /// newest version on a tie.</summary>
    private static IEnumerable<RowViewModel> OnePerChart(IEnumerable<RowViewModel> rows)
    {
        static RowViewModel Best(IEnumerable<RowViewModel> g) => g
            .OrderByDescending(r => r.Progress?.Exp ?? 0).ThenByDescending(r => VersionOf(r.Entry)).ThenByDescending(r => r.Entry.FileTicks)
            .First();
        // Then once per content: note-for-note identical charts under different ids (v0.39) are one chart too.
        return rows.GroupBy(r => ChartKey(r.Entry)).Select(Best)
            .GroupBy(r => r.Entry.ContentId.Length > 0 ? "c:" + r.Entry.ContentId : "k:" + ChartKey(r.Entry)).Select(Best);
    }

    /// <summary>Marks songs that are in the library more than once: the same artist, title and path in several files
    /// (another charter's version, a copy in another folder, an RS1 import of a DLC…). Deleted files don't count.</summary>
    private void MarkDuplicates()
    {
        foreach (var r in _all) r.IsDuplicate = false;
        foreach (var g in _all.Where(r => !r.Entry.Deleted).GroupBy(r => $"{Norm(r.Artist)}|{Norm(r.Title)}|{r.Entry.Path}"))
            if (g.Select(r => r.Entry.File).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
                foreach (var r in g) r.IsDuplicate = true;
    }

    /// <summary>What the player saved for a chart (tags, own columns, chosen path) follows it to a new file: to a
    /// note-for-note identical arrangement (then a typed mastery too), else to a newer version of the same CDLC.</summary>
    private void CarryUserData(IReadOnlyList<LibraryEntry> fresh, IReadOnlyList<LibraryEntry> all)
    {
        if (fresh.Count == 0) return;
        var withData = all.Where(e => _user.HasAny(UserData.Key(e))).ToList();
        if (withData.Count == 0) return;
        var byContent = withData.Where(e => e.ContentId.Length > 0).ToLookup(e => e.ContentId, StringComparer.OrdinalIgnoreCase);
        var byChart = withData.ToLookup(ChartKey);
        bool changed = false;
        foreach (var e in fresh)
        {
            string key = UserData.Key(e);
            if (_user.HasAny(key)) continue;
            var same = e.ContentId.Length > 0 ? byContent[e.ContentId].FirstOrDefault(o => UserData.Key(o) != key) : null;
            string chart = ChartKey(e);
            var older = same ?? (chart.StartsWith("cdlc:", StringComparison.Ordinal)
                ? byChart[chart].Where(o => UserData.Key(o) != key && (o.Deleted || VersionOf(o) < VersionOf(e)))
                    .OrderByDescending(VersionOf).ThenByDescending(o => o.FileTicks).FirstOrDefault()
                : null);
            if (older is null) continue;
            _user.Copy(UserData.Key(older), key, withMastery: same != null);
            changed = true;
        }
        if (changed) SaveUser("carried-over data");
    }

    /// <summary>Marks every CDLC file that has a newer version of the same chart in the library.</summary>
    private void MarkOldVersions()
    {
        foreach (var g in _all.GroupBy(r => ChartKey(r.Entry)).Where(g => g.Key.StartsWith("cdlc:")))
        {
            var newest = g.MaxBy(r => (VersionOf(r.Entry), r.Entry.FileTicks))!;
            foreach (var r in g)
                r.IsOldVersion = r != newest && !string.Equals(r.Entry.File, newest.Entry.File, StringComparison.OrdinalIgnoreCase)
                                 && VersionOf(r.Entry) < VersionOf(newest.Entry);
        }
    }

    // ---- Removing deleted charts ----

    /// <summary>Removes charts whose file is gone (kept until now for their EXP) from the library. Undoable.</summary>
    public void RemoveDeleted(IReadOnlyList<RowViewModel> rows)
    {
        var gone = rows.Where(r => r.Entry.Deleted).Select(r => r.Entry).ToList();
        if (gone.Count == 0) return;
        void Remove()
        {
            var set = gone.ToHashSet();
            _store.Entries = _store.Entries.Where(e => !set.Contains(e)).ToList();
            SaveStore();
            SetRows(_store.Entries);
        }
        void Restore()
        {
            _store.Entries.AddRange(gone.Where(e => !_store.Entries.Contains(e)));
            SaveStore();
            SetRows(_store.Entries);
        }
        Remove();
        Record($"removing {gone.Count} deleted chart(s)", UserData.Key(gone[0]), Restore, Remove);
        Status = $"Removed {gone.Count} deleted chart(s) from the library. Press Ctrl+Z to undo.";
    }

    private void SetRows(IEnumerable<LibraryEntry> entries)
    {
        // The rows are rebuilt: find the picked chart again afterwards (a refresh used to jump to the first row).
        // Only a row the player picked: an automatic first-row selection isn't kept (R52).
        var pickedEntry = _picked?.Entry;
        _detailed.Clear();
        LibraryEntry.NumberPaths(_store.Entries);
        _all.Clear();
        _all.AddRange(entries.OrderBy(e => e.Artist, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.AltOrBonus)
            .ThenBy(e => e.PathKind switch { "Lead" => 0, "Rhythm" => 1, "Bass" => 2, _ => 3 })
            .Select(NewRow));
        if (pickedEntry != null)
            _picked = _all.FirstOrDefault(r => r.Entry == pickedEntry) ?? _all.FirstOrDefault(r => r.Entry.Index == pickedEntry.Index &&
                string.Equals(r.Entry.File, pickedEntry.File, StringComparison.OrdinalIgnoreCase));
        MarkOldVersions();
        MarkDuplicates();
        UpdateProgress();
        ApplyFilter();
        OnPropertyChanged(nameof(LibraryButtonText));
        OnPropertyChanged(nameof(LibraryButtonTip));
    }

    // ---------- Adding / rescanning ----------

    public void Clear()
    {
        // A running scan would put the charts back when it ends, without their folders (R81).
        if (IsBusy) { ShowError("Still loading your library. Wait until it finishes to clear it."); return; }
        // Charts that were deleted from disk but have progress are kept, so their EXP isn't lost.
        _store.Entries = _store.Entries.Where(e => e.Deleted && KeepDeleted(e)).ToList();
        _store.Roots.Clear();
        _skipped = 0;
        Errors = "";
        SaveStore();
        SetRows(_store.Entries);
        OnPropertyChanged(nameof(LibraryButtonText));
        OnPropertyChanged(nameof(LibraryButtonTip));
        Status = "Library cleared. Deleted charts with progress are kept for your EXP.";
    }

    /// <summary>The one library button (R48): "Load my Rocksmith library" until something is loaded, then "Refresh".</summary>
    public string LibraryButtonText => _store.Roots.Count > 0 ? "Refresh" : "Load my Rocksmith library";
    public string LibraryButtonTip => _store.Roots.Count > 0
        ? "Checks your folders for new, changed, or deleted song files and reloads your profile"
        : "Finds Rocksmith 2014 through Steam and loads the disc songs (songs.psarc) and your dlc folder";
    /// <summary>The folders and files the library is made of (Settings shows them).</summary>
    public IReadOnlyList<string> LibraryRoots => _store.Roots;

    /// <summary>The library button: refreshes a loaded library (and the profile); otherwise finds Rocksmith 2014 through
    /// Steam and loads it. False when the game can't be found: the window then asks for its folder.</summary>
    public async Task<bool> LoadOrRefreshAsync()
    {
        if (_store.Roots.Count > 0)
        {
            await LoadProfileAsync();
            await RefreshAsync();
            return true;
        }
        var game = await Task.Run(GameLocator.FindRocksmithFolder);
        if (game is null)
        {
            ShowError("Couldn't find Rocksmith 2014 through Steam.");
            return false;
        }
        Status = $"Found Rocksmith 2014 in {game}";
        await AddPathsAsync([game]);
        return true;
    }

    /// <summary>Uses a profile file the player picked (a game that isn't where Steam keeps it). Remembered in the settings.</summary>
    public void UseProfileFile(string file)
    {
        var known = Profiles.FirstOrDefault(p => string.Equals(p.File, file, StringComparison.OrdinalIgnoreCase));
        if (known is null) Profiles.Add(known = RocksmithProfile.FromFile(file));
        SelectedProfile = known;
    }

    public Task AddPathsAsync(IEnumerable<string> paths)
    {
        var full = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                string f = Path.GetFullPath(p);
                // Only real files and folders become part of the library (a stray command-line word must not).
                if (File.Exists(f) || Directory.Exists(f)) full.Add(f);
                else AddErrors([$"{p}: not found"]);
            }
            catch (Exception e) { AddErrors([$"{p}: {e.Message}"]); }
        }
        if (full.Count > 0 && IsBusy)
        {
            // Q6: say so instead of doing nothing (files dropped while a scan runs).
            ShowError("Still loading your library. Drop the files again once it finishes.");
            return Task.CompletedTask;
        }
        return ScanAsync(full, addRoots: true);
    }

    public Task RefreshAsync() => ScanAsync(_store.Roots.ToList(), addRoots: false);

    /// <summary>Scans folders/files: new or changed files (or results from an older model) are analysed, unchanged
    /// ones come from the saved library, files that disappeared are marked Deleted.</summary>
    private async Task ScanAsync(IReadOnlyList<string> paths, bool addRoots)
    {
        if (IsBusy || paths.Count == 0) return;
        IsBusy = true;
        try { await ScanCoreAsync(paths, addRoots); }
        catch (Exception e)
        {
            AddErrors([$"Scan stopped: {e.Message}"]);
            ShowError("Scan stopped with an error (see below). Your library was not changed.");
        }
        finally { IsBusy = false; }   // whatever happens, the app must not stay "busy" (no more scans until restart)
    }

    private async Task ScanCoreAsync(IReadOnlyList<string> paths, bool addRoots)
    {
        Progress = 0;
        Status = "Looking for song files…";
        var (found, scanErrors) = await Task.Run(() => FindFiles(paths));
        AddErrors(scanErrors);

        var byFile = _store.Entries.Where(e => !e.Replaced).GroupBy(e => e.File, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var toAnalyze = found.Where(f =>
        {
            if (!byFile.TryGetValue(f.FullName, out var cached)) return true;
            var c = cached[0];
            // Any of the file's charts from an older model (R54: only the first was checked, so Utsu-P's 7-string Lead
            // kept its old name because its Bass came first).
            return c.FileSize != f.Length || c.FileTicks != f.LastWriteTimeUtc.Ticks || cached.Any(x => x.Model != _model);
        }).ToList();

        var (fresh, errors, failed) = toAnalyze.Count == 0 ? ([], [], []) : await Task.Run(() => Analyze(toAnalyze, (n, total) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsBusy) return; // a late update after the scan finished
                Progress = 100.0 * n / total;
                Status = $"Analyzing… {n}/{total}";
            })));

        // Merge: replace entries of analysed files; mark entries under the scanned paths whose file is gone.
        var analysed = toAnalyze.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var present = found.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var kept = new List<LibraryEntry>();
        var gone = new List<LibraryEntry>();   // deleted without progress: leave the library (after handing on tags etc.)
        var replaced = new List<LibraryEntry>();   // old results of files that were read again
        LibraryEntry.NumberPaths(_store.Entries);
        foreach (var e in _store.Entries)
        {
            if (e.Replaced)
            {
                e.Deleted = true;   // whatever the file holds now, this chart isn't in it
                (KeepDeleted(e) ? kept : gone).Add(e);
                continue;
            }
            if (analysed.Contains(e.File))
            {
                // A file that couldn't be read this time (locked for a moment, damaged by an update…) keeps its old
                // results, so its charts and their EXP don't disappear; it is tried again at the next refresh.
                if (failed.Contains(e.File)) { e.Deleted = !File.Exists(e.File); kept.Add(e); }
                else replaced.Add(e);
                continue;
            }
            if (present.Contains(e.File)) { e.Deleted = false; e.LastSeen = now; kept.Add(e); continue; }
            bool underScan = paths.Any(p => IsUnder(e.File, p));
            e.Deleted = !File.Exists(e.File);
            // Deleted charts are kept only when the player has progress on them (their EXP stays).
            if (underScan && e.Deleted && !KeepDeleted(e)) { gone.Add(e); continue; }
            kept.Add(e);
        }
        kept.AddRange(fresh);
        // A file that was moved or renamed shows up as "deleted" at the old place and new at the other: the same chart
        // (same PersistentID) is there, so the old entry has nothing left to keep.
        var live = kept.Where(e => !e.Deleted && e.PersistentId.Length > 0).Select(e => e.PersistentId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The same goes for a deleted file whose chart is there note for note in another file (v0.39): the scores of
        // its PersistentID are remembered below and shown on that file.
        // A file overwritten with an update under the same name: its old charts (other PersistentIDs) are gone now, and
        // what the player saved on them has to move to the new ones like for a deleted file (tags, own columns, path).
        LibraryEntry.NumberPaths(fresh);
        var freshKeys = fresh.Select(UserData.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var vanished = replaced.Where(e => !freshKeys.Contains(UserData.Key(e))).ToList();
        foreach (var e in vanished)
        {
            e.Deleted = e.Replaced = true;
            // R81: like a deleted file, a replaced chart with progress stays for its EXP (it was dropped).
            (KeepDeleted(e) ? kept : gone).Add(e);
        }
        var known = kept.Concat(gone).ToList();
        _store.Remember(known);
        // Only charts new to the library take over what an older version has: one that was just read again keeps what
        // the player did with it, also when he cleared its tags (R81: they came back).
        var before = replaced.Select(UserData.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        CarryUserData(fresh.Where(e => !before.Contains(UserData.Key(e))).ToList(), known);
        // ...and what the player saved on a deleted file moves to its identical twin before the entry goes.
        var goneContent = known.Where(e => e.Deleted && e.ContentId.Length > 0).Select(e => e.ContentId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        CarryUserData(kept.Where(e => !e.Deleted && goneContent.Contains(e.ContentId)).ToList(), known);
        var liveContent = kept.Where(e => !e.Deleted && e.ContentId.Length > 0).Select(e => e.ContentId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        kept.RemoveAll(e => e.Deleted && (live.Contains(e.PersistentId) || liveContent.Contains(e.ContentId)));
        _store.Entries = kept;
        if (addRoots)
            foreach (var p in paths.Where(p => !_store.Roots.Any(r => IsUnder(p, r))))
            {
                _store.Roots.RemoveAll(r => IsUnder(r, p));
                _store.Roots.Add(p);
            }
        SaveStore();
        AddErrors(errors);
        SetRows(_store.Entries);
        Status = StatusSummary() + (toAnalyze.Count > 0 ? $" · {toAnalyze.Count} file(s) analyzed" : " · nothing new");
    }

    private static bool IsUnder(string file, string root) =>
        string.Equals(file, root, StringComparison.OrdinalIgnoreCase) ||
        file.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static (List<FileInfo> Files, List<string> Errors) FindFiles(IEnumerable<string> paths)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        foreach (var p in paths)
        {
            try
            {
                if (Directory.Exists(p))
                    foreach (var f in SongLoader.FindSongFiles(p)) files[Path.GetFullPath(f)] = new FileInfo(f);
                else if (File.Exists(p) && SongLoader.IsSongFile(p)) files[Path.GetFullPath(p)] = new FileInfo(p);
            }
            catch (Exception e) { errors.Add($"{p}: {e.Message}"); }
        }
        return (files.Values.ToList(), errors);
    }

    /// <summary>Loads and analyses files in parallel. Safe to call from any thread.</summary>
    private (List<LibraryEntry> Entries, List<string> Errors, HashSet<string> Failed) Analyze(IReadOnlyList<FileInfo> files,
        Action<int, int>? progress = null)
    {
        var results = new ConcurrentBag<LibraryEntry>();
        var errors = new ConcurrentBag<string>();
        var failed = new ConcurrentBag<string>();
        int done = 0;
        _skipped = 0;
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, file =>
        {
            try
            {
                var songs = SongLoader.LoadAll(file.FullName);
                int index = 0;
                // All of a file's charts or none: a half-read file would lose the rest of its old results.
                var mine = new List<LibraryEntry>();
                foreach (var song in songs)
                {
                    foreach (var w in song.Warnings) errors.Add($"{file.Name}: {w}");
                    foreach (var arr in song.Arrangements)
                        mine.Add(LibraryEntry.From(new ResultRow(song, _analyzer.Analyze(arr)), index++, _model, file));
                }
                foreach (var m in mine) results.Add(m);
                if (songs.All(s => s.NotASong)) Interlocked.Increment(ref _skipped);
                else if (songs.All(s => s.Arrangements.Count == 0)) errors.Add($"{file.Name}: no instrument arrangements found");
            }
            catch (Exception e)
            {
                errors.Add($"{file.Name}: {e.Message}");
                failed.Add(file.FullName);
            }
            int n = Interlocked.Increment(ref done);
            if (n % 5 == 0 || n == files.Count) progress?.Invoke(n, files.Count);
        });
        return (results.ToList(), errors.Order().ToList(), failed.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private string StatusSummary()
    {
        int files = _all.Where(r => !r.Entry.Deleted).Select(r => r.Entry.File).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int deleted = _all.Count(r => r.Entry.Deleted);
        int problems = Errors.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        return $"{_all.Count - deleted} arrangements from {files} song file(s)" +
               (deleted > 0 ? $" · {deleted} deleted chart(s) kept for EXP" : "") +
               (_skipped > 0 ? $" · {_skipped} non-song archive(s) skipped" : "") +
               (problems > 0 ? $" · {problems} problem(s), see below" : "");
    }

    private void SaveStore()
    {
        try { _store.Save(); }
        catch (Exception e) { AddErrors([$"Couldn't save the library cache: {e.Message}"]); }
    }

    // ---------- Details ----------

    private readonly HashSet<RowViewModel> _loadingDetails = [];
    // Rows whose details (graph, phrases, album art) are in memory, oldest first. Only the last few are kept: every
    // row ever clicked used to hold its whole chart and a 256×256 picture until the app closed.
    private readonly LinkedList<RowViewModel> _detailed = new();
    private const int DetailsKept = 24;

    private async Task LoadDetailsAsync(RowViewModel row)
    {
        if (!_loadingDetails.Add(row)) return;
        try
        {
            // Passing over rows (holding an arrow key) doesn't load each one: only the row the selection rests on.
            await Task.Delay(100);
            if (Selected != row) return;
            var (details, art) = await Task.Run(() =>
            {
                var e = row.Entry;
                // Only this chart's song is read (the disc and RS1 packs hold hundreds of charts).
                if (SongLoader.LoadArrangement(e.File, e.SongKey, e.PersistentId) is not var (song, arr))
                {
                    var songs = SongLoader.LoadAll(e.File);
                    var pairs = songs.SelectMany(s => s.Arrangements.Select(a => (Song: s, Arr: a))).ToList();
                    if (e.Index >= pairs.Count) throw new InvalidDataException("This file has changed. Click Refresh.");
                    (song, arr) = pairs[e.Index];
                }
                return (_analyzer.Analyze(arr), AlbumArt(e.File, song));
            });
            row.Details = details;
            row.AlbumArt = art;
            _detailed.Remove(row);
            _detailed.AddLast(row);
            while (_detailed.Count > DetailsKept)
            {
                var old = _detailed.First!.Value;
                _detailed.RemoveFirst();
                if (old == Selected) continue;
                old.Details = null;      // loaded again when the row is selected again
                old.AlbumArt = null;
            }
        }
        catch (Exception e) { row.DetailsError = $"Couldn't load details: {e.Message}"; }
        finally { _loadingDetails.Remove(row); }
    }

    private readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> _art = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _artOrder = new();
    private const int ArtKept = 48;

    /// <summary>Album art as a bitmap (decoded from the DDS in the song file), cached per file and album.</summary>
    private Avalonia.Media.Imaging.Bitmap? AlbumArt(string file, Song song)
    {
        string key = file + "|" + song.AlbumArt;
        lock (_art)
            if (_art.TryGetValue(key, out var cached)) return cached;
        Avalonia.Media.Imaging.Bitmap? bmp = null;
        try
        {
            if (SongLoader.ReadAlbumArt(file, song) is { } dds)
            {
                var (w, h, rgba) = Core.Formats.Dds.Decode(dds);
                var wb = new Avalonia.Media.Imaging.WriteableBitmap(new Avalonia.PixelSize(w, h), new Avalonia.Vector(96, 96),
                    Avalonia.Platform.PixelFormat.Rgba8888, Avalonia.Platform.AlphaFormat.Unpremul);
                using (var fb = wb.Lock())
                    for (int y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(rgba, y * w * 4, fb.Address + y * fb.RowBytes, w * 4);
                bmp = wb;
            }
        }
        catch (Exception) { bmp = null; }
        lock (_art)
        {
            if (_art.TryAdd(key, bmp)) _artOrder.Enqueue(key);
            while (_artOrder.Count > ArtKept) _art.Remove(_artOrder.Dequeue());
        }
        return bmp;
    }

    /// <summary>A cell as text, for copying: the value the export would write for this column.</summary>
    public string CellText(RowViewModel r, ExportColumn column)
    {
        object? v = column.Value(ToExport(r));
        string? format = column.NumberFormat?.Replace("yyyy-mm-dd", "yyyy-MM-dd");
        return v switch
        {
            null => "",
            TimeSpan or bool or PitchText => ResultExporter.Text(v)!,
            IFormattable f when format != null => f.ToString(format, System.Globalization.CultureInfo.CurrentCulture),
            _ => Convert.ToString(v, System.Globalization.CultureInfo.CurrentCulture) ?? "",
        };
    }

    private ExportRow ToExport(RowViewModel r) => new(r.Entry, r.Progress, r.TagsShown, r.LastPlayed, r.Favorite,
        _user.Values.TryGetValue(UserData.Key(r.Entry), out var v) ? v : null, r.PathOverride, r.IsOldVersion);
}
