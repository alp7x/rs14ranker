namespace RsDiff.Core.Analysis;

/// <summary>
/// Computes the difficulty of an arrangement.
///
/// Every note/chord produces a cost in five skills (Picking, Fretting, Shifting, Chords, Technique).
/// Costs feed an exponentially decaying "strain" per skill (dense hard passages build up, easy parts decay).
/// The song is cut into chunks; per chunk the skill peaks are combined into one value, and the final
/// difficulty blends the hardest chunks with the average over the playing time.
/// </summary>
public sealed class Analyzer(Weights? weights = null)
{
    /// <summary>Analyzer code version: bump when the analysis changes in a way the weights don't show, so cached
    /// library results are recomputed.</summary>
    public const string Version = "0.35"; // 0.35: step-by-step glides (linked or unlinked) keep fingers on the strings in Fretting/Chords and cap fast unlinked glide picking at the tremolo rate; 0.34: open tunings by name (Open E, Open G…), only spelled-out tunings are analysed again; 0.33: offsets that aren't whole semitones stay in the A reference (E Standard: A461), only those charts are analysed again; 0.32: 7/8-string tunings get octave numbers too (only those are analysed again, see LibraryStore.Load); 0.31: tuning names with ♭/♯, one-letter drops, octave numbers (R50); 0.30: entries get a content id (ChartId); 0.29: Notes no longer counts ignored slide/link notes (v0.36 made real full combos look like the 100% bug); 0.28: bass-on-guitar-path needs a guitar part a register higher (9-string guitars); 0.26: 5/6-string bass charted on Rhythm counts as Bass; 0.21: tuning names include the cent offset; 0.22: whole Hz

    private readonly Weights W = weights ?? Weights.Default;

    private static readonly int[] StringOffsets = [0, 5, 10, 15, 19, 24]; // standard tuning, semitones above low E

    private readonly record struct Fretted(int String, int Fret, int Finger, double Sustain);

    private sealed class Prepared
    {
        public double Time;
        public List<Note> Notes = [];
        public bool IsChord;
        public int ChordId = -1;
        public Tech ChordTech;
        /// <summary>False for an event kept only for its ignored slide/link notes: it is analysed, but Rocksmith doesn't
        /// score it, so it isn't one of the chart's notes (the streak of a full combo can't include it).</summary>
        public bool Scored = true;
    }

    /// <summary>Optional debug sink: (time, skill, cost, detail).</summary>
    public Action<double, Skill, double, string>? Trace { get; set; }

