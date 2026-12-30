using CommunityToolkit.Mvvm.ComponentModel;
using RsDiff.Core.Analysis;
using RsDiff.Core.Library;

namespace RsDiff.App.ViewModels;

public sealed record SkillBar(string Name, double Value, double Maximum, string Hint);

public sealed record SpotItem(string Time, string Phrase, string Skill, double Strain);

/// <summary>Table filter. Official: true = official only, false = CDLC only, null = both.</summary>
/// <summary>Each group (paths, arrangement type, source, file) shows a row when its button in that group is on.</summary>
public sealed record RowFilter(bool Lead, bool Rhythm, bool Bass, bool Main, bool AltBonus,
    bool Disc, bool Rs1, bool Dlc, bool Cdlc, bool Present, bool Disabled, bool Deleted,
    double MinDifficulty = 0, double MaxDifficulty = double.MaxValue, double MinMastery = 0, double MaxMastery = 1,
    double MinExp = 0, double MaxExp = double.MaxValue, bool OnlyDuplicates = false, bool OnlyBroken = false,
    IReadOnlyList<string>? Tags = null);

/// <summary>One row of the results table (one arrangement of one song). The table data comes from the saved
/// library; the detailed analysis (graph, phrases, hard spots) is loaded when the row is selected.</summary>
public sealed partial class RowViewModel(LibraryEntry entry) : ObservableObject
{
    private static readonly Dictionary<Skill, string> Hints = new()
    {
        [Skill.Picking] = "Picking-hand speed, string crossings and skips, tremolo, and taps",
        [Skill.Fretting] = "Fretting-hand finger changes at speed and single-note stretches",
        [Skill.Shifting] = "Hand-position (FHP) changes: distance along the neck and time to move. Small shifts count too.",
        [Skill.Chords] = "Chord shapes: stretch, barres, finger count, chord changes, and accidental-muting risk",
        [Skill.Technique] = "Bends, slides (especially chord slides and chained slides), hammer-ons/pull-offs, taps, harmonics, tremolo, slap/pop, vibrato, palm mutes, and frets above 17. Harder to play cleanly and for Rocksmith to detect.",
    };

