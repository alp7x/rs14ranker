using RsDiff.Core.Library;
using Xunit;

public class R73Tests
{
    private const double D = 5, Fc = 1000;
    private static double E(double m) => Progress.Exp(D, Fc, m);

    [Theory]
    [InlineData(0.0, 0.8, false)]   // first play
    [InlineData(0.8, 0.9, false)]   // better mastery
    [InlineData(0.8, 0.9996, true)] // full combo at 99.96 %: the whole FC EXP
    public void GainExp_FollowsTheModel(double before, double after, bool fc)
    {
        var g = new ChartGain { MasteryBefore = before, MasteryAfter = after, NewFullCombo = fc };
        Assert.Equal((fc ? Fc : E(after)) - E(before), ProfileHistory.GainExp(g, D, Fc), 6);
    }

    [Fact]
    public void GainExp_HundredPercentBug()
    {
        // 100 % without a full streak: no EXP.
        Assert.Equal(0, ProfileHistory.GainExp(new ChartGain { MasteryBefore = 0.8, MasteryAfter = 1 }, D, Fc), 6);
        // The bug, then a real full combo: the whole FC EXP.
        Assert.Equal(Fc, ProfileHistory.GainExp(new ChartGain { MasteryBefore = 1, MasteryAfter = 1, NewFullCombo = true }, D, Fc), 6);
        // The bug, then the real mastery typed in: that mastery's EXP.
        Assert.Equal(E(0.97), ProfileHistory.GainExp(new ChartGain { MasteryBefore = 1, MasteryAfter = 0.97, Typed = true }, D, Fc), 6);
    }

    [Fact]
    public void Reprice_UpdatesKnownCharts_KeepsGoneOnes()
    {
        var ph = new ProfileHistory();
        ph.Days.Add(new HistoryDay { Charts = [
            new ChartGain { Key = "a", MasteryBefore = 0, MasteryAfter = 1, NewFullCombo = true, ExpGained = 900 },
            new ChartGain { Key = "gone", MasteryBefore = 0, MasteryAfter = 1, NewFullCombo = true, ExpGained = 500 } ] });
        Assert.True(ph.Reprice(k => k == "a" ? (D, Fc) : null));
        Assert.Equal(Fc, ph.Days[0].Charts[0].ExpGained, 6);
        Assert.Equal(500, ph.Days[0].Charts[1].ExpGained, 6);
        Assert.False(ph.Reprice(k => k == "a" ? (D, Fc) : null));
    }
}