    public ArrangementResult Analyze(Arrangement arr)
    {
        double scale = arr.IsBass ? W.BassScaleMm : W.GuitarScaleMm;
        double X(int fret) => fret <= 0 ? 0 : scale * (1 - Math.Pow(2, -fret / 12.0));
        // Stretch between single notes played one after another (bass: R65, see Weights.BassLineStretchScaleMm).
        double lineScale = arr.IsBass ? W.BassLineStretchScaleMm : scale;
        // R76: guitar slides and hammer-ons/pull-offs cost more than bass ones (player results and Rocksmith's rating).
        double hammerPull = arr.IsBass ? W.BassHammerPull : W.HammerPull;
        double slideCost = arr.IsBass ? W.BassSlide : W.Slide;
        double XLine(int fret) => fret <= 0 ? 0 : lineScale * (1 - Math.Pow(2, -fret / 12.0));
        // Speed factor: 1 at the reference gap, grows for faster notes. Slow notes keep a minimum
        // cost (precision floor): playing cleanly still takes effort even without speed.
        double G(double dt) => W.PrecisionFloor + (1 - W.PrecisionFloor) *
            Math.Pow(W.ReferenceGap / Math.Max(dt, W.MinGap), W.SpeedExponent);
        // Picking: picks slower than the reference gap get cheaper faster (a steady stream you can down-pick
        // comfortably is easy); faster picks follow the normal curve.
        double GPick(double dt) => dt <= W.ReferenceGap ? G(dt)
            : W.PickFloor + (1 - W.PickFloor) * Math.Pow(W.ReferenceGap / dt, W.PickSlowExponent);

        var events = Prepare(arr);
        var costs = Enum.GetValues<Skill>().ToDictionary(s => s, _ => new List<(double T, double C)>());
        string detail = "";
        void Add(Skill s, double t, double c) { if (c > 1e-9) { costs[s].Add((t, c)); Trace?.Invoke(t, s, c, detail); } }

        // State
        double lastAttack = double.NegativeInfinity;
        List<int> lastAttackStrings = [];
        var recentAttacks = new Queue<string>(); // last few picked notes/chords
        var lastOnString = new Dictionary<int, Note>();
        double lastFrettedTime = double.NegativeInfinity, lastRelease = double.NegativeInfinity;
        bool lastSlid = false;
        bool prevWasInGlide = false;
        int shapeChain = 0; bool lastWasShapeMove = false; // R49: consecutive fast moves of one shape
        int beatIdx = 0;
        // Beat grid used for syncopation (official grids as is; a CDLC grid may be shifted to fit its notes, or skipped).
        var beats = BeatGrid(arr);
        int lastFhp = -1, lastFhpWidth = 4;
        Dictionary<int, (int S, int F)> hand = [];       // fingers currently held down
        Dictionary<int, (int S, int F)> lastShape = [];  // fingers used by the previous fretted event
        List<Fretted> lastFretted = [];
        var recent = new List<(double T, int Fhp, Fretted N)>();
        var recentFrets = new List<(double T, int Fret)>();
        int anchorIdx = 0, hsIdx = 0;
        int rollDir = 0;         // R75: direction of a rolled strum in progress (+1 up the strings, -1 down), 0 = none
        Anchor? handFor = null; // anchor the virtual hand below was started from
        int handFret = 0;       // virtual hand position (R67, external review #2): follows the notes when a chart's anchor is left behind
        var handledShapes = new HashSet<int>();
        string lastChordKey = "";
        var shapeCosts = new List<double>(); // raw cost of every newly formed chord shape
        var hurdleCosts = new List<double>(); // raw cost of every chord shape the hand has to form or move to
        var hurdleHard = new List<double>(); // the part of each hurdle shape that stays hard to form: muting risk, real barre, stretch
        var hurdleShapes = new List<string>(); // shape pattern of each hurdle entry (the same anywhere on the neck)

        foreach (var ev in events)
        {
            double t = ev.Time;

            // --- Current FHP and hand shape ---
            while (anchorIdx + 1 < arr.Anchors.Count && arr.Anchors[anchorIdx + 1].Time <= t + 1e-4) anchorIdx++;
            var anchor = arr.Anchors.Count > 0 && arr.Anchors[anchorIdx].Time <= t + 1e-4 ? arr.Anchors[anchorIdx] : null;
            anchor = HandPosition(anchor, ev, ref handFor, ref handFret);
            while (hsIdx < arr.HandShapes.Count && arr.HandShapes[hsIdx].End < t - 1e-4) hsIdx++;
            int shapeIndex = -1;
            for (int k = hsIdx; k < arr.HandShapes.Count && arr.HandShapes[k].Start <= t + 1e-4; k++)
                if (arr.HandShapes[k].End >= t - 1e-4) { shapeIndex = k; break; }
            var shapeTpl = shapeIndex >= 0 && arr.HandShapes[shapeIndex].ChordId is var cid && cid >= 0 && cid < arr.Templates.Count
                ? arr.Templates[cid] : null;

            // --- Fingering ---
            var fretted = new List<Fretted>();
            foreach (var n in ev.Notes)
            {
                if (n.Fret <= 0 || (n.Tech & (Tech.FretHandMute | Tech.Tap | Tech.RightHand)) != 0) continue; // taps: picking hand
                int finger = n.Finger;
                if (finger < 1 && shapeTpl != null && n.String is >= 0 and < 6 && shapeTpl.Frets[n.String] == n.Fret && shapeTpl.Fingers[n.String] >= 1)
                    finger = shapeTpl.Fingers[n.String];
                if (finger < 1)
                    finger = anchor != null ? Math.Clamp(n.Fret - anchor.Fret + 1, 1, 4) : 1;
                fretted.Add(new Fretted(n.String, n.Fret, Math.Min(finger, 4), n.Sustain));
            }
            if (ev.IsChord && fretted.Count > 0) FixChordFingers(fretted);
            if (Trace != null)
                detail = string.Join(" ", fretted.Select(f => $"{Strings.Name(f.String)}{f.Fret}f{f.Finger}")) + $" fhp={anchor?.Fret}";

            // Slides that continue a slide (R39/R40; unlinked glides & fretting/picking handling in 0.35).
            // Turning back (3 → 5 → 3) is harder than one slide: each one has to land again. Carrying on the
            // same way by a fret or two (a glide up the neck charted as 10 → 11 → 12 …, linked or unlinked
            // when the previous slide's target fret matches right at sustain end) is one long slide: the later
            // steps cost little, the fingers stay on the strings, and moving the hand is the slide itself.
            int reversedSlides = 0, glideSteps = 0, unlGlideSteps = 0;
            bool allContFromPrevGlide = prevWasInGlide && ev.Notes.Count > 0;
            foreach (var n in ev.Notes)
            {
                bool contOne = false;
                if (lastOnString.TryGetValue(n.String, out var p) && (p.Tech & Tech.Slide) != 0 && n.Time - (p.Time + p.Sustain) < 0.1)
                {
                    bool lnk = (p.Tech & Tech.LinkNext) != 0;
                    bool matchTarget = p.SlideTo == n.Fret && p.Fret != n.Fret;
                    if ((lnk || matchTarget) && Math.Abs(n.Fret - p.Fret) <= 2) contOne = true;
                    if ((n.Tech & Tech.Slide) != 0 && n.SlideTo >= 0)
                    {
                        int before = n.Fret - p.Fret, next = n.SlideTo - n.Fret;
                        if (lnk)
                        {
                            if (Math.Sign(before) != Math.Sign(next)) reversedSlides++;
                            else if (Math.Abs(before) <= 2 && Math.Abs(next) <= 2) glideSteps++;
                        }
                        else if (matchTarget && Math.Sign(before) == Math.Sign(next) && Math.Abs(before) <= 2 && Math.Abs(next) <= 2)
                        {
                            glideSteps++;
                            unlGlideSteps++;
                        }
                    }
                }
                if (!contOne) allContFromPrevGlide = false;
            }
            int sliding = ev.Notes.Count(n => (n.Tech & Tech.Slide) != 0);
            bool inGlide = sliding > 0 && glideSteps == sliding && sliding == ev.Notes.Count;
            bool unlInGlide = inGlide && unlGlideSteps == sliding;
            bool glideEnd = allContFromPrevGlide;
            bool gliding = inGlide || glideEnd || ev.Notes.Any(n => lastOnString.TryGetValue(n.String, out var p) && (p.Tech & Tech.Slide) != 0 &&
                                             (p.Tech & Tech.LinkNext) != 0 && Math.Abs(n.Fret - p.Fret) <= 2 &&
                                             n.Time - (p.Time + p.Sustain) < 0.1);

            // --- Picking hand ---
            // Picked, strummed or tapped notes are picking-hand actions; hammer-ons/pull-offs and
            // linked continuations are not.
            bool rolledNow = false;   // R75: this note continues a rolled strum
            var attackNotes = ev.Notes.Where(n => !IsContinuation(n, lastOnString) &&
                ((n.Tech & (Tech.Tap | Tech.RightHand)) != 0 || (n.Tech & (Tech.HammerOn | Tech.PullOff)) == 0)).ToList();
            if (attackNotes.Count > 0)
            {
                double dt = double.IsNegativeInfinity(lastAttack) ? 1.0 : t - lastAttack;
                var strings = attackNotes.Select(n => n.String).Distinct().ToList();
                // R75: a chord charted as single notes a few hundredths of a second apart (a rolled strum: one stroke
                // of the pick through the strings) is not a run of separate fast picks. Only inside a chord hand shape
                // and on its frets, neighbouring strings (or over one left out of the chord), one way: fast single-note
                // runs without a held shape (shred, Afterlife) stay picks.
                int step = strings.Count == 1 && lastAttackStrings.Count == 1 ? strings[0] - lastAttackStrings[0] : 0;
                bool inShape = shapeTpl != null && attackNotes.All(n => n.String is >= 0 and < 6 && shapeTpl.Frets[n.String] == n.Fret);
                if (W.RollGap > 0 && inShape && step != 0 && Math.Abs(step) <= 2 && dt > 1e-3 && dt < W.RollGap
                    && (rollDir == 0 || Math.Sign(step) == rollDir))
                {
                    rollDir = Math.Sign(step);
                    rolledNow = true;
                    Add(Skill.Picking, t, W.ChordStrumExtra * W.StrumFactor);
                    lastAttack = t;
                    lastAttackStrings = strings;
                    goto pickedDone;
                }
                rollDir = 0;
                // Unlinked fast glide (a continuous chromatic slide charted as rapid 1-fret steps without LinkNext):
                // even when strummed while sliding, cap picking at the tremolo rate instead of separate fast attacks.
                if ((unlInGlide || glideEnd) && W.TremoloPicksPerSecond > 0 && dt < 1.0 / W.TremoloPicksPerSecond)
                {
                    double tc = W.TremoloPickCost * G(1.0 / W.TremoloPicksPerSecond) * (strings.Count >= 2 ? W.StrumFactor : 1)
                        * (dt * W.TremoloPicksPerSecond);
                    Add(Skill.Picking, t, tc);
                    lastAttack = t;
                    lastAttackStrings = strings;
                    goto pickedDone;
                }
                double crossing = lastAttackStrings.Count == 0 ? 0
                    : strings.Min(s => lastAttackStrings.Min(p => Math.Abs(s - p)));
                // R68: skipping strings between two single picked notes (cross-picking, e.g. Amie) costs more than
                // a skip into or out of a strum, where the pick only has to land somewhere near the strings.
                double skipCost = strings.Count == 1 && lastAttackStrings.Count == 1 ? W.PickedSkipCost : W.StringSkipCost;
                double cross = (crossing >= 1 ? W.StringChangeCost : 0) + Math.Max(0, crossing - 1) * skipCost;
                double c = 1 + cross + (strings.Count - 1) * W.ChordStrumExtra;
                if (strings.Count >= 2) c *= W.StrumFactor;
                var attackKey = string.Join(",", attackNotes.OrderBy(n => n.String).Select(n => $"{n.String}:{n.Fret}"));
                // Part of a repeating pattern. Fast repeats (tremolo-like streams) keep more of their cost:
                // players really pick them, even if Rocksmith might accept fewer picks.
                double repeat = recentAttacks.Contains(attackKey) ? dt < W.FastRepeatGap ? W.FastRepeatFactor : W.RepeatFactor : 1;
                c *= repeat;
                // R68: finding another string doesn't get much easier when the notes are slow (sparse bass lines
                // moving across strings, e.g. Amie bass): the string change keeps at least CrossFloor of its cost.
                double gp = GPick(dt);
                double crossKept = cross * repeat * (strings.Count >= 2 ? W.StrumFactor : 1);
                Add(Skill.Picking, t, c * gp + crossKept * Math.Max(0, W.CrossFloor - gp));

                // Timing (R40): a note that comes in off the beat with nothing struck on the beat before it
                // (after a rest or a tie) has to be placed by feel. Off the plain "and" (16ths, triplets) more so.
                while (beatIdx + 1 < beats.Count && beats[beatIdx + 1] <= t + W.BeatTolerance) beatIdx++;
                if (beatIdx + 1 < beats.Count && beats[beatIdx] <= t + W.BeatTolerance)
                {
                    double b0 = beats[beatIdx], len = beats[beatIdx + 1] - b0;
                    bool onBeat = t - b0 < W.BeatTolerance;
                    if (!onBeat && lastAttack < b0 - W.BeatTolerance)
                    {
                        bool plainAnd = Math.Abs(t - (b0 + len / 2)) < W.BeatTolerance;
                        Add(Skill.Picking, t, W.SyncopationCost * (plainAnd ? 1 : W.FineSyncopationFactor));
                    }
                }
                lastAttack = t;
                lastAttackStrings = strings;
                recentAttacks.Enqueue(attackKey);
                if (recentAttacks.Count > 4) recentAttacks.Dequeue();
            }
            pickedDone:
            // Tremolo: Rocksmith scores it as one held note, so the extra picks only count for stamina.
            // One tremolo per event (a tremolo chord is strummed, not picked string by string).
            var trem = ev.Notes.Where(n => (n.Tech & Tech.Tremolo) != 0 && n.Sustain > 0).MaxBy(n => n.Sustain);
            if (trem != null)
            {
                double step = 1.0 / W.TremoloPicksPerSecond;
                double c = W.TremoloPickCost * G(step) * (ev.Notes.Count >= 2 ? W.StrumFactor : 1);
                // At most a minute: a damaged sustain (1e9 s) hung the scan (R66). Real tremolos last seconds.
                for (double tt = t + step; tt < t + Math.Min(trem.Sustain, 60); tt += step)
                    Add(Skill.Picking, tt, c);
            }
            // R76: bends held from the previous note on the same fret (re-picked, not bent again).
            var heldBends = W.HeldBend < 0 ? null : ev.Notes.Where(n => n.Bend > 0 && n.PreBend && lastOnString.TryGetValue(n.String, out var p)
                && p.Fret == n.Fret && p.Bend > 0 && p.EndsBent && n.Time - (p.Time + p.Sustain) < W.HeldBendGap).ToHashSet();
            foreach (var n in ev.Notes) lastOnString[n.String] = n;
            prevWasInGlide = inGlide;

            // --- Techniques ---
            double tech = 0;
            foreach (var n in ev.Notes)
            {
                var x = n.Tech;
                if (n.Bend > 0) tech += heldBends?.Contains(n) == true ? W.HeldBend : W.BendBase + W.BendPerHalfStep * n.Bend;
                if ((x & Tech.Vibrato) != 0) tech += W.Vibrato;
                if ((x & Tech.UnpitchedSlide) != 0) tech += W.UnpitchedSlide;
                if ((x & (Tech.HammerOn | Tech.PullOff)) != 0) tech += hammerPull;
                if ((x & (Tech.Tap | Tech.RightHand)) != 0) tech += W.Tap;
                if ((x & (Tech.Slap | Tech.Pop)) != 0) tech += W.SlapPop;
                if ((x & Tech.PinchHarmonic) != 0) tech += W.PinchHarmonic;
                else if ((x & Tech.Harmonic) != 0) tech += W.Harmonic;
                if ((x & Tech.Tremolo) != 0) tech += W.Tremolo;
                if ((x & Tech.PalmMute) != 0) tech += W.PalmMute;
                if (n.Fret > 17) tech += W.HighFretDetection;
                // Very low notes (drop/down tunings) register less reliably in Rocksmith.
                if (n.String >= 0 && n.String < 6 && (x & Tech.FretHandMute) == 0)
                {
                    int pitch = StringOffsets[n.String] + arr.Tuning[n.String] + n.Fret + arr.Capo; // semitones vs low E
                    if (pitch < 0) tech += W.LowPitchDetection * Math.Min(1, -pitch / 6.0);
                }
            }
            if (sliding > 0)
            {
                double slide = slideCost + (sliding - 1) * W.SlideExtraString;
                if (glideSteps == sliding) slide *= W.SlideGlideFactor; // every sliding string is mid-glide
                tech += slide + reversedSlides * W.ChainedSlide;
            }
            Add(Skill.Technique, t, tech);

            // --- Fretting hand ---
            if (fretted.Count > 0 && rolledNow)
            {
                // R75: a rolled strum is one chord shape put down once (at its first note): its later notes add their
                // fingers to that shape, at no extra cost.
                lastFretted = [.. lastFretted, .. fretted];
                foreach (var f in fretted) lastShape[f.Finger] = (f.String, f.Fret);
                lastRelease = Math.Max(lastRelease, t + fretted.Max(f => f.Sustain));
            }
            else if (fretted.Count > 0)
            {
                double dtF = double.IsNegativeInfinity(lastFrettedTime) ? 1.0 : t - lastFrettedTime;
                double g = G(dtF);
                int fhp = anchor?.Fret ?? fretted.Min(f => f.Fret);
                int fhpWidth = anchor?.Width ?? 4;

                // Finger placements: how many fingers have to go somewhere new. Fingers that are already
                // down cost nothing (e.g. the index held on the lower note of a trill or pull-off).
                var newHand = new Dictionary<int, (int S, int F)>();
                foreach (var f in fretted) newHand[f.Finger] = (f.String, f.Fret);
                // Same shape family moved along the neck or across strings (e.g. power chords, 2- or 3-string,
                // Red- or Yellow-root): the fingers keep their shape, only the hand moves.
                bool slidShape = SameShapeFamily(fretted, lastFretted);
                bool glideFret = inGlide || glideEnd; // mid-glide (or its immediate landing): fingers stay on the strings
                bool handMoved = lastFhp >= 0 && fhp != lastFhp && !slidShape;
                // R49: one move of a held shape (8x E5 -> 8x B5) is easy; moving it again and again on every
                // step (E5 D5 A5 G5 at eighths) is not. From the second consecutive fast move on, the
                // held-shape discounts fade out. Gliding continuously along the strings is not a hopped chord chain.
                if (glideFret) { shapeChain = 0; lastWasShapeMove = false; }
                else
                {
                    shapeChain = slidShape && lastWasShapeMove && dtF <= W.ShapeChainMaxGap ? shapeChain + 1 : 0;
                    lastWasShapeMove = slidShape;
                }
                double chainLift = W.ShapeChainShare * Math.Min(1, shapeChain / W.ShapeChainFull);
                double keptFactor = W.ShapeKeptFactor + (1 - W.ShapeKeptFactor) * chainLift;
                double shapeShiftFactor = W.ShapeShiftFactor + (1 - W.ShapeShiftFactor) * chainLift;
                if (handMoved) hand.Clear(); // the hand moved: fingers re-placed
                double placements = 0;
                if (!glideFret)
                {
                    foreach (var (finger, pos) in newHand)
                    {
                        double fc = W.FingerPlacementCost[Math.Clamp(finger, 0, 4)] * PositionFactor(pos.F, scale, fhp, fhpWidth);
                        if (slidShape) placements += fc * keptFactor;
                        else if (!hand.TryGetValue(finger, out var old) || old != pos) placements += fc;
                    }
                    // Placing the fingers is part of a hand shift, which Shifting already counts.
                    Add(Skill.Fretting, t, placements * g * (handMoved ? W.ShiftPlacementFactor : 1));
                }

                // Update the held fingers: a note on a string lifts fingers above it on that string, and a
                // finger can only be in one place.
                foreach (var (finger, pos) in newHand)
                {
                    foreach (var k in hand.Where(h => h.Value.S == pos.S && h.Value.F > pos.F && h.Key != finger).Select(h => h.Key).ToList())
                        hand.Remove(k);
                    hand[finger] = pos;
                }

                // Stretch: this event plus recent notes held in the same FHP
                recent.RemoveAll(r => t - r.T > W.StretchWindow || r.Fhp != fhp);
                var window = new Dictionary<int, Fretted>();
                foreach (var r in recent) window[r.N.Finger] = r.N;
                foreach (var f in fretted) window[f.Finger] = f;
                double stretch = StretchCost(window.Values.ToList(), XLine);   // only used for single notes below
                string shapeKey = ShapeKey(ev.Notes);
                if (ev.IsChord || fretted.Count > 1)
                {
                    double shapeCost = Math.Pow((ChordShapeCost(fretted, X) + MuteRisk(ev.Notes, fretted)) *
                                       fretted.Average(f => PositionFactor(f.Fret, scale, fhp, fhpWidth)), W.ChordCostExponent);
                    double changed = newHand.Count == 0 ? 0 : Math.Min(1, placements / newHand.Count);
                    double factor = W.ChordRepeatFactor + (1 - W.ChordRepeatFactor) * changed;
                    if (shapeKey == lastChordKey || glideFret)
                    {
                        // Holding the same shape: the effort depends on how long it's held, not on how many
                        // times it's re-strummed (ChordRepeatFactor = cost per 0.25 s of holding).
                        factor = Math.Min(factor, W.ChordRepeatFactor * Math.Min(dtF, 1.0) / 0.25);
                    }
                    if (changed >= 0.5 && shapeKey != lastChordKey) shapeCosts.Add(shapeCost);
                    if (shapeKey != lastChordKey && !glideFret)
                    {
                        hurdleCosts.Add((ChordShapeCost(fretted, X) + MuteRisk(ev.Notes, fretted)) * fretted.Average(f => PositionFactor(f.Fret, scale, fhp, fhpWidth)));
                        hurdleHard.Add(HardShapeCost(ev.Notes, fretted, X) * fretted.Average(f => PositionFactor(f.Fret, scale, fhp, fhpWidth)));
                        hurdleShapes.Add(PatternKey(fretted));
                    }
                    // Forming a new chord: like a shift, the time that counts is from letting go of the previous
                    // note (part of the gap at least) to the chord, plus the hit-window slack.
                    double gForm = g;
                    if (shapeKey != lastChordKey && W.ChordFormTiming && !double.IsNegativeInfinity(lastFrettedTime))
                        gForm = G(Math.Max(t - lastRelease, W.ShiftGapShare * dtF) + W.ShiftTimingSlack);
                    Add(Skill.Chords, t, shapeCost * factor * (1 - W.ChordSpeedBlend + W.ChordSpeedBlend * gForm));
                    if (shapeIndex >= 0) handledShapes.Add(shapeIndex);
                    lastChordKey = shapeKey;
                }
                else if (!glideFret)
                {
                    Add(Skill.Fretting, t, stretch * (0.5 + 0.5 * g));
                }

                // Arpeggio / held hand shape: evaluate the full shape once
                if (shapeTpl != null && handledShapes.Add(shapeIndex))
                {
                    var tplFretted = new List<Fretted>();
                    var tplNotes = new List<Note>();
                    for (int s = 0; s < 6; s++)
                    {
                        if (shapeTpl.Frets[s] < 0) continue;
                        tplNotes.Add(new Note { String = s, Fret = shapeTpl.Frets[s] });
                        if (shapeTpl.Frets[s] > 0)
                            tplFretted.Add(new Fretted(s, shapeTpl.Frets[s], shapeTpl.Fingers[s] >= 1 ? shapeTpl.Fingers[s] : 1, 0));
                    }
                    string tplKey = ShapeKey(tplNotes);
                    if (tplFretted.Count > 1 && tplKey != lastChordKey) // already holding this shape: nothing new
                    {
                        FixChordFingers(tplFretted);
                        // Only the part of the shape that differs from the previous one has to be formed.
                        var prev = lastChordKey.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                        var cur = tplKey.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                        double changed = prev.Count == 0 ? 1 : Math.Min(1, (double)cur.Except(prev).Count() / Math.Max(1, cur.Count));
                        // Mostly the same shape (e.g. alternating bass note): a finger move, already counted
                        // in Fretting, not a new chord.
                        double factor = changed < 0.5 ? 0 : W.ChordRepeatFactor + (1 - W.ChordRepeatFactor) * changed;
                        double tplCost = Math.Pow((ChordShapeCost(tplFretted, X) + MuteRisk(tplNotes, tplFretted)) *
                                         tplFretted.Average(f => PositionFactor(f.Fret, scale, fhp, fhpWidth)), W.ChordCostExponent);
                        Add(Skill.Chords, t, tplCost * factor);
                        if (factor > 0) shapeCosts.Add(tplCost);
                        if (factor > 0)
                        {
                            hurdleCosts.Add((ChordShapeCost(tplFretted, X) + MuteRisk(tplNotes, tplFretted)) *
                                            tplFretted.Average(f => PositionFactor(f.Fret, scale, fhp, fhpWidth)));
                            hurdleHard.Add(HardShapeCost(tplNotes, tplFretted, X) * tplFretted.Average(f => PositionFactor(f.Fret, scale, fhp, fhpWidth)));
                            hurdleShapes.Add(PatternKey(tplFretted));
                        }
                    }
                    lastChordKey = tplKey;
                }

                // Shifting
                if (lastFhp >= 0 && fhp != lastFhp)
                {
                    bool fitsOld = fretted.All(f => f.Fret >= lastFhp && f.Fret <= lastFhp + lastFhpWidth - 1);
                    // Charts sometimes set a new FHP for nearly every note. If the recent notes all fit in one
                    // hand span, the player stretches instead of shifting.
                    var spanFrets = recentFrets.Where(r => t - r.T <= W.StretchWindow).Select(r => r.Fret)
                        .Concat(fretted.Select(f => f.Fret)).ToList();
                    bool withinReach = spanFrets.Max() - spanFrets.Min() <= W.ReachSpanFrets;
                    // A new hand position within reach of the recent notes is mostly a stretch, but the hand still
                    // moves and has to land in time (R39: frequent small FHP changes throw off the rhythm).
                    double reachFactor = withinReach ? W.ShiftWithinReachFactor + (1 - W.ShiftWithinReachFactor) * chainLift * W.ShapeChainReachShare : 1;
                    if (!fitsOld && reachFactor > 0)
                    {
                        double d = Math.Abs(X(fhp) - X(lastFhp));
                        // Players let go a little before a sustained note ends, so at least part of the gap counts.
                        double gap = t - lastFrettedTime;
                        double avail = lastSlid ? gap : Math.Max(t - lastRelease, W.ShiftGapShare * gap);
                        avail = Math.Max(avail, W.MinGap) + W.ShiftTimingSlack;
                        double timeFactor = Math.Clamp(Math.Pow(W.ShiftReferenceTime / avail, W.ShiftTimeExponent),
                                                       W.ShiftMinTimeFactor, W.ShiftMaxTimeFactor);
                        double c = Math.Pow(d / W.ShiftUnitMm, W.ShiftDistanceExponent) * timeFactor;
                        if (lastSlid) c *= gliding ? 0 : W.ShiftBySlideFactor; // in a glide the slide moves the hand
                        // From a single note to a single note on the same string: no new string to aim for (R40:
                        // Seven Nation Army's riff, all on one string).
                        if (fretted.Count == 1 && lastFretted.Count == 1 && fretted[0].String == lastFretted[0].String)
                            c *= W.SameStringShiftFactor;
                        if (slidShape) c *= shapeShiftFactor; // same shape moved, e.g. a power chord
                        Add(Skill.Shifting, t, c * reachFactor);
                    }
                }

                if (slidShape && chainLift > 0 && fretted.Min(f => f.String) != lastFretted.Min(f => f.String) &&
                    (lastFhp < 0 || fhp == lastFhp || fretted.All(f => f.Fret >= lastFhp && f.Fret <= lastFhp + lastFhpWidth - 1)))
                {
                    // Same hand position, other strings: no shift, but the hand has to land on a new string set.
                    double gap = t - lastFrettedTime;
                    double avail = Math.Max(Math.Max(t - lastRelease, W.ShiftGapShare * gap), W.MinGap) + W.ShiftTimingSlack;
                    double timeFactor = Math.Clamp(Math.Pow(W.ShiftReferenceTime / avail, W.ShiftTimeExponent), W.ShiftMinTimeFactor, W.ShiftMaxTimeFactor);
                    Add(Skill.Shifting, t, W.StringSetHopCost * chainLift * timeFactor);
                }
                foreach (var f in fretted) recent.Add((t, fhp, f));
                recentFrets.RemoveAll(r => t - r.T > W.StretchWindow);
                foreach (var f in fretted) recentFrets.Add((t, f.Fret));
                lastShape = newHand;
                lastFretted = fretted;
                lastFrettedTime = t;
                lastRelease = t + fretted.Max(f => f.Sustain);
                lastSlid = ev.Notes.Any(n => n.Fret > 0 && (n.SlideTo >= 0 || n.SlideUnpitchTo >= 0));
                lastFhp = fhp;
                lastFhpWidth = Math.Max(4, fhpWidth);
            }
        }

        return Aggregate(arr, events, costs, shapeCosts, hurdleCosts, hurdleHard, hurdleShapes);
    }