    public LibraryEntry Entry { get; } = entry;
    private LibraryEntry E => Entry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Mastery), nameof(FcText), nameof(Exp), nameof(PlayedText), nameof(PlayedTip), nameof(HasLastPlayed), nameof(LastPlayedDate), nameof(LastPlayedTip), nameof(MasteryText), nameof(MasteryCaption),
        nameof(MasteryBrush), nameof(MasteryTip), nameof(ExpText), nameof(ExpCaption),
        nameof(FcSymbol), nameof(FcTip), nameof(FcBrush), nameof(LastPlayed), nameof(FcIcon), nameof(IsBroken), nameof(MasteryCell), nameof(MasteryCellBrush), nameof(IsEdited), nameof(ExpLeft), nameof(MasterySort))]
    private ArrangementProgress? _progress;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HardSpots), nameof(Graph), nameof(SpotTimes), nameof(Phrases), nameof(DetailsText))]
    private ArrangementResult? _details;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsText))]
    private string? _detailsError;

    /// <summary>The player's own tags, comma-separated (saved by MainViewModel).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TagsShown))]
    private string _tags = "";

    /// <summary>The Tags window's entry for charts without any tag (R50). Charts tagged "(no tags)" by hand match too.</summary>
    public const string NoTags = "(no tags)";

    private IReadOnlyList<string> _tagsFirst = [];
    /// <summary>The tags of the tag filter: shown first in this row's tags.</summary>
    public void SetTagsFirst(IReadOnlyList<string> first)
    {
        _tagsFirst = first;
        if (Tags.Length > 0) OnPropertyChanged(nameof(TagsShown));
    }
    /// <summary>The tags as the table shows and sorts them: those of the tag filter first (in its order), then the
    /// others as typed. Without that, rows filtered by a tag sort by whatever tag they happen to start with (R45).</summary>
    public string TagsShown
    {
        get
        {
            if (_tagsFirst.Count == 0 || Tags.Length == 0) return Tags;
            int Rank(string tag)
            {
                for (int i = 0; i < _tagsFirst.Count; i++)
                    if (string.Equals(_tagsFirst[i], tag, StringComparison.OrdinalIgnoreCase)) return i;
                return int.MaxValue;
            }
            return string.Join(", ", UserData.Parse(Tags).OrderBy(Rank));
        }
    }

    /// <summary>The song is in the library more than once (same artist, title and path in several files).</summary>
    [ObservableProperty] private bool _isDuplicate;
    public int? Year => E.Year > 0 ? E.Year : null;
    public string Album => E.Album;
    /// <summary>EXP still to gain on this chart: what a full combo is worth minus what was earned (empty at a full combo).</summary>
    public double? ExpLeft => FcExp - (Progress?.Exp ?? 0) is >= 0.5 and var left ? left : null;
    /// <summary>Played at all (a play count or any mastery, from the profile or typed in).</summary>
    public bool IsPlayed => Progress is { } p && (p.Played > 0 || p.Mastery > 0);

    /// <summary>Marked as favourite in the game (profile FavoritesList, by song).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteText), nameof(HeartIcon), nameof(HeartBrush), nameof(HeartTip))]
    private bool _favorite;
    /// <summary>♥ column: a filled heart for favourites, an outline for the rest (R35).</summary>
    public Avalonia.Media.Geometry HeartIcon => Favorite ? Glyphs.Heart : Glyphs.HeartOutline;
    public Avalonia.Media.IBrush HeartBrush => Favorite ? FavouriteBrush : NotFavouriteBrush;
    public string HeartTip => Favorite ? "Favorite in Rocksmith" : "Not a favorite (favorites are set in Rocksmith)";
    private static readonly Avalonia.Media.IBrush FavouriteBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#E0405A"));
    private static readonly Avalonia.Media.IBrush NotFavouriteBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#3E5272"));
    public string FavoriteText => Favorite ? "♥" : "";

    /// <summary>Values in the player's own columns (set up by MainViewModel).</summary>
    public CustomCells Custom { get; private set; } = new(_ => null, (_, _) => { });
    public CheckCells Checks { get; private set; } = new(new(_ => null, (_, _) => { }));
    private Func<IReadOnlyList<CustomColumn>> _columns = () => [];

    public void SetUpCustom(CustomCells cells, Func<IReadOnlyList<CustomColumn>> columns)
    {
        Custom = cells;
        Checks = new CheckCells(cells);
        _columns = columns;
    }

    /// <summary>The player's columns as editors for the detail panel.</summary>
    public IReadOnlyList<CustomField> CustomFields => _fields ??= _columns().Select(c => new CustomField(c, Custom)).ToList();
    private List<CustomField>? _fields;   // made once per row (each one listens to the row's values), remade when the columns change
    public bool HasCustomFields => _columns().Count > 0;
    public void RefreshCustomFields()
    {
        if (_fields != null) foreach (var f in _fields) f.Detach();
        _fields = null;
        OnPropertyChanged(nameof(CustomFields));
        OnPropertyChanged(nameof(HasCustomFields));
    }

    public Avalonia.Media.Imaging.Bitmap? PathIcon => PathIcons.For(PathKind);
    public string PathClass => PathKind.ToLowerInvariant();
    public string YearText => E.Year > 0 ? E.Year.ToString() : "";
    /// <summary>Play count like Rocksmith's results screen: "♫ 004" (000 when never played).</summary>
    public string PlayedText => $"{Progress?.Played ?? 0:000}";
    public string PlayedTip => LastPlayed is { } lp
        ? $"Times played (from your profile)\nLast played: {lp:yyyy-MM-dd HH:mm}"
        : "Times played (from your profile)";
    /// <summary>When the arrangement was last played (profile DateLAS); empty when never played or unreadable.</summary>
    public DateTime? LastPlayed => _lastPlayed;
    // Read once per change, not at every look (sorting by Last played compared dates by parsing the text each time).
    // R74: no setter at all: the table's column (two-way by default) wrote its "yyyy-MM-dd" text back into it, which
    // cut the time off (and with it new full combos from the history).
    private DateTime? _lastPlayed;
    partial void OnProgressChanged(ArrangementProgress? value) => _lastPlayed = RsDiff.Core.Profile.ProfileDates.Parse(value?.LastPlayed);
    public string? AlbumTip => E.Album.Length == 0 ? null : E.Year > 0 ? $"{E.Album} ({E.Year})" : E.Album;

    /// <summary>Album art from the song file (loaded with the details).</summary>
    [ObservableProperty] private Avalonia.Media.Imaging.Bitmap? _albumArt;

    public string FcSymbol => Progress?.FullCombo == true ? "✓" : Progress?.Broken == true ? "⚠" : "";
    /// <summary>Vector icon for the FC column: a tick, a warning triangle (100% bug), or nothing.</summary>
    public Avalonia.Media.Geometry? FcIcon => Progress?.FullCombo == true ? Glyphs.Check : Progress?.Broken == true ? Glyphs.Warning : null;
    public bool IsBroken => Progress?.Broken == true && Progress?.Edited != true;
    public string FcTip => Progress?.Broken == true ? "100% bug: Rocksmith shows 100%, but your best streak doesn't cover every note (old broken CDLC). Earns no EXP." :
        Progress?.FullCombo == true ? "Full combo" : "";
    /// <summary>Table mastery: floored to two decimals; green for a full combo, red with a warning for the 100% bug
    /// (the FC column is gone, R36).</summary>
    public string MasteryCell => Mastery is { } m ? m.ToString("0.00%") : "";
    public Avalonia.Media.IBrush MasteryCellBrush => Progress?.FullCombo == true ? FcGreen : IsBroken ? BugRed : Normal;
    private static readonly Avalonia.Media.IBrush FcGreen = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#4CD964"));
    private static readonly Avalonia.Media.IBrush BugRed = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#F05050"));
    private static readonly Avalonia.Media.IBrush Normal = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#E8EEF8"));
    public Avalonia.Media.IBrush FcBrush => Progress?.Broken == true
        ? new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#F05050"))
        : new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#4CD964"));

    public string Artist => E.Artist;
    public string Title => E.Title;
    /// <summary>The player's choice of path (Lead / Rhythm / Bass), or null for the detected one (MainViewModel sets it).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Path), nameof(PathKind), nameof(PathIcon), nameof(PathClass), nameof(PathTip), nameof(PathIsOverridden))]
    private string? _pathOverride;
    public string Path => PathOverride is null ? E.Path : LibraryEntry.PathWithKind(E.Path, E.PathKind, PathOverride);
    public string PathKind => PathOverride ?? E.PathKind;
    public bool PathIsOverridden => PathOverride != null;
    public string PathTip => (PathOverride is null ? $"Detected as {E.Path}." : $"Set by you (detected as {E.Path}).")
        + " Click to change which path it counts as.";
    public double Difficulty => E.Difficulty;
    public double FcExp => E.FcExp;
    public double Picking => E.Picking;
    public double Fretting => E.Fretting;
    public double Shifting => E.Shifting;
    public double Chords => E.Chords;
    public double Technique => E.Technique;
    public int Notes => E.Notes;
    public string Tuning => E.Tuning;
    public string TuningUpper => E.Tuning.ToUpperInvariant();
    public string Length => Analyzer.FormatTime(E.Length);
    /// <summary>For sorting the Length column by time ("10:02" after "3:59", not before it).</summary>
    public double LengthSeconds => E.Length;
    public double? RsDifficulty => E.RsDifficulty;
    public string Type { get; } = entry.Source;
    public string Author => E.Author;
    public string Version => E.Version;
    public string StatusText => string.Join(" · ", new[] { E.FileStatus, IsOldVersion ? "Old version" : "" }.Where(t => t.Length > 0));

    /// <summary>A newer version of this CDLC (same song and path, another file) is in the library (R37).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool _isOldVersion;

    /// <summary>False when another file of the same chart (a duplicate or another CDLC version) earned more EXP, so
    /// this row's EXP isn't counted in the levels (shown greyed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpBrush), nameof(ExpTip))]
    private bool _expCounted = true;
    public Avalonia.Media.IBrush ExpBrush => ExpCounted ? Normal : NotCounted;
    public string? ExpTip => ExpCounted ? null : "Not counted: another version of this chart earned more EXP.";
    private static readonly Avalonia.Media.IBrush NotCounted = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#5C6E8C"));
    /// <summary>The mastery was typed in by the player (pencil in the table).</summary>
    public bool IsEdited => Progress?.Edited == true;
    public string FileName => E.FileName;
    public string FullPath => E.File;
    /// <summary>Floored to 0.01% like the game (99.996% is not 100.00%).</summary>
    public double? Mastery => Progress is { } p ? RsDiff.Core.Library.Progress.Shown(p.Mastery) : null;
    /// <summary>What the Mastery column sorts by (R66): full combos first, then the "100% bug" charts (they show 100%
    /// too, but are worth nothing), then 99.99 % and down.</summary>
    public double? MasterySort => Progress is { } p ? p.FullCombo ? 1 : IsBroken ? 0.99995 : Mastery : null;
    public string FcText => Progress?.FullCombo == true ? "✓" : Progress?.Broken == true ? "100% bug" : "";
    public double? Exp => Progress is { Exp: > 0 } p ? p.Exp : null;

    // --- Detail panel ---
    public string Heading => $"{Artist} – {Title}";
    public string NotesChip => $"{Notes:#,##0} notes" + (E.Ignored > 0 ? $" ({E.Ignored:#,##0} ignored)" : "");
    public string? NotesChipTip => E.Ignored > 0
        ? $"{E.Ignored:#,##0} notes are marked Ignore in Rocksmith and don't count toward mastery."
        : null;
    public string SourceChip
    {
        get
        {
            string head = Type + (Version.Length > 0 ? (Type.Length > 0 ? " " : "") + "v" + Version : "");
            return Author.Length > 0 ? (head.Length > 0 ? $"{head} · {Author}" : Author) : head;
        }
    }
    public bool HasSourceChip => SourceChip.Length > 0;
    public bool HasLastPlayed => LastPlayed.HasValue;
    public string LastPlayedDate => LastPlayed is { } lp ? $"{lp:yyyy-MM-dd}" : "";
    public string? LastPlayedTip => LastPlayed is { } lp ? $"Last played: {lp:yyyy-MM-dd HH:mm}" : null;
    public string FileStatusChip => E.Replaced ? "Replaced by an update" : E.Deleted ? "File deleted" : E.Disabled ? "File disabled" : "";
    public bool HasFileStatusChip => FileStatusChip.Length > 0;
    public bool IsFileDanger => E.Replaced || E.Deleted;
    public bool IsFileWarn => !IsFileDanger && E.Disabled;
    public string DifficultyText => Difficulty.ToString("0.00");
    public string FcExpText => FcExp.ToString("#,##0");
    public string RsDifficultyText => RsDifficulty is { } d ? $"Rocksmith's own rating: {d:0.000}" : "";
    // Results-screen blocks: mastery | difficulty | EXP
    /// <summary>Always two decimals ("99.00%", "0.00%"; the PC's decimal separator), except a clean "100%" (R34).</summary>
    public string MasteryText => Progress is not { } p ? 0.0.ToString("0.00") + "%" :
        p.FullCombo || p.Broken ? "100%" : (RsDiff.Core.Library.Progress.Shown(p.Mastery) * 100).ToString("0.00") + "%";
    public string MasteryCaption => Progress is not { } p || p.Played == 0 && p.Mastery == 0 ? "not played" :
        p.Edited ? "manual entry" : p.Broken ? "100% bug" : p.Carried ? "from an identical version" : $"best streak {p.Streak}";
    public Avalonia.Media.IBrush MasteryBrush => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(
        Progress?.FullCombo == true ? "#4CD964" : Progress?.Broken == true ? "#F05050" : "#E8EEF8"));
    public string? MasteryTip => Progress is { Edited: true } ep
        ? $"Entered manually (the game reports {(ep.GameMastery is { } g ? (RsDiff.Core.Library.Progress.Shown(g) * 100).ToString("0.##") + "%" : "no score")}). Click ✎ to change or clear it."
        : Progress?.Broken == true
        ? $"Rocksmith shows 100%, but your best streak is {Progress.Streak} of {Notes} notes. This old CDLC has the 100% bug and earns no EXP."
        : Progress is { Carried: true } cp
        ? (cp.FullCombo ? "Full combo" : "Score") + " from another copy of this chart (an earlier version with identical notes)."
        : Progress?.FullCombo == true ? "Full combo" : null;
    public string ExpText => (Progress?.Exp ?? 0).ToString("#,##0");
    public string ExpCaption => $"FC EXP {FcExp:#,##0}";
    public string RsCaption => RsDifficulty is { } d ? $"RS {d:0.000}" : "";
    public string DetailsText => DetailsError ?? (Details is null ? (E.Replaced ? "The file was updated and this older chart is no longer in it, so only its saved stats remain." : E.Deleted ? "The file was deleted, so only its saved stats remain." : "Loading details…") : "");

    public IReadOnlyList<SkillBar> Skills
    {
        get
        {
            var values = Enum.GetValues<Skill>().Select(s => (s, v: E.Skill(s))).ToList();
            double max = Math.Max(1, values.Max(x => x.v));
            return values.Select(x => new SkillBar(x.s == Skill.Technique ? "Articulation" : x.s.ToString(), x.v, max, Hints[x.s])).ToList();
        }
    }

    public IReadOnlyList<SpotItem> HardSpots => Details is not { } r ? [] :
        r.HardSpots.Select(h => new SpotItem(Analyzer.FormatTime(h.Time),
            r.Phrases.FirstOrDefault(p => h.Time >= p.Time && h.Time < p.EndTime)?.Section ?? "",
            h.Skill == Skill.Technique ? "Articulation" : h.Skill.ToString(), h.Strain)).ToList();

    public IReadOnlyList<(double Time, double Strain)>? Graph => Details?.Graph;
    public IReadOnlyList<double>? SpotTimes => Details?.HardSpots.Select(h => h.Time).ToList();
    public IReadOnlyList<PhraseScore>? Phrases => Details?.Phrases;

    /// <summary>Whether the row passes the filter buttons and sliders and the search: every search word has to be
    /// found somewhere in the row's texts ("abba dancing" finds ABBA – Dancing Queen).</summary>
    public bool Matches(IReadOnlyList<string> searchWords, RowFilter f)
    {
        bool pathOk = PathKind switch
        {
            "Lead" => f.Lead,
            "Rhythm" => f.Rhythm,
            "Bass" => f.Bass,
            _ => f.Lead || f.Rhythm || f.Bass,
        };
        if (!pathOk) return false;
        if (!(E.AltOrBonus ? f.AltBonus : f.Main)) return false;
        bool sourceOk = Type switch { "Disc" => f.Disc, "RS1" => f.Rs1, "DLC" => f.Dlc, _ => f.Cdlc };
        if (!sourceOk) return false;
        bool fileOk = E.Deleted ? f.Deleted : E.Disabled ? f.Disabled : f.Present;
        if (!fileOk) return false;
        if (f.OnlyDuplicates && !IsDuplicate) return false;
        if (f.OnlyBroken && !IsBroken) return false;
        if (f.Tags is { Count: > 0 } wanted)
        {
            var mine = UserData.Parse(Tags);
            if (mine.Count == 0 ? !wanted.Contains(NoTags) : !wanted.Any(t => mine.Contains(t, StringComparer.OrdinalIgnoreCase)))
                return false;
        }
        if (Difficulty < f.MinDifficulty || Difficulty > f.MaxDifficulty) return false;
        if (FcExp < f.MinExp - 0.5 || FcExp > f.MaxExp + 0.5) return false;
        // As shown in the table (99.994 % is 99.99 %); a full combo counts as 100 % even when the game stored a bit less (R81).
        double m = Progress?.FullCombo == true ? 1 : Mastery ?? 0;
        if (m < f.MinMastery - 1e-9 || m > f.MaxMastery + 1e-9) return false;
        foreach (var word in searchWords)
            if (!HasText(word)) return false;
        return true;
    }

    private bool HasText(string search) =>
        Artist.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Author.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        E.Album.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Path.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Tags.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        _columns().Any(c => !c.IsCheck && Custom[c.Id].Contains(search, StringComparison.OrdinalIgnoreCase)) ||
        FileName.Contains(search, StringComparison.OrdinalIgnoreCase);
}
