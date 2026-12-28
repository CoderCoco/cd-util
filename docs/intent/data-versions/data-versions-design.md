---
parent: high-level-design
prefix: DATA
---

# Data Versions

## Context and Design Philosophy

The app's saved data changes shape as the app grows. Code that reads an old
shape lives in one place, an upgrade step, and is deleted once nobody needs it.
The rest of the app knows only the newest shape. Saved data is never lost: a
step that cannot finish leaves the original as it was.

## What carries a version

| Data | Where |
|---|---|
| Disc records | `discs\` |
| Problem entries | `problems.json` |
| Settings | `settings.json` |
| Reading checkpoints | `work\` |

Each of these files holds a whole number, `schemaVersion`. All of them share one
number line. A settings file or checkpoint without the number is version 1. A
record or problem file without it cannot be parsed.

Raw audio, clips, downloaded repair data, logs, reports, the window's placement
and the files in the save folder carry no version.

## When the number goes up

A new detail that may be absent, where absence means "none", does not raise the
number. A build that reads a file keeps every detail it does not recognise and
writes it back when it saves.

The number goes up when an older build would misread or damage the data: a
detail changes meaning, is renamed or removed, a new value is added to a list of
allowed values, or an older build changing the file would leave a newer detail
wrong.

Numbers are assigned on the main line of development only. A side branch adds
details that need no number, and takes one when it merges if it needs one.

## Upgrade steps

Steps are ordered. The step numbered N turns a file of version N−1 into version
N. A step works on the file's JSON alone, never on the app's current types, the
save folder or a disc. Where files in the save folder need renaming or
retagging, the step records that in the disc record and the usual marking does
it when the folder is reachable.

At start, before anything reads the data, every file below the current number
goes through the steps it lacks:

1. Every such file is first copied, under its relative path, into a new folder
   `backup\before-v<N>-<date-time>\`. A folder from an earlier run is never
   written into, so an interrupted upgrade keeps its originals. If any copy
   fails, nothing is upgraded and the app says so.
2. Each disc's checkpoints are upgraded, then its record. Each file is upgraded
   in memory, checked to load, and swapped in by the temporary-file rename.
3. A file whose step or check fails is left exactly as it was. Its disc is not
   processed, shows as a problem, and keeps its working files. The other files
   upgrade.

The number inside each file is the only history. A run cut short is finished at
the next start, and a file restored from a backup upgrades itself. Backups are
kept until the person deletes them.

## Changes to files in the save folder

The save folder may be away, so a step never renames or retags there. It marks
the tracks it affects as pending in their records, once. The usual marking
brings a pending track's names and tags up to date when its folder is
reachable and clears the mark.

Start does not compare every finished track with its files. It finishes only
what is pending, which also covers work a closed app or an absent drive left
undone. So whatever changes what a track should be labelled (a rating, "sounds
fine", a verdict, a disc finishing) records the track as pending in the same
write as the change. Turning damage labels on or off marks every finished
disc's tracks pending, once.

This holds for every later change to what saved files are called or carry: a
step marks the affected work pending, and start never sweeps finished discs
looking for it. The save folder may be a removable drive; renaming and
retagging happen on it like on any other. A recorded file that is no longer in a
reachable save folder is skipped, so nothing stays pending for it. Copies the
person made elsewhere are not touched.

A label an older build gave files is recognised until no record holds it as
pending, which the start log shows.

## Data newer than the build

A record or problem file with a higher number is left alone, as the disc record
describes. A settings file with a higher number is read as far as the build
understands it and never written; changes to settings last until the app closes.

## Retiring steps

The build states the oldest version it upgrades. Data older than that is left
untouched and reported with the tag of the last build that can upgrade it. The
last commit carrying a step is tagged `data-v<N>`, N being the number the step
produces.

Each start logs how many files are at each version and what was upgraded.

- While one person uses the app, a step is removed once that person's logs, for
  every build they run, show nothing older.
- Once others use it, a step stays at least 6 months after the first shared
  build that carries it.

## The first step, 1 to 2

Version 2 writes out what version 1 data only implies, so the code that filled
it in can go:

- Every record holds its output formats, whether comparing and repair are on,
  and each heard stretch's rating where it sounds fine.
- Every damage mark holds its label, `(SONG DAMAGED)` for a mark of 10 seconds
  or more recorded without one.
- Every ripped track of a finished disc that has a damage mark, a rating or a
  flagged region is pending, so its names and tags are brought to the current
  labels once.
- Settings hold every setting.
- A checkpoint that names a pass and belongs to a disc with no stage is removed.
  Tracks already placed keep their files; the others are read from the start.
- A checkpoint that only says the read speed was lowered holds the 4x level.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Where the history is | The number in each file | A list of applied steps for the whole folder | A separate list can disagree with the files after a crash or a restore. |
| Older build, newer data | New optional details keep the number and survive an older build's save | Every change raises the number | The person goes back a version at times; going back should usually work. |
| A failed upgrade | Leave that file, carry on | Stop the app; set the file aside | One file must not stop the rest, and setting a record aside deletes its working files. |
| Relabelling songs | Pending in the record, done once | Compare every finished track at each start | Old changes then run once, and start does no work when nothing is pending. |
| Pre-stage checkpoints | Removed by step 2 | Keep the code that continues them | Keeping it is the cost this design exists to remove; the originals are in the backup. |
