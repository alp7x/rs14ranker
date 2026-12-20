namespace RsDiff.Core.Analysis;

/// <summary>
/// Every tunable number of the difficulty model, in one place so calibration only touches this file.
/// Distances are in millimetres, times in seconds.
/// </summary>
public sealed record Weights
{
    // --- Geometry ---------------------------------------------------------------
    public double GuitarScaleMm { get; init; } = 648;   // 25.5"
    public double BassScaleMm { get; init; } = 864;     // 34"
    /// <summary>Bass single-note lines: the stretch between notes played one after another is measured on this scale
    /// (R65). Bassists pivot the hand or use 1-2-4 fingering instead of holding both fingers down, so a line like
    /// fret 3 → 5 isn't a full 34" stretch (Down with the Sickness B rated above its Lead). Chords, double stops and
    /// shifts keep the real bass scale. Set to BassScaleMm for the old behaviour.</summary>
    public double BassLineStretchScaleMm { get; init; } = 648;

    /// <summary>Comfortable span between two fret-hand fingers (index 1 .. pinky 4), in mm.</summary>
    public double[,] ComfortSpanMm { get; init; } = new double[5, 5]
    {
        //        -   1   2   3   4
        /* - */ { 0,  0,  0,  0,  0 },
        /* 1 */ { 0,  0, 35, 57, 78 },
        /* 2 */ { 0,  0,  0, 30, 52 },
        /* 3 */ { 0,  0,  0,  0, 30 },
        /* 4 */ { 0,  0,  0,  0,  0 },
    };
    public double StretchUnitMm { get; init; } = 20;     // excess span that costs 1.0
    public double StretchCap { get; init; } = 2.0;       // max stretch cost per event
    public double StretchExponent { get; init; } = 1.5;
    public double CrossedFingerUnitMm { get; init; } = 10;  // higher finger behind a lower one
    public double MinFingerGapMm { get; init; } = 14;    // below this, adjacent fingers get cramped
    public double CrampCost { get; init; } = 0.25;

    /// <summary>How long a previous note keeps counting towards a stretch (hand stays in shape).</summary>
    public double StretchWindow { get; init; } = 0.35;

    // --- Timing curve -------------------------------------------------------------
    /// <summary>Reference gap: a note this far after the previous one has speed factor 1.</summary>
    public double ReferenceGap { get; init; } = 0.125;  // 16ths at 120 BPM
    public double SpeedExponent { get; init; } = 1.0;
    public double MinGap { get; init; } = 0.03;
    public double PrecisionFloor { get; init; } = 0.3;  // minimum share of the per-note cost for slow notes

    // --- Picking hand -------------------------------------------------------------
    public double StringChangeCost { get; init; } = 0.12;
    public double StringSkipCost { get; init; } = 0.22;   // per extra string skipped (into or out of a chord/strum)
    public double CrossFloor { get; init; } = 0.5;         // a string change keeps at least this share of its cost when slow (R68)
    public double PickedSkipCost { get; init; } = 1.2;    // per extra string skipped between two single picked notes (R68)
    public double ChordStrumExtra { get; init; } = 0.04;  // per extra string in a strum
    public double RollGap { get; init; } = 0.05;          // R76: single notes closer than this, neighbouring strings, one way, in a chord shape = a rolled strum (0 = off)
    public double StrumFactor { get; init; } = 0.65;       // strumming a chord needs less precision than picking one string
    public double RepeatFactor { get; init; } = 0.5;     // note/chord among the last 4 picks: repeating pattern
    public double TremoloPicksPerSecond { get; init; } = 8;
    public double TremoloPickCost { get; init; } = 0.45;
    public double FastRepeatGap { get; init; } = 0.094;    // repeats faster than this (16ths at 160 BPM) are tremolo-like...
    public double FastRepeatFactor { get; init; } = 0.7;   // ...and keep more of their cost than RepeatFactor
    public double PickFloor { get; init; } = 0.15;          // picking cost share for slow picks (G's PrecisionFloor elsewhere)
    public double PickSlowExponent { get; init; } = 2.0;   // > 1: picks slower than ReferenceGap get cheaper faster

    // --- Fretting hand ----------------------------------------------------------
    public double[] FingerPlacementCost { get; init; } = [1.0, 1.0, 1.0, 1.1, 1.3]; // thumb, index..pinky
    public double ShapeKeptFactor { get; init; } = 0.35;  // whole shape slid by the same number of frets

