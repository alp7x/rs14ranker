using RsDiff.Core;
using RsDiff.Core.Analysis;
using RsDiff.Core.Library;
using Xunit;

/// <summary>R82 (Analyzer 0.35): continuous step-by-step glides (linked or unlinked) keep fingers on the strings in
/// Fretting/Chords and cap fast unlinked glide picking at the tremolo rate, without affecting normal slides or chord chains.</summary>
public class R82Tests
{
    private static Arrangement Arr()
    {
        var a = new Arrangement { Name = "Lead", Path = "Lead" };
        a.Anchors.Add(new Anchor { Time = 0, Fret = 4, Width = 4 });
        return a;
    }

    // Two 2.7 s bars of chromatic double-stop glissando (4 -> 16 -> 4 -> 16 -> 12) at 68 ms steps (like Don't Hold Back).
    private static Arrangement ChromaticDoubleStopGlide(bool linked, bool withSlides)
    {
        var a = Arr();
        int[] seq = [.. Enumerable.Range(4, 13), .. Enumerable.Range(4, 12).Reverse(), .. Enumerable.Range(5, 12), 15, 14, 13, 12];
        double[] starts = [10.0, 40.0];
        foreach (double s0 in starts)
        {
            for (int i = 0; i < seq.Length; i++)
            {
                double t = s0 + i * 0.068;
                int fret = seq[i];
                int next = i + 1 < seq.Length ? seq[i + 1] : -1;
                var tech = withSlides && next >= 0 ? (linked ? Tech.Slide | Tech.LinkNext : Tech.Slide) : Tech.None;
                int sl = withSlides ? next : -1;
                double sus = withSlides && next >= 0 ? 0.065 : 0;
                a.Events.Add(new Event
                {
                    Time = t,
                    ChordId = 0,
                    Notes =
                    [
                        new Note { Time = t, String = 2, Fret = fret, Finger = 2, Sustain = sus, SlideTo = sl, Tech = tech },
                        new Note { Time = t, String = 3, Fret = fret, Finger = 3, Sustain = sus, SlideTo = sl, Tech = tech },
                    ],
                });
            }
        }
        a.SongLength = 60;
        return a;
    }

    [Fact]
    public void UnlinkedChordGlide_DoesNotExplodeFrettingTechniqueOrPicking()
    {
        var unlinked = new Analyzer().Analyze(ChromaticDoubleStopGlide(linked: false, withSlides: true));
        var linked = new Analyzer().Analyze(ChromaticDoubleStopGlide(linked: true, withSlides: true));
        var hopped = new Analyzer().Analyze(ChromaticDoubleStopGlide(linked: false, withSlides: false));

        // Gliding keeps fingers on the strings: Fretting matches the linked glide and is far below hopped chords.
        Assert.Equal(linked.SkillValue(Skill.Fretting), unlinked.SkillValue(Skill.Fretting), 6);
        Assert.True(unlinked.SkillValue(Skill.Fretting) < hopped.SkillValue(Skill.Fretting) * 0.15,
            $"Fretting: unlinked={unlinked.SkillValue(Skill.Fretting):0.00} vs hopped={hopped.SkillValue(Skill.Fretting):0.00}");
        // Picking on a fast unlinked glide is capped at the tremolo rate, far below 15/s distinct chord attacks.
        Assert.True(unlinked.SkillValue(Skill.Picking) < hopped.SkillValue(Skill.Picking) * 0.4,
            $"Picking: unlinked={unlinked.SkillValue(Skill.Picking):0.00} vs hopped={hopped.SkillValue(Skill.Picking):0.00}");
        // Overall rating stays reasonable instead of exploding above shred solos.
        Assert.True(unlinked.Difficulty < 7.0, $"Expected reasonable difficulty, got {unlinked.Difficulty:0.00}");
    }

