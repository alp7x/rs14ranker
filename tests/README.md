# RS14Ranker tests and analysis tools

These are for development and run on Linux (or WSL). They are not part of the app, the solution
(`RS14Ranker.slnx`) or the exe, so building the app works the same with or without this folder. Nothing here
writes to Rocksmith's files.

Setup (Linux): `apt-get install dotnet-sdk-10.0`; for the Python scripts `pip install numpy scipy pycryptodome`.

## CoreTests (xUnit)
`cd tests/CoreTests && dotnet test` — 49 tests: progress and EXP, saved data, backups, damaged files, exporter,
Stats sheet (recalculated by LibreOffice when `soffice` is installed, otherwise that check is skipped), progress
history (repricing, missed first plays, day levels), culture, and the difficulty-model changes since v0.60
(stale anchors, string skips, rolled chords, held bends, guitar-only slides and hammer-ons/pull-offs, step-by-step glides).

## Headless (whole app, no window)
```
cd tests/Headless && dotnet build -c Release
rm -rf /tmp/hh && mkdir -p /tmp/hh/.local/share && HOME=/tmp/hh dotnet bin/Release/net10.0/Headless.dll
```
Builds real PSARC song files and a crafted Rocksmith profile in a fake home folder (`HOME` must be under `/tmp/`),
then runs the real main window: scanning, profile, filters, history over several days, views, export, real mouse
clicks, screenshots in `/tmp/hh/shots`. Prints `ALL PASSED`. Linux only (`~/.local/share` must exist, or the app
writes its data into the current folder).

## Analysis (difficulty model on the player's whole library)
Input: the player's `RS14Ranker\notes\Notes - *.zip` (made by `tools\make-notes.bat`), extracted into one folder.
Environment variables: `RS14_NOTES` (that folder, default `./notes`), `RS14_PROFILE` (the player's Rocksmith profile
file, read only; default `./profile_PRFLDB`), `RS14_OUT` (where outputs go, default the current folder), `RS14_LIBRARY` (the app's `library.json`).

| Tool | Run | Output |
|---|---|---|
| `Analysis/Library` | `dotnet run -c Release -- [Weight:value ...]` | `full.tsv`: every arrangement with `Dnew` (today's weights) and `Dold` (today's weights changed by the arguments, e.g. the values before a change) |
| `scripts/level100.py` | after Library | Level100 per path (the rule is in the script). Also checks that `Dold` matches `library.json`. |
| `Analysis/Variants` | `dotnet run -c Release -- name=Weight:v,Weight:v ...` | `var.tsv`: D for today's weights and each variant, plus the player's profile results |
| `scripts/evalv.py` | after Variants (and `prof.py`) | per variant: fit to the player's mastery (also adjusted for how long ago each chart was played), full-combo AUC, agreement with Rocksmith's own rating, how many charts change |
| `Analysis/Features` | `dotnet run -c Release` | `edge.tsv`: per arrangement D, skills, technique counts, tempo, the player's results |
| `scripts/edge1.py`–`edge3.py` | after Features | which features Rocksmith's rating / the player's results say are under- or over-weighted (partial rank correlations, bootstrap) |
| `scripts/prof.py` | | decrypts the profile into `prof_songs.json` |
| `Analysis/Positions` | `dotnet run -c Release` | `positions.tsv`: per arrangement hand-position changes, position variety, fret range, pitch jumps, beat-grid tempo wobble, novelty (share of 4-note patterns not heard before in the chart), the player's results |
| `scripts/positions.py` | after Positions | which of those features Rocksmith's rating / the player's results say matter beyond D (R79) |
| `Analysis/Probe` | `dotnet run -c Release -- <song file> <PersistentID> [events] [from s]` | one chart: skills, hardest moments, its events |
