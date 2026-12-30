using RsDiff.Core.Analysis;
using RsDiff.Core.Profile;

namespace RsDiff.Core.Library;

/// <summary>Player progress on one arrangement. Broken: 100% mastery without a full streak — old broken CDLC gave
/// 100% even with misses (R25: in practice such charts are broken), so it earns no EXP.</summary>
public sealed record ArrangementProgress(double Mastery, bool FullCombo, int Streak, int Played, string LastPlayed, double Exp,
    bool Broken = false, double? GameMastery = null)
{
    /// <summary>The mastery was typed in by the player (GameMastery holds what the profile said).</summary>
    public bool Edited { get; init; }
    /// <summary>The score was made on another file of the same chart (an earlier version whose notes are identical).</summary>
    public bool Carried { get; init; }
}

/// <summary>EXP and levels (see Weights for the formulas).</summary>
public static class Progress
{
    public static ArrangementProgress? For(LibraryEntry e, ArrangementStats? s, Weights? weights = null, double? edited = null)
    {
        var w = weights ?? Weights.Default;
        if (edited is { } typed && !double.IsFinite(typed)) edited = null; // a damaged value: use the game's
        if (edited is { } em)
        {
            em = Math.Clamp(em, 0, 1);
            bool fc = em >= 0.9995;
            return new ArrangementProgress(em, fc, s?.Streak ?? 0, s?.PlayedCount ?? 0, s?.LastPlayed ?? "",
                Exp(e.Difficulty, e.FcExp, fc ? 1 : em, w), false, s?.MasteryPeak) { Edited = true };
        }
        if (s is null) return null;
        bool full = s.MasteryPeak >= 0.9995 && s.Streak > 0 && s.Streak >= e.Notes - w.FcStreakTolerance;
        double m = double.IsFinite(s.MasteryPeak) ? Math.Clamp(s.MasteryPeak, 0, 1) : 0;
        bool broken = m >= 0.9995 && !full;
        // A full combo earns the whole FC EXP, also when the game stored 99.95–99.99 % (like a typed full combo).
        return new ArrangementProgress(m, full, s.Streak, s.PlayedCount, s.LastPlayed,
            broken ? 0 : Exp(e.Difficulty, e.FcExp, full ? 1 : m, w), broken);
    }

    /// <summary>Whether the profile score <paramref name="candidate"/> is better for this chart than <paramref name="current"/>
    /// (carried scores of identical versions): more EXP first, so a "100% bug" score (0 EXP) never beats a real one;
    /// then higher mastery, then the longer streak.</summary>
    public static bool IsBetter(LibraryEntry e, ArrangementStats? current, ArrangementStats candidate, Weights? weights = null)
    {
        if (current is null) return true;
        var a = For(e, current, weights)!;
        var b = For(e, candidate, weights)!;
        if (Math.Abs(b.Exp - a.Exp) > 1e-9) return b.Exp > a.Exp;
        if (Math.Abs(b.Mastery - a.Mastery) > 1e-9) return b.Mastery > a.Mastery;
        return b.Streak > a.Streak;
    }

    public static double Exp(double difficulty, double fcExp, double mastery, Weights? weights = null)
    {
        var w = weights ?? Weights.Default;
        if (!(mastery > 0) || !(difficulty > 0) || !double.IsFinite(mastery) || !double.IsFinite(fcExp)) return 0;
        double k = Math.Clamp(w.ExpMissConstant / difficulty, w.ExpMinK, w.ExpMaxK);
        return fcExp * Math.Pow(mastery, k);
    }

    /// <summary>A mastery as it is shown: floored to 0.01 % like the game (99.996 % isn't 100.00 %). The tiny extra keeps a
    /// value typed with two decimals (R81: 96.46 is stored as 0.96459999…, which showed as 96.45).</summary>
    public static double Shown(double mastery) => Math.Floor(mastery * 10000 + 1e-6) / 10000;

    /// <summary>Total EXP needed to reach a level (Gentle curve) when level 100 takes level100 EXP.</summary>
    public static double ExpForLevel(int level, double level100) => level100 * level * (level + 1) / (100.0 * 101.0);

    /// <summary>Level reached with this much EXP (0 and up; Level 100 is the reference milestone), and the share of the way to the next level.</summary>
    public static (int Level, double ToNext) Level(double exp, double level100)
    {
        if (!(exp > 0) || !(level100 > 0) || !double.IsFinite(exp) || !double.IsFinite(level100)) return (0, 0);
        double q = exp * (100.0 * 101.0) / level100;
        int level = (int)Math.Min(int.MaxValue - 1, Math.Floor((Math.Sqrt(1 + 4 * q) - 1) / 2));
        while (level > 0 && exp < ExpForLevel(level, level100)) level--;
        while (level < int.MaxValue - 1 && exp >= ExpForLevel(level + 1, level100)) level++;
        double a = ExpForLevel(level, level100), b = ExpForLevel(level + 1, level100);
        return (level, b > a ? Math.Clamp((exp - a) / (b - a), 0, 1) : 0);
    }

    /// <summary>EXP needed for level 100 of a track: "Lead", "Rhythm", "Bass", "Guitar" (Lead + Rhythm) or "Rocksmith" (all).</summary>
    public static double Level100(string track, Weights? weights = null)
    {
        var w = weights ?? Weights.Default;
        return track switch
        {
            "Lead" => w.Level100Lead,
            "Rhythm" => w.Level100Rhythm,
            "Bass" => w.Level100Bass,
            "Guitar" => w.Level100Lead + w.Level100Rhythm,
            _ => w.Level100Lead + w.Level100Rhythm + w.Level100Bass,
        };
    }
}
