using RsDiff.Core;
using RsDiff.Core.Analysis;
using Xunit;

public class R76Tests
{
    private static Arrangement Arr(string path = "Rhythm")
    {
        var a = new Arrangement { Name = path, Path = path };
        a.Anchors.Add(new Anchor { Time = 0, Fret = 1, Width = 4 });
        return a;
    }

    // A G chord (320003) rolled as six single notes 30 ms apart, once every 2 s, inside a chord hand shape.
    private static Arrangement Rolled(bool shape)
    {
        var a = Arr();
        a.Templates.Add(new ChordTemplate("G", [3, 2, 0, 0, 0, 3], [2, 1, -1, -1, -1, 3], false));
        int[] frets = [3, 2, 0, 0, 0, 3];
        for (int k = 0; k < 60; k++)
        {
            double t0 = 1 + 2 * k;
            if (shape) a.HandShapes.Add(new HandShape(0, t0 - 0.01, t0 + 1.5, false));
            for (int s = 0; s < 6; s++)
                a.Events.Add(new Event { Time = t0 + 0.03 * s, Notes = [new Note { Time = t0 + 0.03 * s, String = s, Fret = frets[s], Sustain = 1.2 }] });
        }
        a.SongLength = 125;
        return a;
    }

    [Fact]
    public void RolledChord_InAShape_IsAStrumNotSixFastPicks()
    {
        double rolled = new Analyzer().Analyze(Rolled(true)).Difficulty;
        double before = new Analyzer(new Weights { RollGap = 0 }).Analyze(Rolled(true)).Difficulty;
        double noShape = new Analyzer().Analyze(Rolled(false)).Difficulty;
        Assert.True(rolled < before * 0.6, $"{rolled} vs {before}");
        Assert.Equal(new Analyzer(new Weights { RollGap = 0 }).Analyze(Rolled(false)).Difficulty, noShape, 9);  // no shape: fast picks as before
    }

    private static Arrangement Bends(bool held)
    {
        var a = Arr("Bass");
        for (int i = 0; i < 200; i++)
        {
            double t = 1 + 0.26 * i;
            a.Events.Add(new Event { Time = t, Notes = [new Note { Time = t, String = 0, Fret = 3, Bend = 1, Tech = Tech.Bend, PreBend = held && i > 0, EndsBent = held }] });
        }
        a.SongLength = 60;
        return a;
    }

    [Fact]
    public void HeldBend_RepickedIsCheaperThanBendingEachTime()
    {
        double held = new Analyzer().Analyze(Bends(true)).SkillValue(Skill.Technique);
        double rebent = new Analyzer().Analyze(Bends(false)).SkillValue(Skill.Technique);
        Assert.True(held < rebent * 0.5, $"{held} vs {rebent}");
    }

    private static Arrangement Legato(string path)
    {
        var a = Arr(path);
        for (int i = 0; i < 200; i++)
        {
            double t = 1 + 0.2 * i;
            a.Events.Add(new Event { Time = t, Notes = [new Note { Time = t, String = 2, Fret = i % 2 == 0 ? 5 : 7, Tech = i % 2 == 0 ? Tech.None : Tech.HammerOn }] });
        }
        a.SongLength = 45;
        return a;
    }

    [Fact]
    public void Legato_CostsMoreOnGuitar_BassUnchanged()
    {
        var old = new Weights { HammerPull = 0.35, Slide = 0.7 };
        Assert.True(new Analyzer().Analyze(Legato("Lead")).SkillValue(Skill.Technique) > new Analyzer(old).Analyze(Legato("Lead")).SkillValue(Skill.Technique) * 1.5);
        Assert.Equal(new Analyzer(old).Analyze(Legato("Bass")).Difficulty, new Analyzer().Analyze(Legato("Bass")).Difficulty, 9);
    }
}