    // ------------------------------------------------------------------------------

    private static List<Prepared> Prepare(Arrangement arr)
    {
        var list = new List<Prepared>();
        foreach (var e in arr.Events)
        {
            if (!double.IsFinite(e.Time)) continue;   // a damaged time would make the whole result NaN (R66)
            // Ignored notes aren't scored, but a slide still has to be played: official charts often ignore the start
            // of a linked slide (5 → 7), which made the whole slide free (R39: The Calling – Wherever You Will Go).
            var notes = e.Notes.Where(n => !(e.Ignore || n.Ignore) || (n.Tech & (Tech.Slide | Tech.LinkNext)) != 0).ToList();
            if (notes.Count == 0) continue;
            bool scored = notes.Any(n => !(e.Ignore || n.Ignore));
            if (list.Count > 0 && Math.Abs(list[^1].Time - e.Time) < 0.002)
            {
                // Separate notes authored at the same moment: treat them as one double stop / chord.
                var p = list[^1];
                p.Notes.AddRange(notes.Where(n => p.Notes.All(o => o.String != n.String)));
                p.IsChord = true;
                p.Scored |= scored;
                continue;
            }
            list.Add(new Prepared { Time = e.Time, Notes = notes, IsChord = e.IsChord, ChordId = e.ChordId, ChordTech = e.Tech, Scored = scored });
        }
        return list;
    }

