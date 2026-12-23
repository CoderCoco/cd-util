---
parent: high-level-design
prefix: REC
---

# Disc Record

## Context and Design Philosophy

The disc record is the app's memory of every disc it has started. It is what
lets a rip continue after a crash, lets a reconnecting drive be recognised as
the same disc, lets a disc be named days after it left the drive, and stops the
same disc being ripped twice.

It is a plain durable store with no behaviour of its own beyond keeping itself
consistent. Other components decide what to write; this one guarantees that what
was written is what is read back, even if the machine lost power mid-write.

## Storage

One JSON file per disc, `<identity>.json`, in the app's local data folder under
`discs\`. The record lives on the computer, never on the save drive or the
optical disc.

Every change replaces the whole file: the new content is written to a temporary
file in the same folder, flushed, and renamed over the old one.

A temporary file left over from an interrupted write is deleted and ignored at
load.

Each file carries a schema version. There is one schema version; upgrading files
of an older one is deferred. Asking to create an entry for a disc that has one,
or to update an entry for a disc that has none, throws
`InvalidOperationException`.

## What an entry holds

| Field | Meaning |
|---|---|
| Disc identity | Key |
| First inserted | Timestamp; also the basis of the placeholder name |
| Description | The full disc description as first gathered, so naming, text search and reports work without the disc |
| State | See below |
| Parts | One per claiming handler: its items and its naming |
| Items | One per track or file: state (below), whether it was checked, flagged regions, the regions a read under way has set aside, whether the person has said a repaired track sounds fine, library paths relative to the save folder; for a file, the track number and title a naming result gave it, so that a file placed after the app restarts still goes where the name says |
| Naming | Per part: status (below), the applied result, candidates found, whether a retry is due |
| Save folder | Path and volume serial number of the save folder in use when the disc was started |
| Owned folders | Leaf folders in the library belonging to this disc |
| Pending operation | A rename or retag in progress, with enough detail to finish it |
| Problem | Reason and report path, when there is one |

### Disc state

| State | Meaning |
|---|---|
| `reading` | Some items are still to be read from the disc, or a stage of reading is under way |
| `read` | Reading complete; some items are still to be placed |
| `finished` | Every item is in a final state |

### Item state

| State | Final? | Meaning |
|---|---|---|
| `pending` | | Not yet read |
| `reading` | | Being read |
| `read` | | In working files, waiting to be placed |
| `placed` | ✔ | In the library |
| `unreadable` | ✔ | A file that could not be copied off the disc. For an audio track, this means no sector of it could be read at all. |
| `failed` | ✔ | Read, but could not be encoded or placed; its working file is kept |

While a disc is read in stages every track has a file from the first read on, so
the stage, and not the items alone, says that there is still reading to do and
that the disc is to be continued when it is next seen.

A `finished` disc may therefore contain `unreadable` or `failed` items; it
carries a problem reason when it does.

### Naming status

| Status | Meaning |
|---|---|
| `confident` | Named automatically |
| `by-person` | Named from the person's choice or text |
| `awaiting-answer` | Lookup failed; retry due |
| `needs-name` | Not confident; waiting for the person |
| `not-applicable` | File disc placed from its own tags |

## Queries other components rely on

- By disc identity (insert handling, presence guard).
- All discs in `reading`, with whether each has been set aside (unfinished discs).
- All discs with items in `read` (work to queue at start).
- All discs with naming status `needs-name` or `awaiting-answer`.
- All discs carrying a problem reason, together with the problem entries of discs that have no record.
- Which disc, if any, owns a given leaf folder.
- All discs with a pending operation.

The whole set is loaded into memory at start; with one small file per disc,
thousands of discs load in well under a second.

## Damaged or unreadable entries

**A file that cannot be parsed**, which includes valid JSON with no schema
version, is renamed with a `.unreadable` suffix and
logged. Its disc is then unknown to the app. Working files under that disc's
identity are deleted, since checkpoints without a record cannot be trusted.
Inserted again, the disc is treated as new, and the library's collision rule
keeps whatever it previously produced from being overwritten.

**A file with a newer schema version** than the app understands is left exactly
as it is, along with its working files. Its disc is not processed by this
version of the app: inserted, it is reported as a problem disc with the reason
"This disc was handled by a newer version of the app".

## Details that fix the outcome

- **Parts are keyed by kind.** There are two kinds, audio tracks and audio
  files, each belonging to the handler that claims it, and an entry has at most
  one of each. A new handler for a new kind of content adds a kind.
- **A part starts as `looking-up`** and stays so until Naming reports its
  status. A pending rename or retag is held on the part it concerns, with its
  kind, the result being applied and the paths still to do.
- **A problem on an entry has a time** as well as a reason and report path.
- **An item notes when its tags could not be written** because of its format.
- **Newest first** means by time first inserted.
- **The owner of a leaf folder** is matched on the save folder's volume serial
  number and the leaf path, ignoring case.

- **A problem is not a state.** A disc that ran into a problem keeps the state
  its items give it and carries a problem reason and report path. A disc can be
  `reading` and a problem (the drive gave up on it) or `finished` and a problem
  (some items failed).
- **Problems without a record.** A disc with no identity, a disc no handler
  claims, and a disc whose record comes from a newer version of the app have no
  record of their own. Their problem entries (time, reason, report path,
  identity if known) are kept in `problems.json` in the local data folder,
  written the same way, so the Problems list survives a restart.
- **Every item exists from the start.** An entry is created when the disc is
  started, with a part for each claiming handler and every item `pending`. The
  state `read` therefore cannot be reached while one part's items are still to
  come.
- **Audio tracks can be unreadable.** A track of which nothing at all could be
  read is `unreadable`, like a file that could not be copied.
- **Verify mode and set aside.** The entry holds the Verify mode the disc was
  started with, and whether the person has set the disc aside with Forget this
  disc.
- **What was heard.** An item holds the stretches of its track the person has
  listened to, each by its start and length in sectors with its rating from 1 to
  5. A stretch marked fine with no number is a 1. One marked not fine with no
  number stays not fine and has no number. An item also holds each section split
  into pieces: the section's start and length and the sector of every divider.
  Both are in sectors within the track, so a repair can take them up without
  knowing how the window groups spots.
- **Output formats.** The entry holds which of MP3 and FLAC the disc is made
  in. An entry stored without them reads as both.
- **Stages and repair.** The entry holds the disc's stage, whether repair was on
  when it was started (an entry without it reads as on), and for each rebuilt
  track the places changed and the count of samples changed.
- **Library files from a read that was started over.** When a disc is started
  over, each item that already has library files is marked as holding outdated
  ones until its freshly read version replaces them. The mark survives a
  restart, so an interrupted second read still replaces the old files rather
  than taking them for the new ones.

## For the disc details

An entry keeps what the disc details show and cannot be worked out again without
the disc or a request: what the last disc-ID lookup answered (on the audio
part's naming), the barcode and ISRC, and the number of rips the CUETools
Database holds of the disc. All three are absent in an entry that has not had
them.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Shape of the store | One JSON file per disc | One file for all discs; an embedded database | A single file is rewritten on every change and one bad write loses everything. A database adds a dependency for a few hundred small records. |
| Where it lives | The computer's local data folder | On the save drive beside the music | The save drive is the least reliable device involved; the record must be readable while it is absent. |
| Writing | Whole-file replace by rename | Append-only journal | Entries are small; replace-by-rename is the simplest scheme that survives power loss. |
| A damaged entry | Set aside, treat the disc as new | Refuse to start; repair | One bad file must not stop the app. Treating the disc as new is safe because existing output is protected by folder ownership. |
| A rating beside the fine mark | Both are stored; fine is exactly a rating of 1 | The number alone | Records that hold only the mark load as they are, under the same schema version. |
| A not-fine mark with no number | Kept without one | Taken as a 3 | The person never gave a number, and a repair that starts with the easy sections would be misled by an invented one. |
| Keeping the layout | Stored in the entry | Re-read from the disc when needed | Late naming and text search must work with the disc back on the shelf. |

## Open Questions & Future Decisions

### Deferred
1. Upgrading a record file written with an older schema version.
2. Moving a collection to another computer does not carry the record with it;
   an export is not provided.

## References

- `docs/high-level-design.md`
- `docs/intent/library/library-design.md`
