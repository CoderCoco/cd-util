---
parent: high-level-design
prefix: RIP
---

# Rip Pipeline

## Context and Design Philosophy

The rip pipeline turns the audio tracks of a CD into finished MP3 and FLAC
files. It is built around one idea: the only thing a disc should ever wait on is
the drive. Reading captures raw audio into working files on local disk; encoding
happens afterwards on background workers and may finish after the disc has been
ejected.

Its second concern is honesty about the audio. Drives conceal damage, and USB
drives drop off the bus under stress. The pipeline assumes both will happen and
makes neither able to produce a silently wrong file or lose more than a few
seconds of work.

## Working files

Per disc, under the app's local data folder: `work\<disc identity>\`.

| File | Content |
|---|---|
| `trackNN.pcm` | Raw audio exactly as read: 16-bit little-endian stereo, 44.1 kHz, no header |
| `trackNN.state` | The track's checkpoint (below), replaced atomically |

A track's working files are deleted only after both of its output files are in
the library. A disc's folder is deleted when it is empty.

## Reading a track

Tracks are read one at a time, in track order, in chunks of 26 sectors.

**With Verify on (the default):**

1. **First pass.** Read the track start to end, appending to the `.pcm` file.
2. **Second pass.** Read the track start to end again, comparing each chunk
   with what the first pass stored.
3. **Settle disagreements.** For each chunk where the passes differ, re-read it
   until any two reads of that chunk are byte-identical, up to 8 re-reads. The
   agreed bytes replace the stored chunk. Before each re-read the pipeline
   reads at least 2 MB from elsewhere on the disc, so the drive's cache cannot
   hand back the previous answer.
4. A chunk that never produces two identical reads is built by vote: for each
   sample, the value most of its reads agree on, the drive's wrong guesses
   tending to differ from read to read while correct data repeats; where no
   value leads, the most recent read's. It is recorded as a **disagreement
   region** with the number of reads voted on, and stays flagged, a vote being
   a better guess and not a confirmed read.

The second pass never makes stored audio worse. If a chunk cannot be read at all
during the second pass, or has to be skipped because of repeated drops, what the
first pass stored is kept and the chunk is recorded as an **unchecked region**.

Two whole passes, rather than reading each chunk twice in a row, are what make
the comparison meaningful: a drive asked for the same sectors twice in
succession answers from its cache.

**With Verify off:** one pass only. Every track read this way is marked **not
checked**, which is shown differently from both a checked track and a flagged
one.

**In either mode**, a chunk the drive reports as `Unreadable` during the first
pass is retried up to 8 times, with the same cache-defeating read between
attempts. If it still fails, the chunk is retried one sector at a time, twice
per sector; sectors that still fail are stored as silence of the same length,
so the track's timing is preserved, and recorded as an **unreadable region**.

The cache-defeating read is taken from a part of the disc already read
successfully where there is one. It doubles as proof that the drive is working:
audio is only ever declared unreadable when a read elsewhere has succeeded since
the failure. If the read elsewhere fails too, the situation is treated as a
drop, not as damage at this spot.

**Slow failures.** A drive facing a badly damaged spot can take most of a
minute to give up on a single read. Retrying such a chunk eight times and then
sector by sector would hold one third of a second of audio for half an hour, and
a scratch crosses many chunks. So an `Unreadable` result that took 10 seconds or
longer to come back is a **slow failure**, and it shortens what follows:

- The chunk gets one more attempt, after the usual read elsewhere, and no
  sector-by-sector attempts. If that attempt fails too, the whole chunk is given
  up: silence and an unreadable region in the first pass; the first pass's audio
  kept and an unchecked region in the second pass.
- When two chunks in a row are given up this way, the damage is taken to
  continue: the pipeline skips the next 1 second of audio without reading it,
  treating it exactly as a given-up chunk. If the first chunk after a skip is
  given up as well, it skips again, twice as far each time, up to 30 seconds at
  once. Ten seconds of audio read with no slow failure sets the next skip back
  to 1 second.

The one further attempt is exactly one, whatever came before it, and the chunk
is given up when it fails, quickly or slowly. The count of chunks given up in a
row and the current skip length belong to the track: they start afresh with
each track, are kept in its checkpoint so that a drop or a restart in the
middle of a damaged stretch does not begin again at 1 second, and are separate
from the skipping done for repeated drops. A skip made before 10 seconds of
audio have gone by without a slow failure is always twice the last one.

A given-up chunk and a skipped stretch are ordinary unreadable or unchecked
regions, so the track is flagged and Try those again reads them afresh. The
drive answering quickly that a chunk is unreadable is not a slow failure and
keeps the full eight retries.

A track with any disagreement, unchecked or unreadable region is **flagged**.
Each region is recorded with its kind, start and length in the track, to be
shown as a time.