    /// <summary>Whether the chart's beat grid matches its notes: some charts have a placeholder grid (a fixed 60 BPM)
    /// or one that drifts, and then every note looks syncopated (R40). True when at most a small share of the notes
    /// falls off the usual subdivisions (beat, half, quarters, thirds).</summary>
    /// <summary>Beat times to judge syncopation against. Official charts: the grid as charted. CDLC: the grid as charted
    /// if its notes fit it, else the same grid shifted by up to <see cref="Weights.MaxGridShift"/> (a beat map that is a little
    /// off as a whole); if no shift fits, no grid (some CDLC use a placeholder grid that has nothing to do with the song).</summary>
    private List<double> BeatGrid(Arrangement arr)
    {
        var (shift, _, _, used) = GridInfo(arr);
        if (!used) return [];
        var times = arr.Beats.Select(b => b.Time).ToList();
        return shift == 0 ? times : times.Select(x => x + shift).ToList();
    }

    /// <summary>How the beat grid is used: the shift applied, the share of notes off the (shifted) grid, the share on beats
    /// and "and"s, and whether it is used. The shift stays under an eighth of a beat, so it can't slide the grid onto another
    /// subdivision; a CDLC grid that only fits with most notes on 16th offbeats or triplets is not believed, and neither is
    /// the editor's untouched 60 BPM placeholder.</summary>
    public (double Shift, double OffShare, double EighthShare, bool Used) GridInfo(Arrangement arr)
    {
        var times = arr.Beats.Select(b => b.Time).ToList();
        if (times.Count < 8 || arr.Events.Count < 20) return (0, 1, 0, arr.Official && times.Count >= 2);
        var (best, eighths) = GridStats(arr, times, 0);
        double bestShift = 0;
        if (arr.Official) return (0, best, eighths, true);
        // An untouched 60 BPM grid is the editor's placeholder, not the song's tempo.
        if (times.Zip(times.Skip(1), (x, y) => y - x).All(d => Math.Abs(d - 1) < 0.002)) return (0, best, eighths, false);
        if (best > W.MaxOffGridShare)
        {
            var lens = times.Zip(times.Skip(1), (x, y) => y - x).Order().ToList();
            double maxShift = Math.Min(W.MaxGridShift, lens[lens.Count / 2] / 8);
            // Smallest shifts first; a bigger shift has to fit clearly better to win.
            for (double sh = W.GridShiftStep; sh <= maxShift + 1e-9; sh += W.GridShiftStep)
                foreach (double s in new[] { sh, -sh })
                {
                    var (off, e8) = GridStats(arr, times, s);
                    if (off < best - 0.02) (best, eighths, bestShift) = (off, e8, s);
                }
        }
        return (bestShift, best, eighths, best <= W.MaxOffGridShare && eighths >= W.MinEighthShare);
    }

