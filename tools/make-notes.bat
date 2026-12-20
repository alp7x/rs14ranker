@echo off
rem R70: copies only the note data (no audio, no album art) of every Rocksmith song file into
rem "Notes - RS2014 N.zip", "Notes - RS1 N.zip" and "Notes - CDLC N.zip" in the RS14Ranker\notes folder (its own older
rem "Notes - *.zip" files there are replaced), for whole-library analysis (see tests\README.md).
rem Reads the Rocksmith folder only; nothing is written there. Optional: another Rocksmith folder as the first argument.
setlocal
set "RS=C:\Program Files (x86)\Steam\steamapps\common\Rocksmith2014"
if not "%~1"=="" set "RS=%~1"
cd /d "%~dp0.."
dotnet run --project src\RsDiff.Cli -c Release -- notes "%RS%" "%~dp0..\..\notes"
pause
