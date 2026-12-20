using RsDiff.Core.Library;
using Xunit;

public class R74Tests
{
    [Fact]
    public void RepairFirstPlays_PutsBackMissedFirstPlays_Only()
    {
        var h = new ProgressHistory();
        var t0 = new DateTime(2026, 12, 4, 17, 0, 0);
        var tracks = new Dictionary<string, TrackState> { ["Bass"] = new() { Level = 5 } };
        ChartState C(string key, double m, int played, DateTime last, bool fc = true) =>
            new() { Key = key, Name = key, Path = "Bass", Mastery = m, Exp = 100, FullCombo = fc, Played = played, LastPlayed = last };
        var old = C("old", 1, 3, t0.AddDays(-10));
        h.Record("p", "Player", t0, [old], tracks);                      // start
        // What the bug left: four charts in Last without gains.
        var missed1 = C("m1", 1, 1, t0.AddMinutes(30));               // first play after the start: repaired
        var missed2 = C("m2", 1, 1, t0.AddDays(1).AddHours(1));       // next day, no day yet: a day of its own
        var replay = C("old", 1, 4, t0.AddMinutes(40));               // replayed, already in Last before: not a gain
        var twice = C("t", 1, 2, t0.AddMinutes(50));                  // played twice: can't tell, left alone
        var ph = h.Profiles["p"];
        foreach (var c in new[] { missed1, missed2, twice }) ph.Last[c.Key] = new ChartState { Key = c.Key, Mastery = 1, FullCombo = true, Exp = 100 };
        Assert.True(h.RepairFirstPlays("p", [missed1, missed2, replay, twice]));
        Assert.Equal(3, ph.Days.Count);
        Assert.True(ph.Days[0].Start);
        Assert.Equal(["m1"], ph.Days[1].Charts.Select(c => c.Key));
        Assert.Equal(t0.Date, ph.Days[1].Date);
        Assert.Equal(["m2"], ph.Days[2].Charts.Select(c => c.Key));
        Assert.True(ph.Days[1].Charts[0].NewFullCombo);
        Assert.False(h.RepairFirstPlays("p", [missed1, missed2, replay, twice]));   // nothing twice
    }
}