    private static readonly double[] Subdivisions = [0, 1 / 6.0, 0.25, 1 / 3.0, 0.5, 2 / 3.0, 0.75, 5 / 6.0, 1]; // 8ths, 16ths, triplets, swung 16ths
    private static readonly double[] Eighths = [0, 0.5, 1];

    /// <summary>For the grid shifted by <paramref name="shift"/>: share of notes on none of the usual subdivisions
    /// (8ths, 16ths, triplets, swung 16ths), and share on a beat or an "and".</summary>
    private (double Off, double Eighths) GridStats(Arrangement arr, List<double> beats, double shift)
    {
        int bi = 0, counted = 0, off = 0, eighths = 0;
        foreach (var e in arr.Events)
        {
            double t = e.Time - shift;
            while (bi + 1 < beats.Count && beats[bi + 1] <= t + W.BeatTolerance) bi++;
            if (bi + 1 >= beats.Count || beats[bi] > t + W.BeatTolerance) continue;
            double b0 = beats[bi], len = beats[bi + 1] - b0;
            counted++;
            double tol = Math.Min(W.GridFitMaxMiss, len * W.GridFitTolerance); // fast tempos: subdivisions sit close together
            if (!Subdivisions.Any(x => Math.Abs(t - (b0 + x * len)) < tol)) off++;
            else if (Eighths.Any(x => Math.Abs(t - (b0 + x * len)) < tol)) eighths++;
        }
        return counted == 0 ? (1, 0) : (off / (double)counted, eighths / (double)counted);
    }

