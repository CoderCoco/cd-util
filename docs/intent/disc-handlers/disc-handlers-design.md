---
parent: high-level-design
prefix: DISC
---

# Disc Handlers

## Context and Design Philosophy

Only a few kinds of disc have been seen; more will turn up. This component makes
the kind of disc a plug-in point. It gathers a neutral description of whatever
is in the drive, asks each registered handler whether the disc is its kind, and
gives the claiming handlers what they need to process it. Nothing outside this
component knows what kinds exist.

The description is deliberately uninterpreted and deliberately complete: it is
also what a problem report contains, so a disc that no handler claims has
already been captured in the form a new handler would be written against.

## Disc description

Built once per insert, before any handler runs. Each part is gathered
independently; a part that fails is recorded as failed with its error, and the
rest are still gathered.

| Part | Content |
|---|---|
| Drive | Vendor, product, firmware, drive key, letter |
| Volume | File system, label, serial number, size; or "no volume" |
| Table of contents | Decoded sessions and tracks, plus the raw bytes |
| On-disc text | Raw CD-Text packs, plus decoded album and track text (ASCII and ISO 8859-1; text in other character sets is treated as absent); or "none" |
| File listing | Every file and folder: relative path (with backslashes, as Windows gives it), size, extension (lower case, including the dot). Capped at 5,000 entries, with a note of how many were left out. `.cda` stubs are listed but marked as stubs. |

The file listing is taken in ordinal order of the lower-cased relative path, so
a capped listing is the same every time.

The table of contents is attempted for up to 60 seconds after media arrives,
since a drive can take that long to settle on a damaged disc. After that the
part is recorded as failed.

A description can be serialised to text and loaded back exactly; tests construct
discs this way. The description is supplied with the arrived disc and stored in
the record created when the disc is started, so it remains available after the
disc has left the drive.

## Disc identity

| Disc has | Identity |
|---|---|
| Any audio tracks | The MusicBrainz disc ID computed from the table of contents |
| No audio tracks | SHA-256 over the volume serial number, the label, and the sorted list of audio files with their sizes |

The file-disc identity is computed over the listing as gathered, including when
it was capped. The bytes hashed are fixed so that the identity never varies
between versions of the app: the serial number as eight uppercase hexadecimal
digits, the label, then one line per audio file in ordinal order of its
lower-cased, forward-slashed relative path, giving that path, a tab and the size
in bytes; UTF-8, lines ended by a line feed. The hash is written as lower-case
hexadecimal.

A disc has **no identity** when its table of contents could not be read, or when
it has no audio tracks and its volume or file listing could not be gathered.
Such a disc gets no record and is a problem disc; when a handler claims it, its
reason is "Could not read this disc".

For a disc with a data track, Windows may take some seconds to mount the volume,
so volume information and the file listing are attempted for the same 60 seconds
as the table of contents.

A record is created when a disc is **started**: a handler has claimed it and
there is room for it. A disc that no handler claims, or that is refused for lack
of space, leaves no record.

When a listing was capped, the number of entries left out travels with the disc
so the person is told that part of the disc was not examined.

The identity is the key for the disc record and for recognising a disc that
returns after a drop.

## Handlers

A handler has three members:

- **Name**: shown in logs and reports.
- **Inspect(description)** → claimed or not, with a one-line reason either way.
  Must not touch the drive; it decides from the description alone.
- **Process(context)**: does the work. The context gives access to the drive,
  the disc record entry, the library, and the presence guard below.

Handlers are held in an ordered registry. Every handler inspects every disc.
All that claim it process it, one after another, in registry order. Adding a
handler means registering one new class; no other component changes.

### Handlers shipped

| Order | Handler | Claims when | Processing |
|---|---|---|---|
| 1 | Audio CD | The table of contents has at least one audio track | Rip pipeline, audio tracks only; data tracks are ignored |
| 2 | Audio-file disc | The file listing has at least one file with an audio extension, not counting `.cda` stubs | File-disc copy |

Audio extensions: `mp3 flac wav m4a aac ogg opus wma aiff aif ape wv`
(case-insensitive).

A disc with audio tracks and audio files is claimed by both; tracks are ripped
first.

### More than one handler on a disc

Each claiming handler works on its own **part** of the disc and reports when its
part is read and when its part is complete. The disc as a whole is:

- **reading complete** when every claiming handler has reported its part read;
- **disc complete** when every claiming handler has reported its part complete.

Handlers run to the point of "part read" one after another, so the disc stays in
the drive until the last of them has read what it needs.

| A handler ends with | The handlers after it |
|---|---|
| Its part read | Run |
| An error that stops it before its part is read (flagged tracks, unreadable files and failed items do not stop a handler) | Still run; the disc is reported as a problem only once they have finished reading or stopped |
| Superseded, Cancelled or Gave up | Do not run; the disc stays unfinished and resumes on its next insert |

