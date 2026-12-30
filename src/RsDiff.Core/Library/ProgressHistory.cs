using System.Text.Json;
using RsDiff.Core.Analysis;

namespace RsDiff.Core.Library;

/// <summary>The player's progress over time (F4, R66): history.json in the app data folder. One entry per day on which
/// a chart got a better score (from the profile or typed in): which charts, how much EXP that earned, new full combos,
/// and the levels at the start and end of the day. Kept per profile. Only better scores count as gains, so a model
/// change (EXP of every chart recomputed) or a new library folder doesn't look like playing.</summary>
public sealed class ProgressHistory
{
    public const string FileName = "history.json";
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(LibraryStore.DefaultPath)!, FileName);
    /// <summary>Days kept per profile (about three years of daily play).</summary>
    public const int MaxDays = 1000;

    public Dictionary<string, ProfileHistory> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>Reads the file; a damaged one is put aside (history.json.unreadable-…) and the history starts again.</summary>
    public static ProgressHistory Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new();
            var h = JsonSerializer.Deserialize<ProgressHistory>(File.ReadAllText(path), Options) ?? new();
            h.Profiles = new Dictionary<string, ProfileHistory>(
                (h.Profiles ?? []).Where(kv => kv.Value != null), StringComparer.OrdinalIgnoreCase);
            foreach (var p in h.Profiles.Values)
            {
                p.Normalize();
                p.SessionStart = p.Recorded;
            }
            return h;
        }
        catch (Exception)
        {
            try { File.Copy(path, path + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}", overwrite: true); } catch (Exception) { }
            return new();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, Options));
    }

    /// <summary>R74: up to v0.62 the table's "Last played" column wrote its date-only text back into the rows, so a chart
    /// played for the first time while the app was open looked played at midnight, before the last record, and its full
    /// combo was left out of the history (only the first one of each session counted). Puts such gains back: a chart
    /// with a score, played exactly once (so it had no score before that play), played after the history started,
    /// and with no gain anywhere in the history. Its gain goes on the day it was played. Safe to run every time.</summary>
    public bool RepairFirstPlays(string profileId, IReadOnlyList<ChartState> charts, IReadOnlyDictionary<string, TrackState>? tracks = null)
    {
        if (!Profiles.TryGetValue(profileId, out var ph) || ph.Days.FirstOrDefault(d => d.Start) is not { } start) return false;
        var gained = ph.Days.SelectMany(d => d.Charts).Select(c => c.Key).ToHashSet();
        bool changed = false;
        foreach (var c in charts)
        {
            if (c.Played != 1 || c.Carried || c.Typed || !(c.Mastery > 0) || c.LastPlayed is not { } lp || lp <= start.Updated
                || gained.Contains(c.Key) || !ph.Last.ContainsKey(c.Key))
                continue;
            var day = ph.Days.FirstOrDefault(d => !d.Start && d.Date == lp.Date);
            if (day is null)
            {
                // A day of its own, in date order (the start stays first); its levels aren't known, so none went up.
                int i = Math.Max(1, ph.Days.FindLastIndex(d => d.Date <= lp.Date) + 1);
                var levels = ph.Days[i - 1].Tracks;
                ph.Days.Insert(i, day = new HistoryDay { Date = lp.Date, Updated = lp, TracksBefore = Copy(levels), Tracks = Copy(levels) });
            }
            day.Charts.Add(new ChartGain
            {
                Key = c.Key, Name = c.Name, Path = c.Path, MasteryBefore = 0, MasteryAfter = c.Mastery, ExpGained = c.Exp,
                NewFullCombo = c.FullCombo,
            });
            if (lp > day.Updated) day.Updated = lp;
            if (tracks != null && ReferenceEquals(day, ph.Days[^1])) day.Tracks = Copy(tracks);   // the latest day ends at today's levels
            gained.Add(c.Key);
            changed = true;
        }
        return changed;
    }

    /// <summary>Compares the charts' current scores with the last ones seen for this profile and writes down what got
    /// better today. The first call for a profile only notes where things stand (a "Start" day). A chart seen for the first
    /// time counts as a gain only when the profile says it was played after the last record of the previous run of the app
    /// (a newly added folder of charts played long ago isn't today's progress; a new song played before the app saw its
    /// file is, R81). A typed mastery that was undone or lowered takes its gain back (R81). Returns true when something
    /// changed (save then).</summary>
    /// <param name="unscored">Keys of charts that are in the library but have no score at all now.</param>
    public bool Record(string profileId, string profileName, DateTime now, IReadOnlyList<ChartState> charts,
        IReadOnlyDictionary<string, TrackState> tracks, IEnumerable<string>? unscored = null)
    {
        if (!Profiles.TryGetValue(profileId, out var ph)) Profiles[profileId] = ph = new ProfileHistory();
        ph.Name = profileName;
        bool first = ph.Last.Count == 0 && ph.Days.Count == 0;
        bool changed = first;
        var gains = new List<ChartGain>();
        // The first record of a run happens before the scan finds new files, and moves Recorded to now: compare with
        // the time as it was when the app started.
        var since = ph.SessionStart is { } s && s < ph.Recorded ? s : ph.Recorded;
        foreach (var key in unscored ?? [])
        {
            // The only score was typed in, and is gone again.
            if (!ph.Last.TryGetValue(key, out var was) || !(was.Typed || ph.HasTypedGain(key, was.Mastery))) continue;
            ph.TakeBackTyped(key, null);
            ph.Last.Remove(key);
            changed = true;
        }
        foreach (var c in charts)
        {
            changed |= ph.TakeBackTyped(c.Key, c);
            if (ph.Last.TryGetValue(c.Key, out var old))
            {
                // Better: a higher mastery, a new full combo, or a "100% bug" chart that now earns EXP (its real
                // mastery typed in: lower than the bugged 100 %, but worth more).
                bool better = c.Mastery > old.Mastery + 1e-6 || (c.FullCombo && !old.FullCombo)
                              || (old.Broken && !c.Broken && c.Exp > old.Exp + 0.5);
                // A typed mastery was cleared and the game's own score is back: only a gain if it was played since.
                if (old.Typed && !c.Typed && !(c.LastPlayed > ph.Recorded)) better = false;
                if (better)
                    gains.Add(new ChartGain
                    {
                        Key = c.Key, Name = c.Name, Path = c.Path, MasteryBefore = old.Mastery, MasteryAfter = c.Mastery,
                        ExpGained = Math.Max(0, c.Exp - old.Exp), NewFullCombo = c.FullCombo && !old.FullCombo, Typed = c.Typed,
                    });
                if (Math.Abs(old.Mastery - c.Mastery) > 1e-9 || Math.Abs(old.Exp - c.Exp) > 1e-6 || old.FullCombo != c.FullCombo
                    || old.Name != c.Name || old.Path != c.Path || old.Broken != c.Broken || old.Typed != c.Typed)
                    changed = true;
            }
            else
            {
                bool playedSince = c.LastPlayed is { } lp ? lp > since : c.Typed;
                if (!first && c.Mastery > 0 && playedSince)
                    gains.Add(new ChartGain
                    {
                        Key = c.Key, Name = c.Name, Path = c.Path, MasteryBefore = 0, MasteryAfter = c.Mastery,
                        ExpGained = c.Exp, NewFullCombo = c.FullCombo, Typed = c.Typed,
                    });
                changed = true;
            }
            ph.Last[c.Key] = new ChartState
            {
                Key = c.Key, Name = c.Name, Path = c.Path, Mastery = c.Mastery, Exp = c.Exp, FullCombo = c.FullCombo, Broken = c.Broken, Typed = c.Typed,
            };
        }
        var today = now.Date;
        if (first)
        {
            ph.Days.Add(new HistoryDay { Date = today, Updated = now, Start = true, TracksBefore = Copy(tracks), Tracks = Copy(tracks) });
        }
        else if (gains.Count > 0)
        {
            var day = ph.Days.Count > 0 && ph.Days[^1] is { Start: false } d && d.Date == today ? d : null;
            if (day is null)
            {
                var before = ph.Days.Count > 0 ? ph.Days[^1].Tracks : Copy(tracks);
                ph.Days.Add(day = new HistoryDay { Date = today, TracksBefore = Copy(before) });
            }
            foreach (var g in gains)
            {
                var same = day.Charts.FirstOrDefault(x => x.Key == g.Key);
                if (same is null) { day.Charts.Add(g); continue; }
                same.MasteryAfter = g.MasteryAfter;
                same.ExpGained += g.ExpGained;
                same.NewFullCombo |= g.NewFullCombo;
                same.Typed |= g.Typed;
                same.Name = g.Name;
            }
            day.Tracks = Copy(tracks);
            day.Updated = now;
            if (ph.Days.Count > MaxDays) ph.Days.RemoveRange(0, ph.Days.Count - MaxDays);
            changed = true;
        }
        if (changed) ph.Recorded = now;
        return changed;
    }

    private static Dictionary<string, TrackState> Copy(IReadOnlyDictionary<string, TrackState> t) =>
        t.ToDictionary(kv => kv.Key, kv => new TrackState { Level = kv.Value.Level, Exp = kv.Value.Exp, FullCombos = kv.Value.FullCombos });
}

