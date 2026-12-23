---
parent: high-level-design
prefix: LIB
---

# Library

## Context and Design Philosophy

The library is the music on the save drive. This component is the only one that
writes there. It decides where each file goes, makes sure nothing already there
is overwritten or left half-written, and keeps working when the save drive is a
USB stick that may be full, formatted as FAT32, or briefly absent.

Other components say *what* a file is (which disc, which track, what names).
Library turns that into a path and makes the file appear there whole or not at
all.

## Layout

```
<save folder>\
  MP3\<Album artist>\<Album>\[Disc N\]NN - <Title>.mp3
  FLAC\<Album artist>\<Album>\[Disc N\]NN - <Title>.flac
  Other\<Album artist>\<Album>\[Disc N\]NN - <Title>.<ext>
  Discs\<Disc label>\<path as on the disc>
```

- `MP3` and `FLAC` hold ripped tracks and copied files of those types.
  `Other` holds copied files of any other audio type.
- `Disc N\` is used only when the naming result says the album has more than
  one disc, or gives a disc number without saying how many discs there are.
- `NN` is the two-digit track number.
- The album artist folder of a ripped disc is the naming result's album artist,
  which is `Various Artists` for a compilation. For a copied file, the requester
  gives the album artist folder and whether a `Disc N` folder is wanted.
- Placeholder names: album artist `Unknown Artist`, album
  `Unknown Album (yyyy-MM-dd HHmm)` using the time the disc was first inserted,
  titles `Track NN`.
- A file disc with no usable label uses `Disc (yyyy-MM-dd HHmm)`.
- A copied file that has names but no track number is named `<Title>.<ext>`.

## Safe names

Each folder and file name is made safe independently:

- Characters Windows forbids (`\ / : * ? " < > |` and control characters) are
  replaced with `_`.
