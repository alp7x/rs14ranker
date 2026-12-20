using RsDiff.Core;
using RsDiff.Core.Analysis;
using Xunit;

public class R69Tests
{
    // A slow single-note line (a note every 0.7 s), either on one string or jumping/skipping strings like Amie's bass.
    private static Arrangement Line(int[] strings, bool bass = true)
    {
        var a = new Arrangement { Name = bass ? "Bass" : "Lead", Path = bass ? "Bass" : "Lead" };
        a.Anchors.Add(new Anchor { Time = 0, Fret = 5, Width = 4 });
        double t = 1;
        for (int i = 0; i < 300; i++, t += 0.7)
            a.Events.Add(new Event { Time = t, Notes = [new Note { Time = t, String = strings[i % strings.Length], Fret = 5 + 2 * (i % 2) }] });
        a.SongLength = t + 1;
        if (bass) a.Tuning = [0, 0, 0, 0, 0, 0];
        return a;
    }

    [Fact]
    public void SlowStringChanges_CostMore_ThanOneString()
    {
        var oldW = new Weights { PickedSkipCost = 0.22, CrossFloor = 0 };
        double oneNew = new Analyzer().Analyze(Line([1])).SkillValue(Skill.Picking);
        double crossNew = new Analyzer().Analyze(Line([2, 0, 1, 3])).SkillValue(Skill.Picking);
        double oneOld = new Analyzer(oldW).Analyze(Line([1])).SkillValue(Skill.Picking);
        double crossOld = new Analyzer(oldW).Analyze(Line([2, 0, 1, 3])).SkillValue(Skill.Picking);
        Assert.Equal(oneOld, oneNew, 9);                          // a one-string line is unchanged
        Assert.True(crossNew / oneNew > 1.25 * (crossOld / oneOld)); // string changes now count when slow
    }
}
