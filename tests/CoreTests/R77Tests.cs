using RsDiff.Core.Library;
using Xunit;

public class R77Tests
{
    [Fact]
    public void Relevel_DaysChainFromTodaysLevels()
    {
        var ph = new ProfileHistory();
        var stale = new Dictionary<string, TrackState> { ["Rocksmith"] = new() { Level = 35, Exp = 99999 }, ["Bass"] = new() { Level = 35, Exp = 99999 } };
        ph.Days.Add(new HistoryDay { Start = true, Tracks = stale, TracksBefore = stale });
        ph.Days.Add(new HistoryDay { Charts = [new ChartGain { Path = "Bass", ExpGained = 400, NewFullCombo = true }] });
        ph.Days.Add(new HistoryDay { Charts = [new ChartGain { Path = "Bass", ExpGained = 600, NewFullCombo = true }] });
        var now = new Dictionary<string, TrackState>
        {
            ["Rocksmith"] = new() { Exp = 10_000, FullCombos = 12 },
            ["Bass"] = new() { Exp = 10_000, FullCombos = 12 },
        };
        Assert.True(ph.Relevel(now));
        Assert.Equal(10_000, ph.Days[2].Tracks["Bass"].Exp, 6);
        Assert.Equal(9_400, ph.Days[2].TracksBefore["Bass"].Exp, 6);
        Assert.Equal(9_400, ph.Days[1].Tracks["Bass"].Exp, 6);           // each day starts where the one before ended
        Assert.Equal(9_000, ph.Days[1].TracksBefore["Bass"].Exp, 6);
        Assert.Equal(9_000, ph.Days[0].Tracks["Bass"].Exp, 6);           // the start, worked out again
        Assert.Equal(10, ph.Days[0].Tracks["Bass"].FullCombos);
        Assert.Equal(Progress.Level(9_000, Progress.Level100("Bass")).Level, ph.Days[0].Tracks["Bass"].Level);
        Assert.False(ph.Relevel(now));
    }
}