A track in which anything at all was read produces files, however much of it is
flagged. Only a track with no readable sector whatever is marked **unreadable**
and produces nothing, since a file of pure silence helps no one.

### Details that fix the outcome

- **Verify mode is per disc.** The mode stored in the disc record is used for
  every track of the disc, whatever the setting is changed to later, so one disc
  never mixes checked and unchecked tracks and a resumed track continues as it
  began.
- **What counts as two agreeing reads.** The stored first-pass copy, the
  second-pass read and each re-read are all reads of the chunk. Any two that are
  identical settle it; they need not be consecutive.
- **Trouble in the second pass.** A chunk the first pass read successfully but
  the second cannot read is retried 8 times and then left as the first pass
  stored it, as one unchecked region covering the chunk; it is not broken down
  sector by sector, because nothing would be gained. Sectors the first pass had
  to store as silence are attempted again in the second pass, and the silence is
  replaced only if two identical reads of them are obtained.
- **When the read elsewhere fails.** If it fails as a drop, it is a drop. If it
  fails as unreadable, another place is tried, up to three. Three unreadable
  places in a row means the drive is reading nothing at the moment, and that is
  handled as a drop at the position being retried, which the repeated-drop rule
  then bounds.

### Slowing down

Damage on a disc is usually local, so speed follows the reading instead of
being given up for the whole disc. There are three levels: the drive's own
speed, 8x and 4x. Each pass of each track starts at the drive's own speed. A
drop, disagreement or unreadable chunk steps the level down one; thirty
seconds of audio read cleanly steps it back up one. A damaged chunk is always
re-read or retried at 4x, whatever the level, because that is where slow and
steady helps most. The thirty-second wait keeps the drive from changing speed
constantly on a disc with scattered damage, each change costing it seconds.
If the drive refuses a level, reading continues at its own speed.

## Checkpoints

Every 5 seconds while reading, and whenever a region is recorded, the pipeline:

1. flushes the `.pcm` file to disk;
2. writes the checkpoint: which pass, the next sector to read, regions recorded
   so far, the drop count per position, whether speed was reduced.

On resume:

- **In the first pass**, the `.pcm` file is truncated to the checkpointed
  position and reading continues from there.
- **In the second pass or while settling**, the `.pcm` file keeps its full
  length and comparison continues from the checkpointed position. Chunks before
  that position are settled and are not revisited. A chunk at or after it is
  compared afresh, so a chunk that was being replaced when the interruption
  happened is simply compared and settled again; the stored copy counts as no
  more than one of the reads.

At most 5 seconds of reading is ever repeated.

## Drops

A drop (`DriveGone`, `MediaGone` or `Unresponsive`) is not a read error. It
never counts toward the retry limits above and never flags a track by itself.

On a drop the pipeline checkpoints immediately, reports what it is waiting for,
and calls the presence guard. On **Returned** it continues from the checkpoint.
On **Superseded**, **Cancelled** or **Gave up** it stops with everything saved.

**Repeated drops at one place.** The disc's audio is divided into fixed
10-second stretches, and the pipeline counts drops per stretch. When 3 drops
have occurred in one stretch or split between it and a neighbouring one, the
position being read is treated as unreadable: 1 second of audio is skipped, a
region is recorded, and reading continues after it. In the first pass the
skipped audio is stored as silence and recorded as an unreadable region; in the
second pass the first pass's audio is kept and recorded as an unchecked region.
Each further drop before 10 seconds of audio have been read cleanly doubles the
amount skipped (2, 4, 8 … seconds), so a long damaged stretch is crossed in a
bounded number of attempts. After 10 seconds read cleanly, the amount returns to
1 second.

Stretches are measured from the start of the disc, not of the track. Their drop
counts are part of the checkpoint, so they survive a restart, and are set back
to zero when a skip is made there. Once a skip has been made, each single
further drop before 10 clean seconds triggers the next, doubled skip at once. A
skip never runs past the end of the track being read. A region recorded for
skipped audio is marked as such, in addition to its kind.

If writing the working files themselves fails for a reason other than low space,
reading of the disc stops with its checkpoint kept; that is an error the handler
cannot continue past.

## Starting a disc that already has a record

Tracks already read, placed or unreadable are not read again; a track that was
being read continues from its checkpoint.

## Reading a disc again

Two actions re-read audio that already has library files: ripping the whole disc
again, and trying only the flagged tracks again. In both, each track is read
into a separate candidate working file, and the existing library files and
recorded regions are left alone until a replacement is decided.

- **Whole disc again:** each track's files are replaced once its candidate has
  been encoded and placed.
- **Flagged tracks again:** always read with two passes, whatever the Verify
  setting. The candidate replaces the existing files only if the total length of
  its flagged regions is less; otherwise it is discarded.