    private static bool IsContinuation(Note n, Dictionary<int, Note> lastOnString) =>
        lastOnString.TryGetValue(n.String, out var prev) && (prev.Tech & Tech.LinkNext) != 0 &&
        n.Time - (prev.Time + prev.Sustain) < 0.1;

    private static string ShapeKey(IEnumerable<Note> notes) =>
        string.Join(",", notes.Where(n => (n.Tech & Tech.FretHandMute) == 0).OrderBy(n => n.String).Select(n => $"{n.String}:{n.Fret}"));

    /// <summary>Fretted pattern relative to the lowest fretted string: the same for a shape anywhere on the neck.</summary>
    private static string PatternKey(List<Fretted> x)
    {
        var root = x.MinBy(n => n.String);
        return string.Join(",", x.Select(n => (n.String - root.String, n.Fret - root.Fret)).Distinct().Order().Select(p => $"{p.Item1}:{p.Item2}"));
    }

    /// <summary>Same shape, or one string more/less of it (2- and 3-string power chords).</summary>
    private static bool SamePattern(string a, string b)
    {
        if (a == b) return true;
        var (pa, pb) = (a.Split(',').ToHashSet(), b.Split(',').ToHashSet());
        return (pa.IsSubsetOf(pb) || pb.IsSubsetOf(pa)) && Math.Abs(pa.Count - pb.Count) <= 1;
    }

    /// <summary>True when one shape (relative string/fret pattern) contains the other and the position changed.</summary>
    private static bool SameShapeFamily(List<Fretted> a, List<Fretted> b)
    {
        if (a.Count < 2 || b.Count < 2) return false;
        static HashSet<(int, int)> Pattern(List<Fretted> x)
        {
            var root = x.MinBy(n => n.String);
            return x.Select(n => (n.String - root.String, n.Fret - root.Fret)).ToHashSet();
        }
        var (pa, pb) = (Pattern(a), Pattern(b));
        bool related = pa.IsSubsetOf(pb) || pb.IsSubsetOf(pa);
        var (ra, rb) = (a.MinBy(n => n.String), b.MinBy(n => n.String));
        return related && (ra.String != rb.String || ra.Fret != rb.Fret);
    }

    /// <summary>Templates sometimes lack fingers; make sure chord fingers follow fret order.</summary>
    private static void FixChordFingers(List<Fretted> notes)
    {
        if (notes.Select(n => n.Finger).Distinct().Count() > 1 || notes.Select(n => n.Fret).Distinct().Count() == 1) return;
        // All the same finger on different frets: assign by fret order.
        var frets = notes.Select(n => n.Fret).Distinct().Order().ToList();
        for (int i = 0; i < notes.Count; i++)
            notes[i] = notes[i] with { Finger = Math.Min(4, 1 + frets.IndexOf(notes[i].Fret)) };
    }

    private double StretchCost(List<Fretted> notes, Func<int, double> X)
    {
        double cost = 0;
        var byFinger = notes.Where(n => n.Finger >= 1).GroupBy(n => n.Finger)
            .ToDictionary(g => g.Key, g => g.Max(n => n.Fret)); // a barre finger counts at its fret
        foreach (var (fa, ra) in byFinger)
        foreach (var (fb, rb) in byFinger)
        {
            if (fb <= fa) continue;
            double dx = X(rb) - X(ra);
            if (dx >= 0)
            {
                double excess = dx - W.ComfortSpanMm[fa, fb];
                if (excess > 0) cost += Math.Pow(excess / W.StretchUnitMm, W.StretchExponent);
                if (fb == fa + 1 && dx > 0 && dx < W.MinFingerGapMm) cost += W.CrampCost;
            }
            else
            {
                cost += Math.Pow(-dx / W.CrossedFingerUnitMm, W.StretchExponent);
            }
        }
        // Past a certain reach a player shifts instead of stretching, so the cost levels off.
        return Math.Min(cost, W.StretchCap);
    }

    /// <summary>Width of a chord on the neck: all fingers go down at once, so a wide shape (a 4-fret octave)
    /// needs an immediate stretch. In mm, so the same shape is wider near the nut.</summary>
    private double ChordWidthCost(List<Fretted> notes, Func<int, double> X)
    {
        var frets = notes.Where(n => n.Fret > 0).Select(n => n.Fret).ToList();
        if (frets.Count < 2 || frets.Max() - frets.Min() < W.ChordWidthMinFrets) return 0; // 2-fret shapes (power chords) are free
        double excess = X(frets.Max()) - X(frets.Min()) - W.ChordFreeWidthMm;
        return excess <= 0 ? 0 : Math.Min(W.StretchCap, Math.Pow(excess / W.ChordWidthUnitMm, W.StretchExponent));
    }

