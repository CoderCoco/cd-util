# Disc Record — Specs

Design: `disc-record-design.md`

## Storage

- [x] **REC-001**: The disc record shall store one JSON file per disc, named `<identity>.json`, in the `discs\` folder of the app's local data folder on the computer.
- [x] **REC-002**: The disc record shall not store any record file on the save folder's volume or on an optical disc.
- [x] **REC-003**: When a disc's entry changes, the disc record shall write the new content to a temporary file in the same folder, flush it, and rename it over the previous file.
- [x] **REC-004**: The disc record shall ensure that a record file on disk is always either the previous version or the new version in full, including when the app or the computer stops mid-write.
- [x] **REC-005**: The disc record shall write a schema version in every record file.
- [D] **REC-006**: When a record file with an older schema version is read, the disc record shall upgrade it to the current schema.
- [x] **REC-007**: When the app starts, the disc record shall load every disc's entry into memory.
- [x] **REC-037**: If a temporary file left over from a write is found while loading, then the disc record shall delete it and ignore its content.

## Content

- [x] **REC-010**: A disc's entry shall hold the disc identity, the time first inserted, the full disc description as first gathered, the disc state, the disc's Verify mode, the disc's output formats, whether the person has set the disc aside, its parts, the save folder path and volume serial number in use when the disc was started, the leaf folders it owns, and any problem with its reason, time and report path.
- [x] **REC-011**: Each part of a disc's entry shall hold its kind, its items, its own naming status, applied naming result, candidates, whether a lookup retry is due, and any pending operation.
- [x] **REC-035**: A disc's entry shall have at most one part of each kind, the kinds being audio tracks and audio files, each kind belonging to the one handler that claims it.
- [x] **REC-012**: Each item of a disc's entry shall hold its state, whether it was checked, its flagged regions, its library paths relative to the save folder, and whether its tags could not be written because of its format.
- [x] **REC-013**: A disc's state shall be exactly one of `reading`, `read`, `finished`; a problem is recorded as a problem reason on the entry and not as a state.
- [x] **REC-014**: An item's state shall be exactly one of `pending`, `reading`, `read`, `placed`, `unreadable`, `failed`.
- [x] **REC-015**: A part's naming status shall be exactly one of `looking-up`, `confident`, `by-person`, `awaiting-answer`, `needs-name`, `not-applicable`.
- [x] **REC-036**: When a disc's entry is created, the disc record shall give each part the naming status `looking-up`, which stands until Naming reports another status for that part.
- [x] **REC-016**: The disc record shall set a disc's state to `read` when no item of any part is `pending` or `reading`, at least one item is `read` and no stage of reading is under way.
- [x] **REC-017**: The disc record shall set a disc's state to `finished` when every item is `placed`, `unreadable` or `failed` and no stage of reading is under way.
- [x] **REC-056**: While the entry names a stage of reading, the disc record shall keep the disc's state at `reading`.
- [x] **REC-028**: When a disc is started, the disc record shall create its entry in state `reading` with one part for each claiming handler and every item of every part present in state `pending`.
- [x] **REC-038**: If asked to create an entry for a disc identity that already has one, then the disc record shall throw `InvalidOperationException`.
- [x] **REC-039**: If asked to update the entry of a disc identity that has none, then the disc record shall throw `InvalidOperationException`.
- [x] **REC-029**: The disc record shall hold problem entries for discs that have no record of their own (no disc identity, no claiming handler, or a record from a newer version of the app), each with its time, reason, report path and disc identity if known, in `problems.json` in the app's local data folder, written with the same replace-in-full method as record files.
- [x] **REC-019**: A pending operation in a part of a disc's entry shall hold its kind (rename or retag), the naming result being applied, and the library paths still to be dealt with, so that it can be completed without the disc and without any other source.

## Queries

- [x] **REC-020**: The disc record shall return a disc's entry given its disc identity.
- [x] **REC-021**: The disc record shall return all discs in state `reading`, saying for each whether it has been set aside.
- [x] **REC-022**: The disc record shall return all discs having at least one item in state `read`.
- [x] **REC-023**: The disc record shall return all discs having a part whose naming status is `needs-name` or `awaiting-answer`.
- [x] **REC-024**: The disc record shall return all discs that carry a problem reason together with all problem entries for discs that have no record.
- [x] **REC-025**: The disc record shall return which disc, if any, owns a given leaf folder, matching on the save folder's volume serial number and the leaf path, case-insensitively.
- [x] **REC-026**: The disc record shall return all discs having a pending operation.
- [x] **REC-027**: The disc record shall return all discs in state `finished`, ordered by time first inserted, most recent first.

## Damaged or newer entries

- [x] **REC-030**: If a record file cannot be parsed, then the disc record shall rename it with a `.unreadable` suffix, log the fact, and treat its disc as unknown.
- [x] **REC-040**: The disc record shall treat a record file that is valid JSON without a schema version as one that cannot be parsed.
- [x] **REC-041**: The disc record shall keep, for each audio-file item, the track number and title a naming result gave it, and shall return them unchanged after the app restarts.
- [x] **REC-042**: The disc record shall keep, for each audio-file item, whether the file lacked names when it was read, and shall return it unchanged after the app restarts.
- [x] **REC-043**: The disc record shall keep, for each disc, the album folder actually used when a numeric suffix was added to it, and shall return it unchanged after the app restarts.
- [x] **REC-044**: When an entry read from storage holds no output formats, the disc record shall return it with both MP3 and FLAC as its output formats.
- [x] **REC-045**: The disc record shall keep, for each item, whether its library files come from a read that was started over and have not yet been replaced, and shall return it unchanged after the app restarts.
- [x] **REC-046**: The disc record shall keep, for each item, its recovered regions, each a position and length in sectors from the start of the track, and shall return them unchanged after the app restarts, with none for an item stored without them.
- [x] **REC-047**: The disc record shall keep, for each item, its hard-to-read regions, each a position and length in sectors from the start of the track, and shall return them unchanged after the app restarts, with none for an item stored without them.
- [x] **REC-048**: The disc record shall keep, for an item being read again on its own, the mark of that: whether the new read has started, its result once known, and the item's recovered and hard-to-read regions as they were before it, and shall return it unchanged after the app restarts.
- [x] **REC-049**: The disc record shall keep, for a disc, its rip figures: the time spent processing it, the time spent re-reading damaged spots, the number of extra reads, the number of times the drive dropped out, and the sum and count of the per-second read speeds, and shall return them unchanged after the app restarts.
- [x] **REC-050**: When a disc record saved without rip figures is loaded, the disc record shall return it with no rip figures.
- [x] **REC-051**: The disc record shall keep, for a disc, the outcome of its rip-database lookup with its cause where it got no answer, and for each track its verdict and the number of rips matched, and shall return them unchanged after the app restarts.
- [x] **REC-052**: The disc record shall keep for each audio track whether the person has said it sounds fine, and shall return it unchanged after the app restarts.
- [x] **REC-053**: The disc record shall keep, for each item, the regions so far of a read of it, telling none so far apart from no read, and shall return them unchanged after the app restarts, with no read for an item stored without them.
- [x] **REC-031**: If a record file cannot be parsed, then the disc record shall have the working files stored under that disc's identity deleted.
- [x] **REC-032**: If a record file has a schema version newer than the app understands, then the disc record shall leave the file and that disc's working files unchanged.
- [x] **REC-033**: If a disc is inserted whose record file has a schema version newer than the app understands, then the disc record shall report that the disc was handled by a newer version of the app so that it is not processed.
- [x] **REC-034**: If one record file is unparseable or has a newer schema, then the disc record shall still load every other disc's entry.

## Stages and repair

- [x] **REC-054**: The disc record shall keep, for each disc, its stage and round, and whether repair was on when it was started, reading as on for an entry stored without it.
- [x] **REC-055**: The disc record shall keep, for each item, whether it is still being checked, and for a rebuilt item the number of rips matched, the number of samples changed, the positions changed and the share of the track left as read, and shall return them unchanged after the app restarts.

- [x] **REC-057**: The disc record shall keep for each audio track what its library files are marked with, the label included, and whether that marking is still being written, and shall return it unchanged after the app restarts.

## Disc details

- [x] **REC-070**: The disc record shall keep for a part what its last disc-ID lookup answered, loading none where none was saved.
- [x] **REC-071**: The disc record shall keep for a disc its barcode and ISRC answers, loading none where none were saved.
- [x] **REC-072**: When a rip-database lookup finds a disc, the number of rips its usable entries stand for shall be kept in the disc's record.
## Ratings and pieces

- [x] **REC-060**: The disc record shall keep, for each stretch of a track the person has rated, its start and length in sectors from the start of the track and its rating from 1 to 5, and shall return them unchanged after the app restarts.
- [x] **REC-061**: When a record holds a stretch marked as sounding fine without a rating, the disc record shall return it with a rating of 1.
- [x] **REC-062**: When a record holds a stretch marked as not sounding fine without a rating, the disc record shall return it as not fine with no rating.
- [x] **REC-063**: The disc record shall keep, for each section of a track split into pieces, the section's start and length and the position of each divider, in sectors from the start of the track, and shall return them unchanged after the app restarts, with none for an item stored without them.
