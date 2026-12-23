# Library — Specs

Design: `library-design.md`

## Layout

- [x] **LIB-001**: Library shall be the only component that writes to the save folder.
- [x] **LIB-002**: Library shall place ripped MP3 files at `MP3\<Album artist>\<Album>\NN - <Title>.mp3` and ripped FLAC files at `FLAC\<Album artist>\<Album>\NN - <Title>.flac` under the save folder, where `NN` is the two-digit track number.
- [x] **LIB-003**: Library shall place copied audio files that have names in the `MP3` tree when they are MP3, the `FLAC` tree when they are FLAC, and the `Other` tree for every other audio type, as `<Album artist folder>\<Album>\NN - <Title>.<ext>` using the album artist folder name, album, track number and title given in the placement request.
- [x] **LIB-004**: Where the naming result for a ripped disc gives a disc count greater than 1, or a disc number and no disc count, or the placement request for a copied audio file asks for a disc folder, Library shall place the files in a `Disc N` folder inside the album folder.
- [x] **LIB-005**: Library shall use the naming result's album artist as the album artist folder of a ripped disc, which is `Various Artists` for a compilation.
- [x] **LIB-006**: While an audio CD's name is unknown, Library shall use the placeholder names `Unknown Artist`, `Unknown Album (yyyy-MM-dd HHmm)` formed from the time the disc was first inserted, and `Track NN`.
- [x] **LIB-007**: Library shall place copied audio files that lack names at `Discs\<Disc label>\` followed by the file's path on the disc.
- [x] **LIB-008**: If a file disc has no usable volume label, then Library shall use `Disc (yyyy-MM-dd HHmm)` formed from the time the disc was first inserted in place of the label.
- [x] **LIB-009**: If a copied audio file has names but no track number, then Library shall name it `<Title>.<ext>`.
- [x] **LIB-010**: Library shall record library paths relative to the save folder.

## Safe names

- [x] **LIB-020**: When forming a folder or file name, Library shall replace each of the characters `\ / : * ? " < > |` and each control character with `_`.
- [x] **LIB-021**: When forming a folder or file name, Library shall remove leading and trailing spaces and trailing dots.
- [x] **LIB-022**: If a folder or file name, ignoring any extension, equals a Windows reserved device name (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`) in any letter case, then Library shall append `_` to the part before the extension.
- [x] **LIB-023**: If a folder or file name is empty after being made safe, then Library shall use `_`.
- [x] **LIB-024**: Library shall limit each folder name, and each file name not counting its extension, to 100 characters, and shall remove trailing spaces and dots again after shortening.
- [x] **LIB-025**: If a file's full path, counted from the drive letter of the save folder, would exceed 240 characters, then Library shall shorten that file's title to as few as 10 characters until the path fits.
- [x] **LIB-026**: When forming a folder or file name, Library shall apply the safe-name steps in this order: replace characters, trim, reserved-name check, empty check, length limit.
- [x] **LIB-027**: When a numeric suffix such as ` (2)` is added to a folder or file name, Library shall shorten the name before the suffix so that the name with the suffix is within the length limit.
- [x] **LIB-028**: If a file's full path would still exceed 240 characters with its title at 10 characters, then Library shall shorten the album folder name, for every file of that disc in that album, to the length at which the path fits, to as few as 10 characters.
- [x] **LIB-029**: If a file's full path would still exceed 240 characters with its title and album folder name each at 10 characters, then Library shall refuse the placement with an error that is neither `SaveGone` nor `SaveFull`.

## Folder ownership and collisions

- [x] **LIB-030**: When a disc needs a leaf folder (the folder directly containing its files) that does not exist, Library shall create it and record it as owned by that disc.
- [x] **LIB-031**: When a disc needs a leaf folder that exists and is recorded as owned by that disc, Library shall use it.
- [x] **LIB-032**: If a disc needs a leaf folder that exists in any tree and is not recorded as owned by that disc, then Library shall not use it and shall append ` (2)`, ` (3)` and so on to that album's folder name (the folder directly under the album artist folder), choosing the smallest number for which, in every tree, the leaf folder either does not exist or is owned by that disc.
- [x] **LIB-033**: When Library appends a numeric suffix to an album folder name for a disc, Library shall use the same suffixed name for that album of that disc in every tree.
- [x] **LIB-034**: When Library appends a numeric suffix to a disc's album folder name, Library shall report it so the person can be told.
- [x] **LIB-035**: Library shall replace an existing file in a folder a disc owns only with a newer version of the same item (the same track or the same copied file) of that same disc in the same format.
- [x] **LIB-036**: Library shall never write to, rename, or delete a file in a leaf folder that is not owned by the disc the operation is for.
- [x] **LIB-037**: Library shall carry out placements and renames for the same disc one at a time, never concurrently.
- [x] **LIB-038**: If two different items of the same disc would be given the same library path, then Library shall add ` (2)`, ` (3)` and so on before the extension of the one placed later.
- [x] **LIB-039**: When a disc owns folders for more than one album, Library shall apply the folder ownership and collision rule to each album folder separately.
- [x] **LIB-044**: For files placed under `Discs\<Disc label>\`, Library shall treat the `<Disc label>` folder as the folder that is owned, checked for collisions, and given any numeric suffix, covering everything beneath it.

## Placing and rewriting files

- [x] **LIB-040**: When placing a file, Library shall write it in the destination folder under its final name with `.part` appended, flush it to the device, rename it to its final name, and then record its path in the disc record.
- [x] **LIB-041**: Library shall never leave a partly written file under its final name in the save folder.
- [x] **LIB-042**: When asked to rewrite a library file for a tag change, Library shall copy the file to one beside it named with `.part` appended, apply the change to the copy, and rename the copy over the original.
- [x] **LIB-043**: When the app starts and when the save folder becomes reachable, Library shall delete every `.part` file in the save folder before it accepts any placement, rename or rewrite for that save folder and before it raises the event that the folder is reachable.

## Renaming a disc

- [x] **LIB-050**: When a naming result is applied to the audio-track part of a disc, Library shall move every leaf folder holding that part's ripped files to the new album path and rename each of those files to its new name, in every tree.
- [x] **LIB-054**: When a naming result is applied to the audio-file part of a disc, Library shall move only that part's files that were placed under `Discs\<Disc label>\` to the new album path under the names given in the rename request, and shall leave that part's other files where they are.
- [x] **LIB-051**: When renaming a disc's folders, Library shall apply the folder ownership and collision rule to the new folder.
- [x] **LIB-081**: When renaming a disc whose album folder carries a numeric suffix, if the folder name without the suffix is free for the new folder under LIB-032, then Library shall use the name without the suffix.
- [x] **LIB-052**: When renaming a disc leaves a folder empty, Library shall remove it and any parent folders left empty, without removing a tree root.
- [x] **LIB-053**: When a part of a disc has been renamed, Library shall place that part's remaining files at the new location.

## Space

- [x] **LIB-060**: Before an audio CD is started, Library shall estimate the space it needs as 50 MB, plus the uncompressed size of its audio tracks where FLAC is among the disc's output formats, plus 2.4 MB per minute of audio where MP3 is among them.
- [x] **LIB-061**: Before an audio-file disc is started, Library shall estimate the space it needs as the total size of its audio files plus 50 MB.
- [x] **LIB-067**: Before a disc claimed by both handlers is started, Library shall estimate the space it needs as the sum of the audio CD estimate and the audio-file disc estimate.
- [x] **LIB-068**: Before a disc is ripped again, Library shall estimate the space it needs in full, as for a disc never seen, without counting the space of the files to be replaced as free.
- [x] **LIB-062**: Library shall hold each started disc's space estimate as a reservation, reduce it by the actual size of each file placed, and release it when the disc is complete or is set aside by the person.
- [x] **LIB-063**: Library shall report that there is room for a disc only when free space on the save folder's volume, minus all current reservations held against that same volume, is at least the disc's estimate.
- [x] **LIB-064**: When the app starts, Library shall recompute a reservation for every disc that is not yet complete and not set aside.
- [x] **LIB-065**: Library shall report the save folder's free space and an estimate of discs remaining equal to free space divided by the sum, over the output formats it is asked about, of the average space a completed audio CD's files of that format use.
- [x] **LIB-066**: While fewer than three audio CDs with files of a format have completed, Library shall use 130 MB for MP3 and 320 MB for FLAC as that format's average space per disc when estimating discs remaining.
- [x] **LIB-080**: Library shall work out each format's average space per disc from the files of that format now in the save folder that belong to completed audio CDs, counting only discs that have files of that format.

## Save folder away or full

- [x] **LIB-070**: Library shall remember a save folder as its path together with the serial number of the volume it is on.
- [x] **LIB-071**: Library shall treat a save folder as reachable only when a volume with the remembered serial number is attached and the folder exists on it.
- [x] **LIB-072**: When the volume holding a save folder is attached under a different drive letter than remembered, Library shall use the save folder at its new letter.
- [x] **LIB-073**: If a volume with a different serial number is mounted at the save folder's remembered drive letter, then Library shall treat the save folder as not reachable and shall not write to that volume.
- [x] **LIB-074**: If a write fails because the save folder is not reachable, then Library shall report `SaveGone`, distinct from every other error.
- [x] **LIB-075**: If a write fails because the save folder's volume is full, then Library shall report `SaveFull`, distinct from every other error.
- [x] **LIB-076**: When a save folder becomes reachable again, Library shall raise an event.
- [x] **LIB-077**: When free space on a save folder's volume increases, Library shall raise an event.
- [x] **LIB-078**: While a placement is held for `SaveFull`, Library shall check the free space of that volume every 30 seconds and raise the free-space event when it has increased.
- [x] **LIB-079**: Library shall do the file-system work of starting, of reporting space, of checking that a save folder is reachable and of checking that it has room on a background thread, and shall not block the thread that asked while that work runs, however quick the work is expected to be.

## Damaged tracks

- [x] **LIB-082**: When asked to label a track's file names, Library shall rename each of the track's files in its own folder to end with that label and no other of the app's, without replacing any other file, record the new paths, and leave the label off a name that has no room for it and ten characters of the title.
- [x] **LIB-083**: While a track is marked with a label, Library shall end the file names it places or renames that track under with it, shortening the title rather than the label where the name must be shortened.
- [x] **LIB-084**: When asked to label a track's file names and a recorded file is missing but is there under another of the app's labels, Library shall take that file as the recorded one.
