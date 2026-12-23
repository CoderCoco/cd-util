# Data Versions — Specs

Design: `data-versions-design.md`

## Versions

- [ ] **DATA-001**: The app shall write the current data version as `schemaVersion` in every record file, problem file, settings file and checkpoint it writes.
- [ ] **DATA-002**: When a settings file or checkpoint holds no `schemaVersion`, the app shall treat it as version 1.
- [ ] **DATA-003**: When the app rewrites a record file, problem file, settings file or checkpoint, it shall keep every property it does not recognise, at any depth of an entry it still holds.

## Upgrading

- [ ] **DATA-010**: When the app starts, it shall upgrade every file below the current data version before anything else reads it, applying the missing steps in order.
- [ ] **DATA-011**: Before upgrading, the app shall copy every file that is to be upgraded, under its relative path, into a new folder `backup\before-v<current>-<date-time>\`.
- [ ] **DATA-012**: If any backup copy fails, then the app shall change no file, and shall say that the data could not be backed up.
- [ ] **DATA-013**: The app shall not delete a backup folder or write into one made by an earlier start.
- [ ] **DATA-014**: The app shall upgrade a disc's checkpoints before its record.
- [ ] **DATA-015**: The app shall replace a file with its upgraded form only after that form loads, using a temporary file and a rename.
- [ ] **DATA-016**: If a disc's file fails to upgrade, then the app shall leave that file and the disc's working files unchanged, not process the disc, show it as a problem, and upgrade the other files.
- [ ] **DATA-017**: If the settings file fails to upgrade, then the app shall leave it unchanged and say so, and shall not treat the app as never set up.
- [ ] **DATA-018**: An upgrade step shall not read or write the save folder or a disc.
- [ ] **DATA-019**: When the app starts, it shall log how many files are at each data version and how many it upgraded from each.

## Work on the save folder

- [ ] **DATA-040**: Whatever changes what a finished disc's track should be marked with shall record that track's marking as pending in the same write of the disc record.
- [ ] **DATA-041**: When the app starts with the labelling of damaged tracks set differently from when it last marked, it shall record every ripped track of every finished disc as pending.
- [ ] **DATA-042**: When the app starts, it shall log how many discs have a marking pending and how many of those hold the label ` (SONG DAMAGED)`.

- [ ] **DATA-043**: When the app starts, it shall change the save folder only to finish work recorded as pending and to remove the temporary files of its own writes.
- [ ] **DATA-044**: If a file recorded for a track with pending marking is not in its reachable save folder, then the app shall mark the track's other files and shall not keep the marking pending for that file.

## Newer and retired data

- [ ] **DATA-020**: If the settings file has a higher data version than the app's, then the app shall use the settings it understands and shall not write the file.
- [ ] **DATA-021**: If a file is older than the oldest version the app upgrades, then the app shall leave it and its disc's working files unchanged and name the `data-v<N>` build that upgrades it.

## Step 2

- [ ] **DATA-030**: Step 2 shall write into each record its output formats as both where it holds none, comparing and repair as on where it holds neither, and a rating of 1 on each stretch that sounds fine without one.
- [ ] **DATA-031**: Step 2 shall give each damage mark without a label the label ` (SONG DAMAGED)` where it covers 750 sectors or more, and an empty label otherwise.
- [ ] **DATA-032**: Step 2 shall write every setting into the settings file, with its default where the file holds none.
- [ ] **DATA-033**: Step 2 shall remove each checkpoint that names a pass and belongs to a disc whose record holds no stage, leaving the disc's placed files and record items as they are.
- [ ] **DATA-034**: Step 2 shall record as pending the marking of each ripped track of a finished disc that has a damage mark, a rating or a flagged region.