    private double ChordShapeCost(List<Fretted> notes, Func<int, double> X)
    {
        double cost = Math.Max(StretchCost(notes, X), ChordWidthCost(notes, X));
        var fingers = notes.Select(n => n.Finger).Distinct().ToList();
        cost += Math.Max(0, fingers.Count - 1) * W.ChordFingerCost;
        foreach (var g in notes.GroupBy(n => n.Finger))
        {
            int strings = g.Count();
            if (strings >= 2 && g.Select(n => n.Fret).Distinct().Count() == 1)
                cost += W.BarreCost + (strings - 2) * W.BarreExtraStringCost;
        }
        foreach (var g in notes.GroupBy(n => n.Fret))
        {
            int distinctFingers = g.Select(n => n.Finger).Distinct().Count();
            if (distinctFingers > 2) cost += (distinctFingers - 2) * W.SameFretCrowdCost;
        }
        return cost;
    }

    /// <summary>The part of a chord shape that stays hard after a player knows it: accidental-muting risk, a
    /// real barre (one finger across 3+ strings, or an index barre with 2+ other fingers down) and stretch.
    /// Fingers held side by side on neighbouring strings (power chords, octaves) aren't included.</summary>
    private double HardShapeCost(List<Note> notes, List<Fretted> fretted, Func<int, double> X)
    {
        double cost = Math.Max(StretchCost(fretted, X), ChordWidthCost(fretted, X)) + MuteRisk(notes, fretted);
        int fingers = fretted.Select(n => n.Finger).Distinct().Count();
        foreach (var g in fretted.GroupBy(n => n.Finger))
        {
            int strings = g.Count();
            if (strings < 2 || g.Select(n => n.Fret).Distinct().Count() != 1) continue;
            if (strings >= 3 || (g.Key == 1 && fingers >= 3))
                cost += W.BarreCost + (strings - 2) * W.BarreExtraStringCost;
        }
        return cost;
    }

    /// <summary>
    /// Accidental-muting risk. A string that must ring at fret fs is touched by a finger fretting a thicker
    /// string at a fret closer to the bridge (ft &gt; fs): the adjacent thicker neighbour's pad leans on it,
    /// fingers further away have to arch over it. Barre fingers and intentionally unplayed strings don't count.
    /// </summary>
    private double MuteRisk(List<Note> notes, List<Fretted> fretted)
    {
        var ringing = notes.Where(n => (n.Tech & Tech.FretHandMute) == 0).ToList();
        if (ringing.Count < 2) return 0;
        var fingerOf = new Dictionary<int, int>();
        foreach (var f in fretted) fingerOf[f.String] = f.Finger;   // a damaged chord may name a string twice
        double risk = 0;
        foreach (var r in ringing)
        {
            int ringFinger = fingerOf.GetValueOrDefault(r.String, -1);
            double noteRisk = 0;
            foreach (var f in fretted)
            {
                if (f.String >= r.String) continue;               // only thicker strings
                if (ringFinger >= 1 && f.Finger == ringFinger) continue; // barre: intended contact
                bool adjacent = f.String == r.String - 1;
                if (f.Fret > r.Fret) noteRisk += adjacent ? W.MuteRiskAdjacent : W.MuteRiskArch;
                else if (f.Fret == r.Fret && adjacent) noteRisk += W.MuteRiskSameFret;
            }
            if ((r.Tech & Tech.PalmMute) != 0) noteRisk *= W.PalmMutedRiskFactor;
            risk += noteRisk;
        }
        return risk * W.MuteRiskScale * (1 + W.MuteRiskPerExtraString * (ringing.Count - 2));
    }

    /// <summary>1.0 in the comfortable middle of the neck, higher towards the nut and the top frets.
    /// The high-fret part (cramped frets, reaching over the body) follows the hand position: with the hand at
    /// FHP 12, notes up to fret 15 are played from there and cost like fret 12 (user, R17).</summary>
    // R67 (external review #2): a CDLC anchor left behind (e.g. at fret 1 while the notes are at 12-15) would make every note a
    // pinky note with no stretch and no shift. When an event's notes are clearly out of the anchor's reach (more than
    // StaleAnchorSlack frets), the hand moves as little as needed to reach them and stays there until the next anchor.
    // Well-authored charts never get that far out, so they are analysed exactly as before.
    private Anchor? HandPosition(Anchor? anchor, Prepared ev, ref Anchor? handFor, ref int handFret)
    {
        if (anchor == null || W.StaleAnchorSlack < 0) return anchor;
        if (!ReferenceEquals(anchor, handFor)) { handFor = anchor; handFret = anchor.Fret; }
        int lo = int.MaxValue, hi = int.MinValue;
        foreach (var n in ev.Notes)
            if (n.Fret > 0 && (n.Tech & (Tech.FretHandMute | Tech.Tap | Tech.RightHand)) == 0)
            { lo = Math.Min(lo, n.Fret); hi = Math.Max(hi, n.Fret); }
        if (lo == int.MaxValue) return handFret == anchor.Fret ? anchor : new Anchor { Time = anchor.Time, EndTime = anchor.EndTime, Fret = handFret, Width = anchor.Width };
        int w = Math.Max(4, anchor.Width);
        if (hi > handFret + w - 1 + W.StaleAnchorSlack) handFret = Math.Max(lo, hi - (w - 1));
        else if (lo < handFret - W.StaleAnchorSlack) handFret = lo;
        return handFret == anchor.Fret ? anchor : new Anchor { Time = anchor.Time, EndTime = anchor.EndTime, Fret = handFret, Width = anchor.Width };
    }

    private double PositionFactor(int fret, double scaleMm, int fhp = 0, int fhpWidth = 4)
    {
        if (fret <= 0) return 1;
        double f = 1;
        if (fret < W.LowFretEnd) f += W.LowFretDiscomfort * (W.LowFretEnd - fret) / (W.LowFretEnd - 1.0);
        int hand = W.HighFretByFhp && fhp > 0 && fret >= fhp && fret <= fhp + Math.Max(4, fhpWidth) - 1 ? fhp : fret;
        double width = scaleMm * (Math.Pow(2, -(hand - 1) / 12.0) - Math.Pow(2, -hand / 12.0));
        if (width < W.CrampWidthMm)
            f += W.CrampDiscomfort * Math.Min(1, (W.CrampWidthMm - width) / (W.CrampWidthMm - W.CrampFullWidthMm));
        if (hand > W.BodyReachStart) f += W.BodyReachDiscomfort * (hand - W.BodyReachStart) / 7.0;
        return f;
    }

    private double SkillScale(Skill s) => s switch
    {
        Skill.Picking => W.PickingScale,
        Skill.Fretting => W.FrettingScale,
        Skill.Shifting => W.ShiftingScale,
        Skill.Chords => W.ChordsScale,
        _ => W.TechniqueScale,
    };