If one handler stops with an error and another ends Superseded, Cancelled or
Gave up, the disc's result is the latter and the error is still reported as the
problem reason.

Each part is named separately.

### No handler claims

The disc is a problem disc. The component produces a one-line reason for the
person, chosen from the description:

| Description shows | Reason |
|---|---|
| A `VIDEO_TS` or `BDMV` folder at the root, in any letter case | "No music found: this looks like a video disc" |
| A volume with files but no audio files | "No music found on this disc" |
| No table of contents and no volume | "The drive could not read this disc at all" |
| Anything else | "Unrecognised disc layout" |

A volume that contains only folders has no files. Each handler's refusal reason
is kept for the report.

## Presence guard

Processing can outlive the disc's presence: the drive may drop, or the disc may
be pulled. The guard gives handlers one way to deal with that.

- When a read reports a drop (`DriveGone`, `MediaGone` or `Unresponsive`), the
  handler calls `WaitForReturn()`.
- `WaitForReturn()` completes with **Returned** when the selected drive holds
  media, answers its health check, and the disc identity read from it equals
  this disc's.
- It completes with **Superseded** when the drive holds media whose identity
  differs, and a second reading of the identity gives the same differing value.
  The handler then stops cleanly, leaving its progress saved; the new disc is
  handled as a fresh insert.
- It completes with **Cancelled** when the app is closing.
- While the drive is absent or empty there is no time limit.
- While the drive is listed and holds media but the identity cannot be read
  (the drive does not answer, or the table of contents will not read), the guard
  retries every 5 seconds. After 3 minutes of that it completes with **Gave
  up**: the handler stops with its progress saved and the disc is set aside as
  unfinished, so a disc the drive can no longer read cannot hold the drive
  indefinitely.

Media arriving in the selected drive while a handler is waiting is offered to
the guard first, so a reconnecting drive is never treated as a new insert of the
same disc.

A handler does not have to be reading to learn that its disc has gone. Loss of
the drive or removal of the media is delivered to the active handler as a drop
even while its reading is paused, and whenever a handler resumes after a pause
the disc's identity is confirmed before it reads. Without this, a disc swapped
during a pause would be read as though it were the previous one.

After **Gave up**, whatever is in the drive is treated as a newly arrived disc,
so a different disc that cannot be read is still reported rather than ignored.

The two readings that establish **Superseded** are taken 5 seconds apart.

## Other identifiers

Other services know an audio disc by identifiers of their own, all worked out
from the table of contents. They are shown to the person and used in no request
the app makes. Positions are sectors from the start of the disc.

- **FreeDB / CDDB**: over every track, data tracks included, the sum of the
  decimal digits of each track's start in whole seconds (position / 75 + 2),
  modulo 255, in the top byte; the whole seconds from the first track's start to
  the last lead-out in the next two; the track count in the low byte. Eight hex
  digits.
- **AccurateRip**: the audio track count in three digits; the sum of the audio
  track positions and the last lead-out; the sum of each audio position (at
  least 1) times its place among the audio tracks, and of the lead-out times one
  more than the last place; then the FreeDB ID. The sums are 32-bit, in eight hex
  digits, joined with `-`.
- **CUETools TOC ID**: SHA-1 over the positions of the second and later audio
  tracks and the end of the last audio track, each relative to the first audio
  track's start as eight upper-case hex digits, padded with zeros to 100 such
  fields; in base64 with `.`, `_` and `-`.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Deciding the disc kind | Each handler inspects a neutral description | One central function with a branch per kind | A central function must be edited for every new kind and is where kinds get entangled. |
| Inspect may not touch the drive | Decide from the description only | Let handlers probe the disc themselves | Keeps detection testable from a saved report, and guarantees a report holds everything detection used. |
| Multiple claims | All claiming handlers run, in order | First claim wins | Discs with both audio tracks and audio files exist; dropping either half loses music. |
| Identity of audio CDs | MusicBrainz disc ID | Hash of raw TOC bytes | The same value is needed for the online lookup, and it is stable across drives, whereas raw bytes can differ in padding. |
| Identity of file discs | Hash of serial, label and audio-file list | Volume serial alone | Burned discs made from the same image or by the same tool can share serial numbers. |
| File listing cap | 5,000 entries | Unlimited | Bounds memory and report size on archive discs; far above any music disc. |
| Hidden audio before track 1 | Not ripped | Detect and rip the pregap | Rare, and drives differ in whether they can read it. Recorded as a known gap. |

## Open Questions & Future Decisions

### Deferred
1. Whether audio hidden in the pregap of track 1 should become a handler
   feature.

## References

- `docs/high-level-design.md`
- `docs/intent/drive-access/drive-access-design.md`
- MusicBrainz disc ID calculation: https://musicbrainz.org/doc/Disc_ID_Calculation