public sealed class ProfileHistory
{
    public string Name { get; set; } = "";
    /// <summary>When the history last noted something (charts first seen after this count as new progress).</summary>
    public DateTime Recorded { get; set; }
    /// <summary>Recorded as it was when the app loaded the history (null for a profile first seen in this run).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public DateTime? SessionStart { get; internal set; }
    /// <summary>The last score seen of every chart, by chart key.</summary>
    public Dictionary<string, ChartState> Last { get; set; } = [];
    public List<HistoryDay> Days { get; set; } = [];

    internal void Normalize()
    {
        Name ??= "";
        Last = (Last ?? []).Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value);
        Days ??= [];
        Days.RemoveAll(d => d is null);
        foreach (var d in Days)
        {
            d.Charts ??= [];
            d.Charts.RemoveAll(c => c is null);
            d.Tracks ??= [];
            d.TracksBefore ??= [];
        }
    }

    internal bool HasTypedGain(string key, double mastery) =>
        Days.Any(d => d.Charts.Any(g => g.Typed && g.Key == key && Math.Abs(g.MasteryAfter - mastery) < 1e-6));

    /// <summary>R81: typed gains of a chart that are higher than its score is now (the typed mastery was undone, cleared
    /// or corrected downwards) are cut back to the current score, or removed when nothing of them is left. Null = no
    /// score any more. Gains from the game are never touched. True when something changed.</summary>
    internal bool TakeBackTyped(string key, ChartState? now)
    {
        const double Full = 0.9995;
        bool changed = false;
        foreach (var day in Days)
        for (int i = day.Charts.Count - 1; i >= 0; i--)
        {
            var g = day.Charts[i];
            if (!g.Typed || g.Key != key) continue;
            // Before this gain the chart had the "100% bug": any real mastery is a gain over it.
            bool fromBug = g.MasteryBefore >= Full && (g.NewFullCombo || g.MasteryAfter < g.MasteryBefore);
            double before = fromBug ? 0 : g.MasteryBefore;
            if (now is null || now.Broken || now.Mastery <= before + 1e-9) day.Charts.RemoveAt(i);
            else if (now.Mastery < g.MasteryAfter - 1e-9)
            {
                g.MasteryAfter = now.Mastery;
                g.NewFullCombo &= now.FullCombo;
                g.ExpGained = Math.Min(g.ExpGained, now.Exp);   // worked out exactly by Reprice
                g.Typed = now.Typed;
            }
            else continue;
            changed = true;
        }
        if (changed) Days.RemoveAll(d => !d.Start && d.Charts.Count == 0);
        return changed;
    }

    /// <summary>R73: the EXP of past gains follows the current difficulty model, like everything else in the app (a gain
    /// stores the masteries before and after, so its EXP can be worked out again). <paramref name="chart"/> gives a
    /// chart's current difficulty and full-combo EXP by key, or null for a chart no longer in the library (its stored
    /// EXP stays). True when a value changed.</summary>
    public bool Reprice(Func<string, (double Difficulty, double FcExp)?> chart, Weights? weights = null)
    {
        bool changed = false;
        foreach (var day in Days)
        foreach (var g in day.Charts)
            if (chart(g.Key) is { } c)
            {
                double v = GainExp(g, c.Difficulty, c.FcExp, weights);
                if (Math.Abs(v - g.ExpGained) > 1e-6) { g.ExpGained = v; changed = true; }
            }
        return changed;
    }

    /// <summary>R77: the levels shown for each day are worked out again from today's levels and the (re-priced) gains
    /// after it, so they follow the current model too and each day starts where the one before ended. Stored levels
    /// were snapshots: after a model change (or a start recorded before the library was re-analysed) a day could
    /// "start" lower than the previous day ended (Bass 35 on the start day, then 33 → 36). True when a value changed.</summary>
    public bool Relevel(IReadOnlyDictionary<string, TrackState> now, Weights? weights = null)
    {
        static string[] TracksOf(string path) => path switch
        {
            "Lead" => ["Rocksmith", "Guitar", "Lead"],
            "Rhythm" => ["Rocksmith", "Guitar", "Rhythm"],
            "Bass" => ["Rocksmith", "Bass"],
            _ => ["Rocksmith"],
        };
        var exp = now.ToDictionary(kv => kv.Key, kv => kv.Value.Exp);
        var fcs = now.ToDictionary(kv => kv.Key, kv => kv.Value.FullCombos);
        Dictionary<string, TrackState> State() => exp.ToDictionary(kv => kv.Key, kv => new TrackState
        {
            Exp = Math.Max(0, kv.Value), FullCombos = Math.Max(0, fcs[kv.Key]),
            Level = Progress.Level(Math.Max(0, kv.Value), Progress.Level100(kv.Key, weights)).Level,
        });
        bool changed = false;
        for (int i = Days.Count - 1; i >= 0; i--)
        {
            var day = Days[i];
            var after = State();
            if (!day.Start)
                foreach (var g in day.Charts)
                    foreach (var t in TracksOf(g.Path))
                        if (exp.ContainsKey(t))
                        {
                            exp[t] -= g.ExpGained;
                            if (g.NewFullCombo) fcs[t]--;
                        }
            var before = day.Start ? after : State();
            changed |= !Same(day.Tracks, after) || !Same(day.TracksBefore, before);
            day.Tracks = after;
            day.TracksBefore = before;
        }
        return changed;

        static bool Same(Dictionary<string, TrackState>? a, Dictionary<string, TrackState> b) =>
            a != null && a.Count == b.Count && b.All(kv => a.TryGetValue(kv.Key, out var x) && x.Level == kv.Value.Level
                && x.FullCombos == kv.Value.FullCombos && Math.Abs(x.Exp - kv.Value.Exp) < 1e-6);
    }

    /// <summary>The EXP a gain is worth with today's model: EXP after minus EXP before (see Progress.For).
    /// A 100 % score is a full combo when the gain made it one, otherwise the "100% bug" (no EXP). Before the gain,
    /// 100 % was the bug if the gain then made a full combo or a lower real mastery was typed in.</summary>
    public static double GainExp(ChartGain g, double difficulty, double fcExp, Weights? weights = null)
    {
        const double Full = 0.9995;
        bool afterFc = g.NewFullCombo;
        bool afterBroken = g.MasteryAfter >= Full && !afterFc;
        bool beforeBroken = g.MasteryBefore >= Full && (g.NewFullCombo || g.MasteryAfter < g.MasteryBefore);
        bool beforeFc = g.MasteryBefore >= Full && !beforeBroken;
        double after = afterBroken ? 0 : Progress.Exp(difficulty, fcExp, afterFc ? 1 : g.MasteryAfter, weights);
        double before = beforeBroken ? 0 : Progress.Exp(difficulty, fcExp, beforeFc ? 1 : g.MasteryBefore, weights);
        return Math.Max(0, after - before);
    }

    /// <summary>EXP earned, new full combos and charts improved from this day on (inclusive).</summary>
    public (double Exp, int FullCombos, int Charts) Since(DateTime from)
    {
        var days = Days.Where(d => !d.Start && d.Date >= from.Date).ToList();
        return (days.Sum(d => d.Exp), days.Sum(d => d.FullCombos), days.Sum(d => d.Charts.Count));
    }
}