    [Fact]
    public void LinkedSingleNoteGlide_DoesNotChargeFingerPlacementEachFret()
    {
        var glide = Arr();
        var picked = Arr();
        for (int rep = 0; rep < 4; rep++)
        {
            double s0 = 2 + rep * 4;
            for (int f = 10; f <= 21; f++)
            {
                double t = s0 + (f - 10) * 0.08;
                bool more = f < 21;
                glide.Events.Add(new Event
                {
                    Time = t,
                    Notes = [new Note { Time = t, String = 4, Fret = f, Sustain = more ? 0.078 : 0, SlideTo = more ? f + 1 : -1, Tech = more ? Tech.Slide | Tech.LinkNext : Tech.None }],
                });
                picked.Events.Add(new Event
                {
                    Time = t,
                    Notes = [new Note { Time = t, String = 4, Fret = f }],
                });
            }
        }
        glide.SongLength = 25;
        picked.SongLength = 25;

        double glideFret = new Analyzer().Analyze(glide).SkillValue(Skill.Fretting);
        double pickedFret = new Analyzer().Analyze(picked).SkillValue(Skill.Fretting);
        Assert.True(glideFret < pickedFret * 0.25, $"glideFret={glideFret:0.00} vs pickedFret={pickedFret:0.00}");
    }

    [Fact]
    public void SingleSlidesReversalsAndShapeChains_KeepFullDifficulty()
    {
        // Rapid hopped power chords (R49 shapeChain, no slides): must still trigger full Fretting difficulty.
        var chain = Arr();
        int[] frets = [5, 7, 3, 8, 5, 7, 3, 8];
        for (int i = 0; i < 40; i++)
        {
            double t = 1 + i * 0.2;
            int f = frets[i % frets.Length];
            chain.Events.Add(new Event
            {
                Time = t,
                ChordId = 0,
                Notes =
                [
                    new Note { Time = t, String = 0, Fret = f, Finger = 1 },
                    new Note { Time = t, String = 1, Fret = f + 2, Finger = 3 },
                ],
            });
        }
        chain.SongLength = 12;
        var rChain = new Analyzer().Analyze(chain);
        Assert.True(rChain.SkillValue(Skill.Fretting) > 4.0, $"Expected shape-chain Fretting > 4, got {rChain.SkillValue(Skill.Fretting):0.00}");

        // Reversing linked slide (3 -> 5 -> 3 -> 5): NOT a same-direction glide, so Technique still pays ChainedSlide.
        var rev = Arr();
        for (int i = 0; i < 20; i++)
        {
            double t = 1 + i * 0.14;
            int f = i % 2 == 0 ? 3 : 5, to = i % 2 == 0 ? 5 : 3;
            rev.Events.Add(new Event
            {
                Time = t,
                Notes = [new Note { Time = t, String = 1, Fret = f, Sustain = 0.138, SlideTo = to, Tech = Tech.Slide | Tech.LinkNext }],
            });
        }
        rev.SongLength = 6;
        var rRev = new Analyzer().Analyze(rev);
        Assert.True(rRev.SkillValue(Skill.Technique) > 10.0, $"Expected reversing slides Technique > 10, got {rRev.SkillValue(Skill.Technique):0.00}");
    }

    [Fact]
    public void Levels_ContinueAbove100OnTheSameCurve()
    {
        double l100 = Progress.Level100("Lead");
        foreach (int target in new[] { 0, 1, 50, 99, 100, 101, 150, 200 })
        {
            double exp = Progress.ExpForLevel(target, l100);
            var (lvl, toNext) = Progress.Level(exp, l100);
            Assert.Equal(target, lvl);
            Assert.InRange(toNext, 0, 1e-9);
        }
        // Halfway between Level 100 and Level 101
        double mid = (Progress.ExpForLevel(100, l100) + Progress.ExpForLevel(101, l100)) / 2;
        var (mLvl, mNext) = Progress.Level(mid, l100);
        Assert.Equal(100, mLvl);
        Assert.Equal(0.5, mNext, 6);
        // Damaged / non-finite EXP stays safe
        Assert.Equal((0, 0), Progress.Level(-10, l100));
        Assert.Equal((0, 0), Progress.Level(double.NaN, l100));
        Assert.Equal((0, 0), Progress.Level(double.PositiveInfinity, l100));
    }
}
