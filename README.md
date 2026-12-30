<h1>
  <img src="docs/logo.png" alt="" width="64" align="absmiddle">
  RS14Ranker
</h1>

**RS14Ranker** analyzes your Rocksmith 2014 song library (disc songs, official DLC, Rocksmith 1 imports, and CDLC), rates how hard every guitar and bass arrangement actually is to play, and turns your save-profile progress into EXP, levels, and daily history.

- **Read-only & offline:** RS14Ranker only *reads* your Rocksmith 2014 folder and save profile—it never modifies them and has no network access.
- **Portable Windows app:** Windows 10/11 (64-bit), single `.exe`, no installer. Built for the Steam version of Rocksmith 2014 Remastered.

![Main table view](docs/main.png)

---

## Getting Started

1. Download the latest `RS14Ranker.exe` from the [Releases page](https://github.com/alp7x/rs14ranker/releases/latest).
2. Put `RS14Ranker.exe` anywhere you like and double-click to run it.
   > **Note on Windows SmartScreen:** Because the `.exe` is not code-signed, Windows SmartScreen may show a warning on first launch. Click **More info → Run anyway**.
3. Click **Load my Rocksmith library**. RS14Ranker finds your Steam installation automatically and scans both `songs.psarc` (disc songs) and your `dlc` folder (including `.disabled` song archives).
   - If your game is outside Steam's default folders, RS14Ranker will ask you to point to your Rocksmith 2014 folder (the one containing `Rocksmith2014.exe`).
   - You can also drag and drop `.psarc`, `.disabled`, or loose arrangement `.xml` files—or entire folders—onto the window at any time.
4. Your Steam Rocksmith 2014 save profile (`*_PRFLDB`) is detected automatically. If you have multiple profiles or store your save elsewhere, open **Settings…** to switch profiles or pick a `*_PRFLDB` file manually.

Once loaded, RS14Ranker caches your analyzed library so future startups are instant and only new or modified song files are re-analyzed. While you play Rocksmith, RS14Ranker watches your profile file and updates your mastery, EXP, levels, and daily history automatically whenever the game saves.

---

## Features

### Library Table, Search & Filtering
- **Multi-word search:** Matches artist, title, album, path, CDLC author, tags, your custom text columns, and file name (all words must match). Press `Esc` or click `×` to clear.
- **Quick & advanced filters:** Filter by path (**Lead**, **Rhythm**, **Bass**), arrangement type (**Main**, **Alt. / Bonus**), source (**Disc**, **RS1**, **DLC**, **CDLC**), file state (**Present**, **Disabled**, **Deleted**), **Duplicates**, **100% bug**, and **Tags**, plus dual-thumb range sliders for **Difficulty**, **Mastery**, and **FC EXP**.
  - *Tip:* Right-click any filter button to solo it in its group (right-click again to show all). Right-click any slider to reset it. The Mastery slider has special edge stops at **0.01%** (hides unplayed charts) and **99.99%** (hides full combos).
- **Saved views (`Views ▾`):** Save your current search, filters, and sort order under a name and switch between them anytime.
- **Smart tuning names & sorting:** Displays tunings cleanly (`E♭ Drop D♭`, `Open G`, `B Standard (7-string)`, `E Standard: A445`, capo offsets) and sorts tunings by musical pitch and root note rather than alphabetically.
- **Status bar totals:** Shows how many rows match the current filter along with their deduplicated full combos, earned EXP, and EXP still to gain.

### Song Breakdown & Riff Repeater Hints

![Song detail panel](docs/details.png)

Select any row to open its full breakdown in the resizable right-hand panel:
- **Header & stats:** Album art decoded straight from the `.psarc`, play count (hover for exact last-played timestamp), song length, year, tuning, note count and last-played date, mastery, overall difficulty (with Rocksmith's own hidden `RS` rating for reference), and earned vs. full-combo EXP.
- **Path override:** Click the path badge if a chart should count under a different path (Lead, Rhythm, or Bass) for your levels and filters.
- **Five-skill breakdown:** Visual bars for **Picking**, **Fretting**, **Shifting**, **Chords**, and **Articulation** (Technique).
- **Phrases strip:** Mirrors Rocksmith's phrase bar (block width = phrase length, height = Dynamic Difficulty levels, color = relative phrase difficulty). Hover any block to see its section name, time range, difficulty, and DD level count.
- **Difficulty over time & hardest moments:** Strain graph across the entire song with dashed markers at the top 5 hardest moments, listed below with timestamps, section names, and dominant skill so you can jump straight to them in Riff Repeater.
- **Show in Explorer:** Click the file path at the bottom (or right-click a row) to highlight the `.psarc` in Windows Explorer.

### Progress Overview & Daily History

![Progress window](docs/progress.png)

Click **Progress…** (next to the level bars) for a live window with two tabs:
- **Overview:** All five level tracks (**Rocksmith**, **Guitar**, **Lead**, **Rhythm**, **Bass**), a per-path table (charts in library, played, full combos, FC rate, 100% bug count, average mastery, average FC difficulty, FC share of total library playing time, and hardest full combo), plus your top 15 hardest full combos overall.
- **History:** Summaries for **Today**, **Last 7 days**, **Last 30 days**, and everything **since your first recorded day**, plus expandable daily entries showing every improved chart, mastery jump, new full combos, EXP earned, and level-ups. Only real score improvements are logged (model updates or newly added folders of old plays won't clutter your log).

### Tags, Custom Columns & Spreadsheet Editing
- **Tags:** Edit comma-separated tags directly in the table, in the detail panel, or across multiple selected rows at once via right-click. Filtering by tags moves the matched tags to the front so sorting groups them cleanly.
- **Custom columns (`Columns…`):** Create your own **Tick ✓**, **Text**, or **List** (dropdown) columns, reorder columns by dragging headers, double-click header borders to auto-fit, or right-click headers to hide them.
- **Keyboard shortcuts:** `Ctrl+C` / `Ctrl+V` copies and pastes cells (including multi-row paste into Tags, Mastery, or custom columns), `Space` toggles tick columns on selected rows, `F2` / `Alt+Down` opens list dropdowns, `Delete` clears editable cells, and `Ctrl+Z` / `Ctrl+Y` (or `Ctrl+Shift+Z`) undoes and redoes changes.

### Excel (`.xlsx`) & CSV Export
In **Settings…**, export your currently filtered and sorted table (with your visible columns and order):
- **CSV:** UTF-8 (with BOM) plain table, formula-safe for Excel.
- **Excel (`.xlsx`):** Includes three sheets:
  1. **Library:** Formatted table with frozen header, auto-filter, conditional color scale on Difficulty, data bars on FC EXP, pitch-order tuning sorting, colored full-combo / 100%-bug masteries, and native Excel cell checkboxes for custom tick columns.
  2. **Progress:** Your levels, per-path stats, and hardest full combos.
  3. **Stats:** An interactive cross-table with dropdowns, built from classic formulas only (no macros, no dynamic arrays), so it works in any Excel version, LibreOffice and Google Sheets. Slice your library by path, arrangement, tuning, decade, difficulty band, mastery band, source, favorites, or your own columns, and choose what to count (charts, full combos, FC rate, EXP, total length, average difficulty …).

### Local Data & Automatic Backups
Everything RS14Ranker saves (analysis cache, tags, custom columns, typed masteries, settings and progress history) lives in `%LOCALAPPDATA%\RS14Ranker\`, with an automatic daily backup (the last 10 are kept). **Settings…** lets you make or restore a backup anytime.

---

## How Difficulty Is Rated

RS14Ranker evaluates every arrangement at full difficulty (the maximum Dynamic Difficulty level of each phrase). The model was tuned and checked against real player results and Rocksmith's own hidden difficulty rating across roughly **5,800 arrangements**.

### Physical Foundations
Before scoring individual skills, RS14Ranker looks at what the fretboard and tempo actually ask of your hands:
- **Real fret spacing:** Frets are wide near the nut and tight high up the neck, and a bass neck is much longer than a guitar neck, so stretches and shifts are judged by real physical distance along the fretboard rather than raw fret counts.
- **Speed and precision:** Faster notes always demand more, but slow notes never become free—playing an unhurried line cleanly still takes control, though steady slow picking eases up faster than fretting does.
- **Neck position comfort:** The middle of the neck is the most comfortable place to play; effort goes up near the nut (where frets are wide and your wrist bends more), far up the neck where frets get cramped for your fingertips, and past the neck joint where the guitar body gets in the way. High-fret cramping and body reach follow where your hand is anchored, not a single pinky reach from a lower position.

### The Five Skills

Every note and chord contributes effort across five skills:

#### Picking
- **Every picked note & speed:** Every picked, strummed, or tapped note works your picking hand harder the faster it comes, while hammer-ons, pull-offs, and notes tied directly into the next note don't need a pick stroke.
- **Strumming vs. single-string picking:** Strumming several strings adds a bit of effort for each extra string, yet still requires less pinpoint accuracy than picking a single string.
- **String crossings & skips:** Changing strings takes extra effort, and skipping over strings in between costs even more—cross-picking between single strings is much harder than jumping into or out of a strum, and changing strings still takes real accuracy even at slow tempos.
- **Repeating patterns vs. rapid repeats:** Re-picking the same string and fret inside a short repeating pattern is easier than constantly changing targets, though very fast repeats still demand picking stamina.
- **Rolled chords:** Sweeping quickly across neighbouring strings in one direction while holding a chord shape counts as one rolled strum rather than a burst of separate fast picks.
- **Tremolo stamina:** Sustained tremolo notes add ongoing picking effort for as long as you have to keep the pick moving, eased slightly on strummed tremolo chords.
- **Syncopation:** Notes that enter off the beat after a rest or a held note have to be placed by feel, with trickier off-beat rhythms costing more than a plain "and".

#### Fretting
- **Finger placements:** Moving a fretting finger to a new string or fret takes effort scaled by speed and neck comfort, with your ring and pinky fingers working a bit harder than your index and middle; a finger already sitting on the right fret (such as the held lower finger in a trill or pull-off) or gliding continuously along the string during a step-by-step slide is free. Open strings, fret-hand mutes, and right-hand taps don't count as fretted placements.
- **Moving a held shape & fast chains:** Sliding a held shape like a power chord to a new spot is much easier than rebuilding a chord from scratch—but several quick moves of the shape in a row lose that comfort, because the hand has no time to settle.
- **Overlap with hand shifts:** When your whole hand shifts to a new position on the neck, individual finger placement counts for less because Shifting already accounts for moving and landing your hand.
- **Single-note stretches, cramping & crossed fingers:** Single notes played close together in the same hand position are checked for wide stretches past each finger pair's comfortable reach, adjacent fingers squeezed too tightly together, and a higher finger reaching behind a lower one (leveling off where a player would naturally shift instead of stretching).

#### Shifting
- **Distance & time to land:** Moving your hand to a new position (when the next notes don't fit where your hand already is) is harder the farther you travel along the neck and the less time you have between releasing the previous note and landing the next, allowing for Rocksmith's hit window and letting go of sustains slightly early.
- **Small within-reach moves:** When the chart moves your hand position although the recent notes all fit in one hand span, the move still costs a little (small position changes disrupt your flow), and it counts fully again during rapid chains of moving shapes.
- **Shifting via slides & glides:** Sliding into a new position cuts the effort of landing the shift, and continuing a smooth step-by-step slide in the same direction makes the shift free because the slide itself carries your hand there.
- **Same-string single-note shifts:** Moving from one single note to another on the same string is easier than shifting while also aiming for a different string.
- **Held-shape moves & string-set hops:** Shifting a held shape like a power chord is easier on a single move, gets harder during rapid back-to-back chains, and still adds a hop cost when a fast chain jumps across to a different set of strings at the same fret.

#### Chords
- **Shape difficulty:** Every chord or double stop is judged by how wide it stretches your hand across the neck, how many fingers it uses, whether a finger has to barre across strings (and how many strings it covers), and whether too many fingers are crowded onto the same fret—all adjusted for where on the neck you play it.
- **Accidental-muting risk:** Any string that has to ring cleanly is harder when a finger on a thicker string frets closer to the bridge—especially on the adjacent thicker string whose finger pad can easily brush and mute it, and to a lesser extent when fingers arch over from further away or sit on the same adjacent fret. The risk grows as more strings ring together, eases on palm-muted chords, and ignores intentional barre contact.
- **Holding vs. changing chords:** Repeatedly strumming the same chord only adds a small grip-endurance cost based on how long you hold it, whereas switching to a new shape counts how many fingers actually have to move and how little time you have to land the change.
- **Arpeggios & held hand shapes:** When a chart holds a chord shape while you pick its notes one at a time, the full shape is rated once when your hand forms it—unless most of the shape stayed the same from the previous chord (such as an alternating bass note), which stays a simple finger move in Fretting.

#### Articulation
- **Bends & held bends:** Bending a string takes effort that grows with how far you have to push the pitch; picking a note that's already held bent from the note right before it on the same fret costs much less than bending up fresh.
- **Pitched slides, chord slides, reversals & glides:** Pitched slides are easy to miss cleanly (especially on guitar) and get harder with each extra string sliding together; immediately reversing direction into another slide adds extra difficulty, while gliding smoothly step-by-step in the same direction (whether linked or charted as consecutive matching slide steps) is heavily discounted as one continuous slide.
- **Unpitched slides:** Count for only a small amount, since they rarely need pinpoint landing.
- **Hammer-ons & pull-offs:** Add fretting-hand articulation effort (more on guitar than on bass), balancing out the saved pick stroke.
- **Tapping:** Adds articulation effort while counting as a picking-hand attack instead of a fretting-hand placement.
- **Harmonics & pinch harmonics:** Natural harmonics add a moderate cost; pinch harmonics count for much more.
- **Slap & pop (pluck):** Adds articulation effort on bass lines.
- **Tremolo:** Adds articulation effort alongside the sustained picking stamina in Picking.
- **Vibrato & palm mutes:** Add a small amount of effort—Rocksmith doesn't strictly grade them, but players still perform them.
- **Very high frets:** Notes played far up the neck add a small execution and note-detection cost.

### How It All Becomes One Rating
As the song plays, every note and chord feeds into a running "strain" for each skill: dense, demanding passages build strain up quickly, while easier parts and short breaks let it ease off. Across the song, the five skills combine so simultaneous demands compound, and the final rating weighs the hardest passages most heavily while still factoring in your sustained effort across all playing time. Songs with regular chord changes—or genuinely difficult chord shapes—also receive a speed-independent bump so chord-driven songs sit above simple single-note lines without pushing basic strummers into shred territory. Along the way, each Rocksmith phrase gets its own rating for the phrase bar, and the toughest spots are highlighted for Riff Repeater with their main skill.

### Special Cases Handled
- **Bass vs. guitar differences:** Bass uses a longer neck scale for shifts, chords, double stops, and high-fret cramping (so frets stay roomy much higher up the neck than on guitar), while single-note bass lines don't assume a wide guitar-style stretch because bassists pivot their hand along the neck. Pitched slides and hammer-ons/pull-offs also count for less on bass than on guitar.
- **Extended-range bass on a guitar path:** Because Rocksmith's bass path only supports standard basses, CDLC charters often place extra-string bass parts on Rhythm or Lead. On CDLC, RS14Ranker spots very low-tuned parts sitting well below another guitar track in the same song, reclassifies them as Bass (making them the main Bass if the song has no other), and names their tuning accordingly.
- **Rolled chords:** Single notes swept quickly across neighbouring strings in one direction inside a held chord shape are treated as one rolled strum and one chord grip rather than separate fast picks and finger placements.
- **Held bends:** A pre-bent note on the same fret right after a note that stayed bent counts as holding and re-picking the bend rather than bending up from scratch again.
- **Left-behind hand positions:** When a chart (usually CDLC) leaves its fret-hand position marker behind while the notes move elsewhere on the neck, a virtual hand moves just enough to follow the notes—preventing bogus pinky stretches and missing shifts while leaving well-authored charts untouched.
- **Ignored notes:** Notes Rocksmith marks as unscored are excluded from note counts and full-combo streaks. Most are skipped by the analyzer, except ignored notes that start or continue a slide or linked note—you still physically play them, so they still count toward difficulty without inflating the scored note count.
- **Unreliable CDLC beat grids:** Official charts use their beat map as-is for syncopation. For CDLC, RS14Ranker skips untouched placeholder beat maps, lines up slightly shifted beat maps with the notes when possible, and turns off syncopation scoring if the beat map still doesn't fit the song.

<details>
<summary>Technical details</summary>

#### Geometry, timing & comfort
- **Scale lengths:** Guitar `648 mm` (25.5"); bass `864 mm` (34") for chords, double stops, shifts, and fret-width cramping, with bass single-note line stretches measured at `648 mm` (to reflect 1–2–4 fingering and hand pivoting).
- **Speed curve & floors:** Reference gap `0.125 s` (16th notes at 120 BPM). Slow notes keep a `30%` precision floor for fretting and a `15%` floor for picking (with slower picks decaying faster).
- **Neck position comfort:** Low-fret discomfort across frets `1–3`; fingertip cramping starting around the `12th` fret on guitar (later on bass, driven by fret width in mm); body-reach discomfort past fret `15`. High-fret cramping and body reach follow the fret-hand position (FHP).

#### Per-skill thresholds & weights
- **Picking:** Multi-string strums discounted `×0.65`; string changes keep at least `50%` of their cost at slow tempos; repeating patterns check the last `4` attacks, while fast repeats faster than 16th notes at `160 BPM` retain more cost; rolled chords match single notes `< 0.05 s` apart on neighbouring strings (or skipping at most `1` unplayed string) inside a chord hand shape; tremolo injects `8 picks/s` (capped at `60 s`), and fast unlinked step-by-step glides (`> 8/s`) are capped at the tremolo rate. Hammer-ons, pull-offs, and `LinkNext` continuations incur no picking cost.
- **Fretting:** Finger placements are halved (`×0.5`) during a hand shift; consecutive held-shape moves within `0.3 s` fade out the held-shape discount; step-by-step glides (`1–2` frets in the same direction, linked or unlinked) keep fingers on the strings without fresh placements, chord-chain escalation, or new chord shapes; single-note stretch tracks a `0.35 s` window in the same FHP, penalizing spans beyond comfortable finger-pair mm widths, adjacent fingers closer than `14 mm`, and crossed fingers.
- **Shifting:** Available time uses at least `60%` of the note gap plus `0.1 s` hit-window slack; notes within a `5-fret` span trigger a discounted within-reach shift; shifting via a slide costs `×0.5` (`×0` during a `1–2` fret glide); same-string single-note shifts cost `×0.5`.
- **Chords:** Physical chord width applies to shapes spanning `3+` frets beyond a free width; crowding applies beyond `2` fingers on the same fret; palm-muted notes halve (`×0.5`) accidental-muting risk.
- **Articulation (`Technique` in code):** Held bends match pre-bent notes on the same fret within `0.5 s` of a note that ended bent; pitched slides cost `1.4` on guitar vs. `0.7` on bass; hammer-ons/pull-offs cost `0.6` on guitar vs. `0.35` on bass; reversed chained slides (`3 → 5 → 3`) add a penalty while `1–2` fret same-direction glides (`10 → 11 → 12`) are heavily discounted; notes above fret `17` add a high-fret detection cost.

#### Strain & aggregation
1. **Strain decay:** Per skill, event costs feed an exponentially decaying strain with `StrainTau = 1.5 s`.
2. **Chunks & skill scales:** The song is divided into `1-second` chunks taking each skill's peak strain scaled by `Picking 1.0`, `Fretting 0.6`, `Shifting 1.1`, `Chords 1.0`, `Technique 1.6`.
3. **Combining skills:** Per chunk, the five skill peaks combine via an L1.5 norm: `(Σ peak^1.5)^(1/1.5)`.
4. **Peak vs. average:** Each skill and the overall score blend `65%` peak strain (chunks sorted hardest-first, each weighted by `×0.9` per step) with `35%` average over active (note-containing) chunks.
5. **Hardest-shapes floor:** With at least `3` newly formed chord shapes, Chords (and overall before the hurdle) cannot fall below `60%` of the 90th-percentile chord shape cost.
6. **Chord hurdle:** Bounded, speed-independent bonus scaling up over the first `20` chord changes: base hurdle `1.4` for switching between distinct plain shapes, plus up to `+1.0` extra for hard shapes (real barres, stretches, or accidental-muting risk) based on the 75th-percentile hard shape. Sliding the same plain shape adds no hurdle.
7. **Phrases & hard spots:** Each phrase takes the highest overlapping chunk strain; the top `5` hardest chunks become Riff Repeater hard spots.

#### Special-case thresholds
- **5- and 6-string bass detection (CDLC):** Lowest string below `E1` with another guitar arrangement in the same song at least `9 semitones` higher.
- **Stale anchors:** Notes more than `2 frets` outside the anchor's box move a virtual hand until the next anchor.
- **Ignored notes:** Notes flagged `ignore` are excluded from `Notes` and full-combo streaks, except those flagged `Slide` or `LinkNext`.
- **CDLC beat grids:** Untouched `60 BPM` placeholders are skipped; slightly misaligned grids are tested with shifts up to `0.1 s` (under an eighth of a beat).
- **Cleanup & guards:** Separate single notes within `2 ms` merge into a chord/double stop; tremolo sustains cap at `60 s`; `NaN` timestamps are skipped and charts spanning `> 6 hours` are rejected.

</details>

---

## EXP and Levels

### Full-Combo (FC) EXP
Every arrangement has a full-combo EXP value based on its difficulty (`D`) and Rocksmith-scored note count (`notes`, excluding ignored notes):

```text
FC EXP = 1,000 × ((D + 1) / (4.65 + 1))^1.5 × (notes / 506)^0.5
```

- `4.65` and `506` describe a reference arrangement (a typical 3-minute official guitar song: difficulty 4.65, 506 notes), which is worth exactly **1,000 EXP** for a full combo. Harder or longer arrangements are worth more.
- The `+ 1` difficulty offset prevents very easy songs from giving next to nothing while keeping extreme songs from running away.
- Note count scales by the square root (`^0.5`), so longer or denser songs reward more EXP without eclipsing difficulty.

### Partial EXP (Non-FC Runs)
If you haven't full-combo'd a chart yet, your earned EXP scales with your peak mastery (`0` to `1`):

```text
EXP = FC EXP × mastery^k     where k = 15 / D (kept between 0.75 and 8)
```

- **Misses cost more on easy songs:** On easy charts `k` climbs up to `8` (a 95% run earns ~66% of FC EXP), whereas on very hard charts `k` drops toward `0.75` (a 95% run earns ~96% of FC EXP).
- A valid full combo always awards **100% of FC EXP**, even when Rocksmith stores `99.95%–99.99%` due to rounding.

### Full Combos & the 100% Bug
- A chart counts as a **Full Combo** (green in the table) when your peak mastery is at least **99.95%** *and* your best streak is greater than 0 and covers all scored notes (excluding ignored notes).
- **The 100% bug:** Some older broken CDLCs report **100% mastery even when you missed notes** (mastery ≥ 99.95% without a full-note streak). RS14Ranker flags these in red with a warning icon and awards **0 EXP** so broken charts don't inflate your levels.
- **Manual mastery entry:** Click the pencil icon (`✎`) under Mastery in the detail panel (or paste a percentage into the Mastery column) to record your real mastery for bugged charts or unrecorded scores. Typing `100` counts as a full combo; clearing it reverts to your profile's value.

### Deduplication, CDLC Updates & Deleted Files
- **Each chart counts once:** If you have duplicates or multiple versions of a CDLC, only the version that earned the most EXP counts toward your levels (other versions show greyed-out EXP).
- **Carry-over across updates:** RS14Ranker recognizes arrangements by their actual notes, not just their file or internal ID. When a CDLC updates and gets new IDs, any arrangement whose notes didn't change automatically keeps its profile score, tags, custom columns, and typed mastery.
- **Deleted charts:** If you remove a `.psarc` you already have progress on, RS14Ranker keeps the entry marked `Deleted` so you never lose your earned EXP (hidden by default; toggle **Deleted** under **Files** to view or right-click to remove permanently).

### Levels
RS14Ranker tracks five separate levels: **Lead**, **Rhythm**, **Bass**, **Guitar** (Lead + Rhythm), and **Rocksmith** (all three combined).

Reaching level `L` takes:

```text
EXP for Level L = Level100 × L × (L + 1) / (100 × 101)
```

Early levels come quickly and later levels grow steadily, with **no upper level cap** (the same curve continues past Level 100). Each path's **Level 100** milestone equals 1,000 full combos of that path's median 3-minute official arrangement:

| Track | Level 100 EXP |
|---|---:|
| **Lead** | 1,368,531 |
| **Rhythm** | 1,126,621 |
| **Bass** | 457,026 |
| **Guitar** *(Lead + Rhythm)* | 2,495,152 |
| **Rocksmith** *(all three)* | 2,952,178 |

---

## For Developers

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Solution Structure (`RS14Ranker.slnx`)
- `src/RsDiff.Core` — Read-only parsers for Rocksmith 2014 `.psarc`, `.sng`, arrangement `.xml`, album art `.dds`, and encrypted `*_PRFLDB` save profiles; the difficulty `Analyzer` & `Weights`; EXP/level/history tracking; backups; and `.xlsx`/`.csv` exporters (`ClosedXML`).
- `src/RsDiff.App` — Desktop UI built with Avalonia 12 and CommunityToolkit.Mvvm.
- `src/RsDiff.Cli` — Command-line tool for inspecting, rating, tracing, exporting, and extracting note-only archives.
- `tests/` — Standalone development tests and whole-library calibration/analysis tools (not included in `RS14Ranker.slnx`; see [`tests/README.md`](tests/README.md)).

### Build & Run
Run the desktop app:
```bash
dotnet run --project src/RsDiff.App
```

Publish a self-contained single-file Windows `.exe` into `publish/` (native `.pdb` symbols are stripped automatically):
```bash
dotnet publish src/RsDiff.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```
Add `-p:Small=true` for a trimmed build (~27 MB instead of ~53 MB).

### CLI Usage
```bash
# Rate one or more .psarc / .xml files (optional --set=WeightName=value overrides)
dotnet run --project src/RsDiff.Cli -- rate song_p.psarc
dotnet run --project src/RsDiff.Cli -- rate --set=Slide=1.2 song_p.psarc

# Show song/arrangement metadata, dump events, or trace top costs for one skill
dotnet run --project src/RsDiff.Cli -- info song_p.psarc
dotnet run --project src/RsDiff.Cli -- dump song_p.psarc Lead 40
dotnet run --project src/RsDiff.Cli -- trace song_p.psarc Lead Picking 15

# Export rated results to Excel or CSV
dotnet run --project src/RsDiff.Cli -- export results.xlsx song1_p.psarc song2_p.psarc

# Create compact notes-only copies (no audio/art) for offline analysis
dotnet run --project src/RsDiff.Cli -- notes "C:\Program Files (x86)\Steam\steamapps\common\Rocksmith2014" .\notes
```
Additional utility subcommands: `paths`, `sections`, and `canon`.

### Tests
Unit tests (`tests/CoreTests`, xUnit):
```bash
cd tests/CoreTests
dotnet test
```
See [`tests/README.md`](tests/README.md) for the headless UI test suite (`tests/Headless`, Linux/WSL) and the whole-library model analysis scripts (`tests/Analysis`).

---

## License

Copyright © 2026 Alparslan Şakçi.

RS14Ranker is **source-available** software licensed under the **PolyForm Noncommercial License 1.0.0** ([`LICENSE`](LICENSE)). This is **not** an OSI-approved "open source" license.

- **Free for personal and other noncommercial use** (including personal play, study, hobby projects, and noncommercial organizations as defined in the license).
- **Commercial use**—such as using the code or the difficulty model in a commercial product, a paid service, or a website or app funded by ads or subscriptions—requires a separate license from the author (Alparslan Şakçi).

---

## Credits & Disclaimer

- Rocksmith 2014 PSARC and SNG file format knowledge is based on [Rocksmith2014.NET](https://github.com/iminashi/Rocksmith2014.NET) by **iminashi** (MIT License).
- Save-profile encryption key and layout follow **rsrtools** (BuongiornoTexas) and the **Rocksmith Custom Song Toolkit**.
- *Rocksmith* is a trademark of Ubisoft. RS14Ranker is an independent fan project and is not affiliated with, sponsored by, or endorsed by Ubisoft.