/// <summary>A chart's score at one moment. Key: the chart (each chart once, like the levels).</summary>
public sealed class ChartState
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public double Mastery { get; set; }
    public double Exp { get; set; }
    public bool FullCombo { get; set; }
    /// <summary>The "100% bug": the game says 100 % without a full streak (no EXP).</summary>
    public bool Broken { get; set; }
    /// <summary>Last played (from the profile); only used while recording, not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public DateTime? LastPlayed { get; set; }
    /// <summary>The mastery was typed in by the player.</summary>
    public bool Typed { get; set; }
    /// <summary>Times played (profile); only used while recording.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int Played { get; set; }
    /// <summary>The score came from another, identical version of the chart; only used while recording.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Carried { get; set; }
}

public sealed class TrackState
{
    public int Level { get; set; }
    public double Exp { get; set; }
    public int FullCombos { get; set; }
}

public sealed class HistoryDay
{
    public DateTime Date { get; set; }
    public DateTime Updated { get; set; }
    /// <summary>The first record of a profile: where things stood, not a day of gains.</summary>
    public bool Start { get; set; }
    /// <summary>Levels by track (Rocksmith, Guitar, Lead, Rhythm, Bass) before the day's first gain and after its last.</summary>
    public Dictionary<string, TrackState> TracksBefore { get; set; } = [];
    public Dictionary<string, TrackState> Tracks { get; set; } = [];
    public List<ChartGain> Charts { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore] public double Exp => Charts.Sum(c => c.ExpGained);
    [System.Text.Json.Serialization.JsonIgnore] public int FullCombos => Charts.Count(c => c.NewFullCombo);
}

public sealed class ChartGain
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public double MasteryBefore { get; set; }
    public double MasteryAfter { get; set; }
    public double ExpGained { get; set; }
    public bool NewFullCombo { get; set; }
    public bool Typed { get; set; }
}
