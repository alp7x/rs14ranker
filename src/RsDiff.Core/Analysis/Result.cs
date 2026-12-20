namespace RsDiff.Core.Analysis;

public enum Skill { Picking, Fretting, Shifting, Chords, Technique }

public sealed record SkillScore(Skill Skill, double Value, double Peak, double Average);

/// <summary>Difficulty of one phrase. Section = readable section label ("Verse 2"); Name = the chart's phrase name.</summary>
public sealed record PhraseScore(int Index, string Name, double Time, double EndTime, double Difficulty, string Section = "",
    int MaxDifficulty = 0); // MaxDifficulty: the phrase's number of DD levels − 1, which Rocksmith uses for its phrase bar

/// <summary>A hard moment worth looking at in Riff Repeater.</summary>
public sealed record HardSpot(double Time, Skill Skill, double Strain, string Description);

public sealed class ArrangementResult
{
    public required Arrangement Arrangement { get; init; }
    public double Difficulty { get; init; }
    public double FcExp { get; init; }
    public int CountedNotes { get; init; }
    public int IgnoredEvents { get; init; }
    public required IReadOnlyList<SkillScore> Skills { get; init; }
    public required IReadOnlyList<PhraseScore> Phrases { get; init; }
    public required IReadOnlyList<HardSpot> HardSpots { get; init; }

    /// <summary>Total strain over time (chunk start time, strain), for the difficulty graph.</summary>
    public required IReadOnlyList<(double Time, double Strain)> Graph { get; init; }

    public double SkillValue(Skill s) => Skills.First(x => x.Skill == s).Value;
}
