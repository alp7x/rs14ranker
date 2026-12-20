using RsDiff.Core.Formats;
using Xunit;

public class R70Tests
{
    [Fact]
    public void PsarcWriter_RoundTrips()
    {
        var rnd = new Random(1);
        byte[] Noise(int n) { var b = new byte[n]; rnd.NextBytes(b); return b; }
        var files = new List<(string, byte[])>
        {
            ("manifests/songs_dlc_x/x_lead.json", System.Text.Encoding.UTF8.GetBytes(new string('a', 70000))),
            ("songs/bin/generic/x_lead.sng", Noise(65536 * 2 + 123)),   // incompressible: full blocks stored, last zlib
            ("songs/bin/generic/x_empty.sng", []),
            ("toolkit.version", Noise(65536)),
        };
        var ms = new MemoryStream();
        PsarcWriter.Write(ms, files);
        ms.Position = 0;
        using var p = new Psarc(ms);
        Assert.Equal(files.Select(f => f.Item1), p.Names);
        foreach (var (n, d) in files) Assert.Equal(d, p.Read(n));
    }

    [Fact]
    public void NoteData_KeepsOnlyWhatTheAnalysisReads()
    {
        Assert.True(PsarcWriter.IsNoteData("songs/bin/generic/abc_lead.sng"));
        Assert.True(PsarcWriter.IsNoteData("manifests/songs_dlc_abc/abc_lead.json"));
        Assert.True(PsarcWriter.IsNoteData("songs/arr/abc_lead.xml"));
        Assert.True(PsarcWriter.IsNoteData("toolkit.version"));
        Assert.False(PsarcWriter.IsNoteData("songs/bin/generic/abc_vocals.sng"));
        Assert.False(PsarcWriter.IsNoteData("audio/windows/123.wem"));
        Assert.False(PsarcWriter.IsNoteData("gfxassets/album_art/album_abc_256.dds"));
    }
}