    // Neck position comfort: the middle of the neck is easiest.
    // Near the nut the frets are wide and the wrist is bent.
    public double LowFretDiscomfort { get; init; } = 0.4;  // extra cost at fret 1, fading out by fret 4
    public int LowFretEnd { get; init; } = 4;
    // Up high, two separate effects: frets narrower than a fingertip get cramped (depends on the fret's
    // width in mm, so it starts later on bass), and past the neck joint the body is in the way.
    public double CrampWidthMm { get; init; } = 19.5;      // ~12th fret on a 25.5" guitar
    public double CrampFullWidthMm { get; init; } = 12;    // fully cramped (~20th fret on guitar)
    public double CrampDiscomfort { get; init; } = 0.6;
    public bool HighFretByFhp { get; init; } = true;       // cramp / body reach from the hand position (FHP), not each note's fret
    public int BodyReachStart { get; init; } = 15;
    public double BodyReachDiscomfort { get; init; } = 0.5; // extra cost per 7 frets past BodyReachStart

    public double ShiftUnitMm { get; init; } = 25;
    public double ShiftDistanceExponent { get; init; } = 0.4;
    public double ShiftReferenceTime { get; init; } = 0.25;
    public double ShiftTimeExponent { get; init; } = 0.6;
    public double ShiftMinTimeFactor { get; init; } = 0.5;
    public double ShiftPlacementFactor { get; init; } = 0.5; // finger placement during a hand shift (shift counted separately)
    public double ShiftMaxTimeFactor { get; init; } = 1.5;
    // Chord hurdle (tier 2): forming and changing chord shapes is a step every player has to take once,
    // however slow the song. It adds a bounded amount to the song, so it lifts chord songs above
    // easy single-note songs but can never push them into the range of songs that are hard for experienced players.
    // Stale anchors (R67, external review #2): notes more than this many frets outside the anchor's reach move a virtual hand
    // instead (the anchor was left behind by the charter). -1 turns it off.
    public int StaleAnchorSlack { get; init; } = 2;
    public double HurdleBase { get; init; } = 1.4;         // any song with regular chord changes
    public double HurdleExtra { get; init; } = 1.0;        // more for harder shapes (barres, stretches), bounded
    public double HurdleScale { get; init; } = 1.0;        // raw shape-change cost that gives ~63% of HurdleMax
    public double HurdlePercentile { get; init; } = 0.75;  // typical hard change in the song
    public double HurdleMinShapeCost { get; init; } = 0.08; // shapes cheaper than this aren't a hurdle
    public double HurdleMinChanges { get; init; } = 20;    // fewer shape changes than this scale the hurdle down
    public double HurdleMinHardCost { get; init; } = 0.1;  // shapes with muting risk, a real barre or a stretch get the full hurdle
    public double HurdlePlainShare { get; init; } = 1.0;   // changes between different plain shapes (power chord -> octave) count like hard ones
    public double ShiftTimingSlack { get; init; } = 0.1;  // Rocksmith hit window: a shift may land slightly late (s)
    public int ReachSpanFrets { get; init; } = 4;          // notes within 5 frets = one hand position (with stretch)
    public double ShiftBySlideFactor { get; init; } = 0.5;
    public double ShiftWithinReachFactor { get; init; } = 0.6; // FHP change within reach of the recent notes (was free; R39)
    public double ShiftGapShare { get; init; } = 0.6;     // share of the note gap usable for a shift
    public double ShapeShiftFactor { get; init; } = 0.45;  // moving a held shape (e.g. power chord)
    // Chains of held-shape moves (R49, Kultusan Basi R): one move of a held shape (8x E5 -> 8x B5) keeps the
    // discounts above; from the second consecutive move with at most ShapeChainMaxGap between fretted events
    // (E5 D5 A5 G5 at eighths) they fade out over ShapeChainFull moves.
    public double ShapeChainShare { get; init; } = 1.0;      // how much of the discount a chain removes
    public double ShapeChainFull { get; init; } = 1;         // chained moves until the full effect
    public double ShapeChainMaxGap { get; init; } = 0.3;     // s between fretted events that still chain
    public double ShapeChainReachShare { get; init; } = 1.0; // also lifts ShiftWithinReachFactor
    public double StringSetHopCost { get; init; } = 0.5;     // chained move to other strings at the same hand position (Shifting)