- Leading and trailing spaces and trailing dots are removed.
- Reserved device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`,
  `LPT1`–`LPT9`) get a trailing `_`.
- A name that ends up empty becomes `_`.
- Each name is limited to 100 characters; the extension is preserved when a
  file name is shortened.
- If the full path would exceed 240 characters, the title is shortened further,
  then the album, until it fits.

The original, unsanitised names are what go into tags.

## Folder ownership and collisions

A **leaf folder** is the folder that directly contains a disc's files. Each
disc's record lists the leaf folders it owns.

When a disc needs a leaf folder:

| The folder | Result |
|---|---|
| Does not exist | Created; owned by this disc |
| Exists and is owned by this disc | Used |
| Exists and is not owned by this disc (another disc's, or of unknown origin) | Not used. The album folder name gets ` (2)`, ` (3)` … until one of the first two rows applies |

A rename chooses the folder name afresh: a disc saved as `Album (2)` whose new
folder is free under the plain name, as `Album\Disc 2` is beside `Album\Disc 1`,
moves to the plain name.

The same suffix is used in every tree for that disc, so an album's `MP3` and
`FLAC` folders always have the same name.

Within a folder a disc owns, an existing file is replaced only by a newer
version of the same track or file of that disc (a retag, or a re-read of that
track). Two different items of one disc never share a path: the caller gives
each a distinct name.

Placing files and renaming folders for one disc never run at the same time;
operations on a disc's folders are carried out one after another.

The person is told when a suffix was used.

## Placing a file

1. Resolve the destination and its leaf folder.
2. Write the file in the destination folder under its final name with `.part`
   appended (`01 - Song.mp3.part`).
3. Flush it to the device.
4. Rename it to its final name.
5. Record the path in the disc record.

Paths are recorded relative to the save folder.

**Rewriting a file** (for a tag change) follows the same steps: the existing
file is copied to `<final name>.part`, the caller's change is applied to the copy, and
the copy is renamed over the original. It needs free space equal to the file's
size.

`.part` files found in the library when the app starts, or when the save drive
returns, are deleted.

## Renaming a disc

When a naming result is applied, every leaf folder the disc owns moves to the
new album path and every file to its new name, in every tree. The collision rule
applies to the new folder. Folders left empty are removed, up to but not
including the tree root.

Files of the disc still to be placed go to the new location.

## Marking a track's file names

A marked track's file names end with its label, such as ` (RUINED)`. Library adds,
changes or removes it in the folder the file is in, and any later placement or
rename of a marked track includes it. A title too long for the path is shortened
and the label kept whole; a name with no room for both goes without the label.
A file renamed just before the app stopped, and so recorded under its old name,
is found under whichever label it was given.

## Space

**Before a disc starts**, Library estimates what it will need:

| Disc | Estimate |
|---|---|
| Audio CD | Uncompressed size of its audio tracks (for FLAC, worst case) plus 2.4 MB per minute (MP3), plus 50 MB |
| Audio-file disc | Total size of its audio files, plus 50 MB |

The estimate is held as a reservation until the disc is complete, reduced by the
actual size of each file placed. A disc is not started, and is not ripped again, unless free
space on the save drive, minus all current reservations, covers its estimate.
Reservations are not stored: at start they are recomputed for every disc that
is not yet complete.

**Shown to the person:** free space, and discs remaining, computed as free space
divided by the average space actually used per disc so far (450 MB until three
discs have completed).

### Space by output format

An audio CD needs room only for the formats it will be made in, so its estimate adds the FLAC share and the MP3 share separately. The discs-remaining figure learns each format by itself, from the completed audio CDs that have files of it, and adds up the formats it is asked about; that keeps the figure right when the person changes formats partway through a stack. Until three discs have completed in a format, a fixed figure stands in for it: 130 MB for MP3 and 320 MB for FLAC.

## Staying out of the window's way

A large library on a slow USB drive takes seconds to list. Library does its
file-system work — clearing leftovers at start, measuring space, checking that
a folder is reachable or has room — on a background thread, so the window that
asked stays responsive while the answer is worked out.

## When the save drive is away or full

A save folder is remembered as a path together with the serial number of the
volume it is on. It is **reachable** only when a volume with that serial number
is attached and the folder exists on it. If that volume is attached under a
different drive letter, Library uses it there. A different volume appearing at
the old letter is not the save folder and is never written to.

Any write that fails because the save folder is not reachable is reported as
**SaveGone**; one that fails because the volume is full is reported as
**SaveFull**. Both are distinct from other errors and neither is a failure of
the work being done. Library raises an event when the folder becomes reachable
again and when free space increases. While a placement is held for
**SaveFull**, it checks that volume's free space every 30 seconds. Callers hold
their work and retry on those events; Library does not queue writes itself.

## Details that fix the outcome

**Safe names** are formed in a fixed order: replace characters, trim, reserved
name check, empty check, length limit. The 100-character limit applies to a
folder name and to a file name without its extension; trailing spaces and dots
are removed again after shortening. A reserved name gets `_` before the
extension. When a numeric suffix is added, the name is shortened first so the
suffixed name still fits.

**Long paths** are counted from the drive letter. A file's title is shortened
first, to as few as 10 characters. If that is not enough, the album folder name
is shortened for every file of that disc in that album, to as few as 10. If it
still does not fit the placement is refused with its own error, and the item is
marked failed by whoever asked.

**Collisions.** The suffix goes on the album folder, the one directly under the
album artist. The number chosen is the smallest for which the leaf folder is
free or already this disc's in every tree, so MP3 and FLAC always match. A disc
that owns several album folders has each judged separately. Under `Discs`, the
disc-label folder is the owned unit. Two different items of one disc that would
land on the same path (a ripped track and a copied file, or two copied files)
are kept apart by ` (2)` before the extension of the later one; "the same item"
for replacement means the same track or copied file, in the same format.

**Renaming is per part.** A name applied to the audio-track part moves the
ripped files. A name applied to the audio-file part moves only the files that
were under `Discs`; copied files that arrived with their own names stay put. The
rename request for the audio-file part gives the track number and title of each
file, identified by its path on the disc.

**Stale `.part` files** are removed before any new write to that save folder
and before the folder is announced as reachable, so a write starting on that
announcement cannot lose its own `.part`.

**Space.** A disc claimed by both handlers needs the sum of the two estimates.
Ripping a disc again is estimated in full, without treating the files it will
replace as free. Reservations are counted against the volume they are held on,
and are released when a disc completes or is set aside.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Two format trees | `MP3\…` and `FLAC\…` in parallel | Both formats in one album folder | The MP3 tree can be copied whole to a phone or car stick. |
| Collision handling | Suffix the folder, continue | Ask; merge into the existing folder; overwrite | Asking blocks the stack; merging two different discs produces an album nobody can untangle; overwriting destroys music. |
| What "owned" means | Listed in a disc's record | A marker file in each folder | Marker files clutter the collection and get copied to players. |
| Appearing whole | `.part` then rename | Write in place | A rename is the smallest window for an interruption; a `.part` file is obviously not finished. |
| Illegal characters | Replace with `_` | Remove; substitute look-alikes | Removal can merge distinct names; look-alike characters confuse searching and some players. |
| Space check | Reserve a worst-case estimate before starting | Check as files are written | Discovering a full drive after the disc has been ejected leaves an album half placed. |
| Path length | 240 characters | Enable long paths | Long-path support depends on a system setting and on every player that later reads the stick. |

## Open Questions & Future Decisions

### Deferred
1. Whether to offer a different layout (for example artist and album in one
   folder name) for players that sort poorly on nested folders.

## References

- `docs/high-level-design.md`
- `docs/intent/disc-record/disc-record-design.md`
- `docs/intent/naming/naming-design.md`
