---
parent: high-level-design
prefix: COPY
---

# File-Disc Copy

## Context and Design Philosophy

Some discs already hold finished audio files. For these there is nothing to
convert: the job is to get the files off the disc intact and put them where the
rest of the collection lives. This component copies them byte-for-byte, using
the same read-to-local-disk-first shape as the rip pipeline so that the same
guarantees hold: the disc is released as soon as it has been read, and neither
removable drive dropping can lose or corrupt anything.

It never alters a file's audio. Whether information is later added to a copied
file's tags is decided by Naming.

## What is copied

Every file in the disc description's file listing whose extension is an audio
extension, excluding `.cda` stubs, in path order. Nothing else on the disc is
read.

## Reading a file

Each file is read through Drive access and copied to a working file under
`work\<disc identity>\files\`, with a checkpoint every 5 seconds recording the
byte position. While copying, a SHA-256 of the bytes is computed. When the copy
finishes, the working file is read back and its hash compared; a mismatch
discards the working file and copies again. After 3 mismatches, a count kept in
the file's checkpoint like the drop count, the file is marked **unreadable**.

A read error on a data disc is different from one on an audio CD: data sectors
carry their own error correction, so the drive either returns correct bytes or
fails. A read classified `Unreadable` is retried 8 times. If it still fails, the
file is marked **unreadable**, its partial working file is deleted, and copying
moves on. An unreadable file is never placed in the library.

A read classified as a drop is handled as in the rip pipeline: checkpoint, wait
on the presence guard, continue from the checkpointed byte. Drops do not count
toward the 8 retries. After 3 drops while reading the same file, that file is
marked unreadable and skipped.

The backlog limits of the rip pipeline apply to these working files too, and
copying pauses between read requests, not only between files.

## What is known about each file

After a file is in working storage, its embedded information is read: artist,
album artist, album, title, track number, disc number, year, and whether it has
a cover.

A file **has names** when both album and title are present and non-blank.

## Placing a file

| File | Destination requested from Library |
|---|---|
| Has names | The format tree for its type (`MP3`, `FLAC`, or `Other`), under its album artist folder and album, named by track number and title |
| Lacks names | `Discs\<disc label>\`, keeping the disc's folder layout and the file's own name. Placed as soon as it is read; it does not wait to be named. |
| Lacks names, and its part has since been named | The album's folder in the tree for its type, under the track number and title the disc record holds for it, after Naming has written the name's fields into the working copy. This is so whether the file finishes copying a moment after the name is chosen or is placed after a restart. |

The album artist folder is `Various Artists` when the file is marked as part of
a compilation; otherwise the file's album artist; otherwise its artist;
otherwise `Unknown Artist`. A file that carries a disc number, where that number
or the disc total is greater than 1, goes in a `Disc N` folder inside the album
folder.

A placed file is recorded as checked: its copy was verified by hash regardless
of the Verify setting, which concerns audio tracks only.

Placement runs on the same background workers as encoding and follows the same
rules: retried when the save drive is gone, marked failed after repeated other
failures, working file deleted only once the file is in the library.

## Disc-level outcomes

- **Part read** when every audio file has been copied to working storage or
  marked unreadable.
- **Part complete** when every copied file is placed or has failed placement. It
  is reported through the pipeline events whenever it happens, whether or not a
  read of the disc is running; each placed file is reported there too.
- This part **needs a name** when, once it has been read, more than half of the
  files actually copied lack names. Unreadable files are not counted, since
  their information was never seen.
- When the part has been read, its naming status, `needs-name` or
  `not-applicable`, is written to the disc record.
- Starting a disc that already has a record skips files already read, placed or
  unreadable and continues a file in progress from its checkpoint. A file's drop
  count is kept in its checkpoint.
- Files that have names but are missing other information (a cover, a year) are
  passed to Naming for fill-in; that never delays placement.

## Copying a disc again

Rip again on a file disc copies each file to a separate candidate; the library
file is replaced only when the candidate has passed its hash check and been
placed; the file's item state does not change while it is copied again. Try those
again starts each unreadable file afresh with a clean drop
count. Like re-reading audio, a re-copy is not carried across the app closing,
a disc swap or the drive giving up: unused candidates are deleted and existing
files stand.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Copy route | Disc → local working file → library | Disc → library directly | Staging locally lets the disc leave as soon as it is read and isolates the copy from a save-drive drop, matching how ripped tracks behave. |
| Proving the copy | Hash while reading, re-read the working file and compare | Trust the file system | Cheap, and consistent with flagging anything not known to be intact. |
| Unreadable files | Skip entirely and report | Place the readable part | A truncated audio file looks complete in a folder listing and fails unpredictably in players. |
| Where named files go | The same artist/album trees as ripped discs | Always keep the disc's own layout | One collection organised one way is the point; the disc layout is kept only when there is nothing better to go on. |
| "Needs a name" threshold | More than half the files lack names | Any file lacks names; all lack names | A stray untagged file should not interrupt the person; a mostly untagged disc cannot be organised without them. |
| Conversion | None | Convert everything to MP3 | Re-encoding lossy files loses quality for no gain. |

## Open Questions & Future Decisions

### Deferred
1. Playlist files (`.m3u`, `.cue`) on a disc are currently ignored.

## References

- `docs/high-level-design.md`
- `docs/intent/rip-pipeline/rip-pipeline-design.md`
- `docs/intent/disc-handlers/disc-handlers-design.md`
- `docs/intent/naming/naming-design.md`
- `docs/intent/library/library-design.md`