    // --- Chord shapes -----------------------------------------------------------
    public double ChordFingerCost { get; init; } = 0.15;  // per finger beyond the first
    public double BarreCost { get; init; } = 0.4;
    public double BarreExtraStringCost { get; init; } = 0.08;
    public double SameFretCrowdCost { get; init; } = 0.15; // per finger beyond two on the same fret
    public double ChordWidthMinFrets { get; init; } = 3;   // chords spanning this many frets or more (4-fret octaves) need an immediate stretch
    public double ChordFreeWidthMm { get; init; } = 50;    // ...costed by width beyond this (lowest to highest fretted fret)
    public double ChordWidthUnitMm { get; init; } = 30;    // excess width that costs 1.0 (3 frets: ~0.15 at fret 10, ~0.5 at 7, ~0.9 at 5)
    public bool ChordFormTiming { get; init; } = true;     // chord change speed from the previous note's release, like shifts
    public double ChordCostExponent { get; init; } = 1.0;   // < 1: complex shapes grow more slowly vs simple ones
    public double ChordSpeedBlend { get; init; } = 0.4;     // how much chord-change cost depends on speed (0 = not at all)
    public double ShapeFloorWeight { get; init; } = 0.6;    // Chords skill >= this × hardest shapes (1.0 over-rated ordinary chord songs)
    public double ShapeFloorPercentile { get; init; } = 0.9;
    public int ShapeFloorMinShapes { get; init; } = 3;
    public double ChordRepeatFactor { get; init; } = 0.08; // same chord strummed again: only grip endurance

    // Accidental muting risk (user rule): a ringing string is at risk from fingers on thicker
    // strings that fret closer to the bridge than the ringing string's own fret.
    public double MuteRiskAdjacent { get; init; } = 1.0;  // thicker neighbour, pad leans on it
    public double MuteRiskArch { get; init; } = 0.15;     // finger arching over from further away
    public double MuteRiskSameFret { get; init; } = 0.15; // thicker neighbour on the same fret
    public double MuteRiskPerExtraString { get; init; } = 0.15;
    public double MuteRiskScale { get; init; } = 0.35;
    public double PalmMutedRiskFactor { get; init; } = 0.5;

    // --- Techniques (cost per note) ------------------------------------------------
    public double BendBase { get; init; } = 0.7;
    public double BendPerHalfStep { get; init; } = 0.45;
    // R76: a pre-bent note on the same fret right after a note that stayed bent: the bend is held and re-picked,
    // not bent again (Check My Brain bass). Below 0 = off (every bend costs a full bend).
    public double HeldBend { get; init; } = 0.3;
    public double HeldBendGap { get; init; } = 0.5;           // s from the end of the bent note to the next one
    public double Vibrato { get; init; } = 0.05; // not checked by Rocksmith, but players still perform it (user feedback)
    // R76: guitar 0.7 → 1.4 (player results showed slides cost more than D said; Rocksmith's rating agrees). Bass keeps 0.7.
    public double Slide { get; init; } = 1.4;                // pitched slide on guitar, first string (easy to miss in Rocksmith)
    public double BassSlide { get; init; } = 0.7;
    public double SlideExtraString { get; init; } = 0.4;     // each further string sliding with it (chord slide)
    // Timing: syncopated notes (off the beat, nothing struck on the beat before them), R40.
    public double SyncopationCost { get; init; } = 0.5;
    public double FineSyncopationFactor { get; init; } = 1.4;   // off the "and": 16ths, triplets
    public double BeatTolerance { get; init; } = 0.03;          // s
    public double GridFitTolerance { get; init; } = 0.025;       // share of a beat a note may miss a subdivision by when checking the grid fits…
    public double GridFitMaxMiss { get; init; } = 0.015;         // …and at most this many seconds (charted notes normally sit right on the grid)
    public double MinEighthShare { get; init; } = 0.3;           // CDLC grid believed only if at least this share of notes sit on beats or "and"s
    public double MaxGridShift { get; init; } = 0.1;             // seconds a CDLC beat map may be shifted as a whole to fit its notes
    public double GridShiftStep { get; init; } = 0.005;
    public double MaxOffGridShare { get; init; } = 0.1;         // more notes off the grid than this: the grid doesn't fit, no timing cost
    public double ChainedSlide { get; init; } = 0.4;          // a slide turning back after a slide (3 → 5 → 3), per string
    public double SlideGlideFactor { get; init; } = 0.15;     // a slide carrying on the same way by 1–2 frets: part of one long slide
    public double SameStringShiftFactor { get; init; } = 0.5; // shift between single notes on the same string
    public double UnpitchedSlide { get; init; } = 0.05;   // almost never missed in Rocksmith
    public double HammerPull { get; init; } = 0.6;           // R76: guitar 0.35 → 0.6 (as slides); bass keeps 0.35
    public double BassHammerPull { get; init; } = 0.35;
    public double Tap { get; init; } = 0.8;
    public double SlapPop { get; init; } = 0.4;
    public double Harmonic { get; init; } = 0.35;
    public double PinchHarmonic { get; init; } = 1.0;
    public double Tremolo { get; init; } = 0.4;
    public double PalmMute { get; init; } = 0.05; // not checked by Rocksmith, but players still perform it
    public double LowPitchDetection { get; init; } = 0.0;  // off: pitch shifters remove the problem (user feedback)
    public double HighFretDetection { get; init; } = 0.2;  // per note above fret 17 (harder to register)