A re-read rides through drops like any read, but it is not carried across the
app closing, another disc taking its place, the drive giving up, or the presence
guard being cancelled: candidates not yet used are deleted and the existing files stand.

## Encoding

When a track's reading is complete it becomes an encode job. Jobs run on a pool
of background workers sized to the machine's processor count minus one (minimum
one). A job:

1. encodes the `.pcm` to FLAC and to MP3 (320 kbps constant bitrate), each into
   a local temporary file;
2. decodes the FLAC and confirms it reproduces the `.pcm` exactly; a mismatch
   fails the job;
3. asks Naming to write tags and cover into both;
4. asks Library to place both files;
5. marks the track placed in the disc record and deletes its working files.

Jobs are derived from the disc record, not held only in memory: on start, every
track recorded as read but not placed is queued again. A job that cannot place
its files because the save drive is gone or full waits and retries when that
changes; waiting is not a failure. For any other failure the step that failed is
retried twice, then the track is marked failed; its `.pcm` is kept so the track
can be tried again later without the disc. Failed tracks are not queued again at
start; they wait for the person to ask. If one of the two files had already been
placed it stays in the library, and trying again produces only the missing one.

Tags and destination are taken from the disc's naming result at the moment of
placement, inside the same one-at-a-time sequence Library uses for that disc. A
track encoded under the placeholder name and placed after the real name arrived
therefore gets the real name.

A disc's audio part is read when every track is read or unreadable, and complete
when every track is placed, unreadable or failed.

### Limiting the backlog

Reading pauses, with a visible reason, while either holds:

- working files that are waiting to be encoded and are able to proceed exceed
  4 GB. Audio kept for failed tracks, and audio waiting on an absent or full
  save drive, do not count, since encoding cannot reduce them;
- local free space is under 2 GB, whatever is using it.

It resumes automatically when both are back within limits.

## Milestones reported

| Milestone | When | Consumer |
|---|---|---|
| Track progress | Continuously: track, pass, percent | Window |
| Waiting for drive / for encoding | On pause and resume | Window |
| **Part read** | Last track read | Disc handlers, toward reading complete |
| Track placed | Both of a track's files are in the library | Session |
| **Part complete** | Every track placed or failed | Disc handlers, toward disc complete; Session, through the pipeline events |
| Track flagged / failed | When it happens | Session, Diagnostics |

Part complete is reported through the pipeline events whenever it happens,
whether or not a read of the disc is running, so that work finished after a
restart or a retry is still seen.

## Starting a disc over

Starting over discards everything the pipeline holds for an unfinished disc that is not yet in the library: working audio, checkpoints, queued encoding and placing, and the fact that speed was reduced. Reading then begins at track 1 at the drive's own speed. Files already placed are replaced one by one as their new versions are placed, as when a disc is read again.

## Activity reported

Besides progress, the pipeline reports the moments of reading a person watching would want to know about, as structured activities rather than text: a pass of a track starting, the two passes differing at a spot, that spot settling after so many re-reads or being recorded as a disagreement, a spot that cannot be read being retried and then recorded as unreadable or unchecked, and the drive accepting a lower speed. Each carries the track number and, where it concerns a spot, its position in sectors from the start of the track. The log keeps its own fuller wording; activities exist for the window.

## Comparing after a restart

A disc can finish reading before the rip database has answered, or the app can close first. When the app starts, such a disc is looked up where comparing was on for it, every track has been read, and a track without a verdict still has its working audio. The disc need not be in the drive, and the request carries only its track layout.

## Hard-to-read regions

A chunk the drive first reported unreadable and then delivered was got with difficulty, and audio got with difficulty deserves more suspicion than audio that came at once. The first pass records each such chunk on the track as a hard-to-read region. In the second pass a chunk overlapping one must show three identical reads, not two, before it is accepted, re-reading as for a disagreement; where three never agree it is settled by vote and flagged like any other. The regions are kept in the disc record with the others, so the person can see where the disc was hard going.

## Reading one track again

A person who hears a fault in one track can have that track alone read again, from the start and under the present rules, whether or not it was flagged. The files already in the library stay until the new ones are placed, so nothing is lost if the read is interrupted, and a read that gets nothing at all leaves the track as it was.

## Recovered regions

A spot where the two passes differed and re-reading then produced two identical reads ended well, so it is not flagged; but it is where the disc was hard to read, and the person may want to see that. The pipeline records each such chunk on the track in the disc record as a recovered region, beside the flagged regions, and clears them when the track is read afresh.

## Spots of the read under way

A track is marked flagged when its read ends, which on a badly scratched disc can be hours after the first chunk was settled by vote. So that a vote is never taken for agreement meanwhile, the pipeline records on the track in the disc record each disagreement, unchecked and unreadable region as soon as it is made, apart from the track's flagged regions. These follow the checkpoint: a read resumed after an interruption puts them back to what the checkpoint holds, and they are cleared when they become the track's flagged regions, or when the read's result is not kept. A track read from its first sector starts with none. They do not flag the track.