    private ArrangementResult Aggregate(Arrangement arr, List<Prepared> events, Dictionary<Skill, List<(double T, double C)>> costs,
        List<double> shapeCosts, List<double> hurdleCosts, List<double> hurdleHard, List<string> hurdleShapes)
    {
        var skills = Enum.GetValues<Skill>();
        double start = events.Count > 0 ? events[0].Time : 0;
        double end = Math.Max(events.Count > 0 ? events[^1].Time + 0.001 : 0, start);
        // A damaged time far out (hours) would allocate millions of chunks: no real chart is longer than an hour or so.
        if (end - start > 6 * 3600) throw new InvalidDataException("Damaged chart (notes spread over more than six hours).");
        int chunks = Math.Max(1, (int)Math.Ceiling((end - start) / W.ChunkLength));
        var peaks = skills.ToDictionary(s => s, _ => new double[chunks]);

        foreach (var s in skills)
        {
            var list = costs[s].OrderBy(x => x.T).ToList();
            double strain = 0, lastT = start;
            int i = 0;
            for (int c = 0; c < chunks; c++)
            {
                double cs = start + c * W.ChunkLength, ce = cs + W.ChunkLength;
                double peak = strain * Math.Exp(-(cs - lastT) / W.StrainTau);
                while (i < list.Count && list[i].T < ce)
                {
                    strain = strain * Math.Exp(-(list[i].T - lastT) / W.StrainTau) + list[i].C / W.StrainTau;
                    lastT = list[i].T;
                    peak = Math.Max(peak, strain);
                    i++;
                }
                peaks[s][c] = peak * SkillScale(s);
            }
        }

        var active = new bool[chunks];
        foreach (var e in events) active[Math.Min(chunks - 1, (int)((e.Time - start) / W.ChunkLength))] = true;
        int activeCount = Math.Max(1, active.Count(a => a));

        double p = W.SkillCombineExponent;
        var total = new double[chunks];
        for (int c = 0; c < chunks; c++)
            total[c] = Math.Pow(skills.Sum(s => Math.Pow(peaks[s][c], p)), 1 / p);

        double Summarize(double[] values, out double top, out double avg)
        {
            var sorted = values.OrderDescending().ToArray();
            double num = 0, den = 0, w = 1;
            for (int k = 0; k < sorted.Length; k++, w *= W.PeakDecay) { num += sorted[k] * w; den += w; }
            top = den > 0 ? num / den : 0;
            avg = values.Where((_, k) => active[k]).Sum() / activeCount;
            return W.PeakShare * top + (1 - W.PeakShare) * avg;
        }

        // Hardest-shapes floor: a chord you can't form is hard however slowly the song goes.
        double shapeFloor = 0;
        if (shapeCosts.Count >= W.ShapeFloorMinShapes)
        {
            var sorted = shapeCosts.Order().ToList();
            shapeFloor = sorted[(int)Math.Floor(W.ShapeFloorPercentile * (sorted.Count - 1))] * W.ShapeFloorWeight;
        }

        // Chord hurdle: bounded, independent of speed.
        double hurdle = 0;
        // Only shapes that stay hard to form count: a string that can be muted by accident, a real barre, a
        // stretch. Moving a plain power chord around isn't a hurdle.
        var realIdx = Enumerable.Range(0, hurdleCosts.Count).Where(i => hurdleHard[i] >= W.HurdleMinHardCost).ToList();
        // Plain shapes (power chords, octaves) are still a small first step for a beginner, but only when the
        // hand changes to a different shape: moving the same shape along the neck (Eb5 -> F5) adds nothing.
        int plainCount = 0;
        for (int i = 0; i < hurdleCosts.Count; i++)
            if (hurdleCosts[i] >= W.HurdleMinShapeCost && hurdleHard[i] < W.HurdleMinHardCost &&
                (i == 0 || !SamePattern(hurdleShapes[i], hurdleShapes[i - 1]))) plainCount++;
        double Changes(int n) => Math.Pow(Math.Min(1, n / W.HurdleMinChanges), 1.5);
        // Hard shapes give the full hurdle; changes between plain shapes fill a share of the base on top, up to the full base.
        double hardPart = 0, extra = 0;
        if (realIdx.Count > 0)
        {
            var sorted = realIdx.Select(i => hurdleCosts[i]).Order().ToList();
            double x = sorted[(int)Math.Floor(W.HurdlePercentile * (sorted.Count - 1))];
            hardPart = Changes(sorted.Count);
            extra = W.HurdleExtra * (1 - Math.Exp(-x / W.HurdleScale)) * hardPart;
        }
        hurdle = W.HurdleBase * Math.Min(1, hardPart + W.HurdlePlainShare * Changes(plainCount)) + extra;
        if (Environment.GetEnvironmentVariable("RSDIFF_DEBUG") == "1")
            Console.Error.WriteLine($"hurdle {arr.DisplayName}: n={hurdleCosts.Count} hard={realIdx.Count} plainChanges={plainCount} h={hurdle:0.00} p50={(hurdleCosts.Count > 0 ? hurdleCosts.Order().ElementAt(hurdleCosts.Count / 2) : 0):0.00}");

        var skillScores = skills.Select(s =>
        {
            double v = Summarize(peaks[s], out var top, out var avg);
            if (s == Skill.Chords) v = Math.Max(v, shapeFloor) + hurdle;
            return new SkillScore(s, v * W.OverallScale, top * W.OverallScale, avg * W.OverallScale);
        }).ToList();
        double difficulty = (Math.Max(Summarize(total, out _, out _), shapeFloor) + hurdle) * W.OverallScale;

        var graph = Enumerable.Range(0, chunks).Select(c => (start + c * W.ChunkLength, total[c] * W.OverallScale)).ToList();

        var phrases = new List<PhraseScore>();
        var sectionLabels = SectionNames.Labels(arr.Sections);
        for (int k = 0; k < arr.PhraseIterations.Count; k++)
        {
            var pi = arr.PhraseIterations[k];
            double best = 0;
            for (int c = 0; c < chunks; c++)
            {
                double cs = start + c * W.ChunkLength;
                if (cs + W.ChunkLength > pi.Time && cs < pi.EndTime) best = Math.Max(best, total[c]);
            }
            int si = arr.Sections.FindLastIndex(x => x.Time <= pi.Time + 0.01);
            phrases.Add(new PhraseScore(k, pi.Name, pi.Time, pi.EndTime, best * W.OverallScale,
                si >= 0 ? sectionLabels[si] : "", pi.MaxDifficulty));
        }

        var spots = Enumerable.Range(0, chunks).OrderByDescending(c => total[c]).Take(5)
            .Where(c => total[c] > 0)
            .Select(c =>
            {
                var dominant = skills.MaxBy(s => peaks[s][c]);
                double time = start + c * W.ChunkLength;
                return new HardSpot(time, dominant, total[c] * W.OverallScale, $"{FormatTime(time)} – mostly {dominant}");
            }).OrderBy(h => h.Time).ToList();

        int counted = events.Count(e => e.Scored);   // the chart's notes as Rocksmith counts them (full-combo streak)
        double exp = W.ExpBase * Math.Pow((difficulty + W.ExpDifficultyOffset) / (W.ExpReferenceDifficulty + W.ExpDifficultyOffset), W.ExpDifficultyExponent) *
                     Math.Pow(Math.Max(counted, 1) / W.ExpReferenceNotes, W.ExpLengthExponent);

        return new ArrangementResult
        {
            Arrangement = arr,
            Difficulty = difficulty,
            FcExp = exp,
            CountedNotes = counted,
            IgnoredEvents = arr.Events.Count(e => e.Ignore),
            Skills = skillScores,
            Phrases = phrases,
            HardSpots = spots,
            Graph = graph,
        };
    }

    public static string FormatTime(double seconds) =>
        $"{(int)(seconds / 60)}:{(int)(seconds % 60):00}";
}
