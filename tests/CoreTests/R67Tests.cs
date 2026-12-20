using RsDiff.Core;
using RsDiff.Core.Analysis;
using Xunit;
using Xunit.Abstractions;

public class R67Tests(ITestOutputHelper output)
{
    // A lick at frets 12-15, then 3-6, then 12-15 again; 4 notes per second.
    private static Arrangement Lick(bool stale)
    {
        var a = new Arrangement { Name = "Lead", Path = "Lead" };
        int[] baseFret = [12, 3, 12];
        double t = 1;
        for (int part = 0; part < 3; part++)
        {
            if (!stale) a.Anchors.Add(new Anchor { Time = t - 0.01, Fret = baseFret[part], Width = 4 });
            for (int i = 0; i < 48; i++, t += 0.15)
                a.Events.Add(new Event { Time = t, Notes = [new Note { Time = t, String = 1 + (i / 4) % 3, Fret = baseFret[part] + (i * 3) % 4 }] });
            t += 0.3;
        }
        if (stale) a.Anchors.Add(new Anchor { Time = 0, Fret = 1, Width = 4 });
        a.SongLength = t + 1;
        return a;
    }

    [Fact]
    public void StaleAnchor_RatedLikeCorrectAnchors()
    {
        double good = new Analyzer().Analyze(Lick(false)).Difficulty;
        double staleGuard = new Analyzer().Analyze(Lick(true)).Difficulty;
        double staleOld = new Analyzer(new Weights { StaleAnchorSlack = -1 }).Analyze(Lick(true)).Difficulty;
        double goodOld = new Analyzer(new Weights { StaleAnchorSlack = -1 }).Analyze(Lick(false)).Difficulty;
        output.WriteLine($"good {good:0.000} goodOld {goodOld:0.000} staleGuard {staleGuard:0.000} staleOld {staleOld:0.000}");
        Assert.Equal(goodOld, good, 9);                       // correct anchors: unchanged
        Assert.True(Math.Abs(staleOld - good) > 0.5);         // the old model got the stale chart wrong (here: too hard, all pinky)
        Assert.True(Math.Abs(staleGuard - good) < Math.Abs(staleOld - good) / 3);
    }
}