    // --- Aggregation --------------------------------------------------------------
    public double StrainTau { get; init; } = 1.5;     // memory of the strain (seconds)
    public double ChunkLength { get; init; } = 1.0;
    public double PeakDecay { get; init; } = 0.9;     // weighting of the sorted chunk peaks
    public double PeakShare { get; init; } = 0.65;    // hardest parts vs whole-song average
    public double SkillCombineExponent { get; init; } = 1.5;

    public double PickingScale { get; init; } = 1.0;
    public double FrettingScale { get; init; } = 0.6;
    public double ShiftingScale { get; init; } = 1.1;
    public double ChordsScale { get; init; } = 1.0;
    public double TechniqueScale { get; init; } = 1.6;
    public double OverallScale { get; init; } = 1.0;

    // --- EXP ----------------------------------------------------------------------------
    // FC EXP = ExpBase × (D / ExpReferenceDifficulty)^1.5 × (notes / ExpReferenceNotes)^0.5.
    // Reference = median official guitar path (no bass, alt/bonus, RS1) in the v0.14 library export: D 4.655,
    // 2.81 notes/s → 506 notes in 3 min. So a median 3-min song gives 1,000 EXP and level 100 (1M EXP, user R19)
    // takes 1,000 such full combos.
    public double ExpBase { get; init; } = 1000;
    public double ExpReferenceDifficulty { get; init; } = 4.65;
    public double ExpDifficultyExponent { get; init; } = 1.5;
    // FC EXP grows with (D + offset) / (reference + offset): the offset lifts very easy songs (R34: Renegades of Funk L,
    // D 0.82, went from 62 to 154 EXP) while a median song keeps ~1,040 and the hardest lose a little (As I Am L
    // 17,799 → 14,212).
    public double ExpDifficultyOffset { get; init; } = 1;
    public double ExpReferenceNotes { get; init; } = 506;
    public double ExpLengthExponent { get; init; } = 0.5;

    // Earned EXP = FC EXP × mastery^k, k = ExpMissConstant / D kept in [ExpMinK, ExpMaxK] (misses cost more on easy
    // songs).
    public double ExpMissConstant { get; init; } = 15;
    public double ExpMinK { get; init; } = 0.75;
    public double ExpMaxK { get; init; } = 8;
    // Levels (Gentle curve, R21): reaching level L takes Level100 × L(L+1) / (100 × 101). Level 100 of a path = 1,000 full
    // combos of that path's median 3-min official song (official, no alt/bonus, no RS1, no disabled, no Notetrackers
    // exercises; median difficulty and median notes per 3 minutes taken separately). v0.64 (R76, exact over a whole
    // library incl. disc songs, from the `rsdiff notes` copies): Lead D 6.0024 / 497.80 notes (1,299 parts),
    // Rhythm D 5.0561 / 521.53 (1,261), Bass D 2.3768 / 495.06 (1,298). (v0.62: 1,297,589 / 1,105,355 / 457,870.)
    // Guitar = Lead + Rhythm, Rocksmith = all three (their level-100 totals add up too).
    // (v0.39–v0.61: 1,216,933 / 1,064,501 / 512,569 from v0.36 medians 5.49 / 4.84 / 2.66; v0.30–v0.36: 1,030,338 / 975,509 /
    // 459,845; before the +1 offset 1,039,986 / 966,704 / 365,432.)
    public double Level100Lead { get; init; } = 1_368_531;
    public double Level100Rhythm { get; init; } = 1_126_621;
    public double Level100Bass { get; init; } = 457_026;
    // Full combo: 100% peak mastery and a best streak of at least the chart's notes without ignored notes (the streak
    // can't include ignored notes: Molchat L 649 of 657, Transmission L 42 of 132). Minus this tolerance.
    public int FcStreakTolerance { get; init; } = 0;
    // 100% mastery without a full streak = broken chart (old CDLC gave 100% despite misses): no EXP (Library/Progress.cs).

    public static Weights Default { get; } = new();

}