## Output formats

A disc's record says which of MP3 and FLAC to make for it. Encoding produces only those, the FLAC round-trip check runs only when a FLAC is made, and a track is placed once every file called for is ready. A track with only an MP3 has no lossless copy once its working audio is deleted; that is the person's choice, made in settings. When a disc is ripped again with fewer formats than before, files of the dropped format are neither replaced nor removed.

## Read speed

While an audio disc is being read, the pipeline reports how fast audio is arriving, so the person can see whether a slow disc is the drive's doing or the app's. The speed is measured, not taken from the drive: the audio sectors the drive delivered during the last 5 seconds of reading, re-reads included, divided by that time, expressed as a multiple of playback speed (75 sectors a second is 1x). Nothing is reported until one second of reading has been measured, and time spent paused is not part of the measurement.

When a disc's reading starts, the pipeline asks the drive once for two figures and reports them alongside as multiples of playback speed (176.4 kB/s is 1x), each possibly not known: the maximum for the disc now loaded, and the drive's best whatever the disc.

The reference speed is the drive's best where known, otherwise the disc's maximum. When the measured speed is under 90% of the reference, the report carries one reason, the first of these that applies:

1. the pipeline is re-reading a damaged spot;
2. the drive accepted the pipeline's request for a lower level, and that level is below the disc's maximum or the maximum is not known;
3. the disc's maximum is under 90% of the drive's best and reading is within 10% of the disc's maximum: the drive has limited its speed for this disc;
4. otherwise, the drive is choosing the speed.

Drives give no reason for their speed, so these are worked out from what the pipeline knows. The last is all it can honestly say: drives read the inner part of a disc slower than the outer part and slow themselves on discs they find hard, and report neither.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Catching concealed errors | Two full passes compared | Read each chunk twice in succession; C2 error pointers; online checksum databases | Successive reads hit the drive cache. C2 is inconsistently supported. Checksum databases need per-drive offset calibration and say nothing about discs they do not list. |
| Settling a disagreement | Accept any two identical reads out of up to 8 | Majority vote over a fixed number of reads on every damaged chunk; give up at once | Two identical reads of damaged data are unlikely to both be wrong; voting first would cost more reads on every damaged chunk. |
| A chunk whose reads never agree | Vote sample by sample over the reads already made | Keep the most recent read; fewer re-reads in a badly damaged stretch | The reads are already paid for, and a per-sample vote recovers audio no whole read got right. Cutting re-reads would trade certainty for speed, against *Intact audio over speed*. |
| Unreadable audio | Replace with silence, keep length, flag | Drop the samples; fail the track | Keeping length keeps the rest of the track in time; failing would lose a mostly good track. |
| A spot the drive takes long to give up on | After a failure that took 10 s or longer: one more attempt, then give the chunk up; skip ahead in doubling steps while it continues | Keep the full eight retries and sector-by-sector attempts; a time limit per track | Full retries cost about half an hour per third of a second of audio, which stalls the stack for no realistic gain. A per-track limit would abandon the good audio after the damage. Given-up audio stays flagged and can be tried again later. |
| Where audio goes first | Raw file on local disk | Straight to the encoder; to the save drive | A raw file has a resume point at every sample, and is unaffected by either removable drive dropping. |
| Read order | One track at a time, in order | Several tracks at once | One laser: concurrent reads only add seeking, which is slower and harder on damaged discs. |
| Encoding | Background pool, independent of reading | Encode before reading the next track | Encoding is processor work; running it alongside reading shortens each disc's time in the drive. |
| FLAC check | Decode and compare before deleting the raw audio | Trust the encoder | The FLAC is the master copy; confirming it costs little and the raw audio is gone afterwards. |
| FLAC encoder | A managed .NET library (candidate: `CUETools.Codecs.FLAKE`), accepted only if it passes the decode-and-compare test on real tracks | Bundling the reference `libFLAC` native library | Managed code keeps the app a single folder with no native build variants. The reference library is the fallback. |
| MP3 encoder | LAME through `NAudio.Lame` | Windows Media Foundation's MP3 encoder | LAME's output quality at 320 kbps is the accepted reference, and it ships inside the package. |
| Stubborn drops | Skip forward in doubling steps after 3 drops in one place | Retry forever; abandon the disc | Forever blocks the stack on one disc; abandoning loses the readable remainder. |

## Open Questions & Future Decisions

### Deferred
1. Whether the backlog limits (4 GB, 2 GB) should be settings.

## References

- `docs/high-level-design.md`
- `docs/intent/drive-access/drive-access-design.md`
- `docs/intent/disc-handlers/disc-handlers-design.md` (presence guard)
- `docs/intent/library/library-design.md`
- `docs/intent/naming/naming-design.md`
