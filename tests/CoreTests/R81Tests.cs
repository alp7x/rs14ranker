using RsDiff.Core.Library;
using Xunit;

/// <summary>R81 (code review of December 2026); the app side is checked in tests/Headless.</summary>
public class R81Tests
{
    [Theory]
    [InlineData(0.96459999999999990, 0.9646)]   // 96.46 typed
    [InlineData(0.99996, 0.9999)]               // still not 100 %
    [InlineData(1.0, 1.0)]
    public void Shown_FloorsWithoutLosingATypedHundredth(double mastery, double shown) =>
        Assert.Equal(shown, Progress.Shown(mastery), 10);

    [Fact]
    public void NumberPaths_CountsPerFileAndPath()
    {
        LibraryEntry E(string file, string path, int index, long ticks = 1) => new() { File = file, Path = path, Index = index, FileTicks = ticks };
        var a = E("a", "Bonus Lead", 2);
        var b = E("a", "Bonus Lead", 1);
        var lead = E("a", "Lead", 0);
        var elsewhere = E("b", "Bonus Lead", 1);
        var replaced = E("a", "Lead", 0, ticks: 0);   // an earlier state of the same file
        LibraryEntry.NumberPaths([a, b, lead, elsewhere, replaced]);
        Assert.Equal([2, 1, 1, 1, 1], new[] { a, b, lead, elsewhere, replaced }.Select(e => e.PathNumber));
    }

    [Fact]
    public void Library_UnreadableFileIsKeptAndReported()
    {
        string dir = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(dir, "library.json");
        File.WriteAllText(file, "{ broken");
        var store = LibraryStore.Load(file);
        Assert.Contains("restore an earlier backup", store.LoadProblem);
        Assert.Equal("{ broken", File.ReadAllText(Assert.Single(Directory.GetFiles(dir, "*.unreadable-*"))));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Library_ReplacedIsSaved()
    {
        string dir = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(dir, "library.json");
        var s = new LibraryStore { Entries = [new() { File = "x", Replaced = true }, new() { File = "y" }] };
        s.Save(file);
        Assert.Equal([true, false], LibraryStore.Load(file).Entries.Select(e => e.Replaced));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void History_GainsFromTheGameAreNeverTakenBack()
    {
        var h = new ProgressHistory();
        var tracks = new Dictionary<string, TrackState>();
        ChartState S(double m, bool typed) => new() { Key = "k", Name = "n", Path = "Lead", Mastery = m, Exp = m * 100, Typed = typed, LastPlayed = DateTime.Now.AddMinutes(1) };
        h.Record("p", "P", DateTime.Now, [S(0.5, false)], tracks);
        h.Record("p", "P", DateTime.Now, [S(0.9, false)], tracks);
        h.Record("p", "P", DateTime.Now, [S(0.7, true)], tracks);   // typed lower than the game's
        var g = Assert.Single(h.Profiles["p"].Days[^1].Charts);
        Assert.Equal(0.9, g.MasteryAfter);
    }
}
