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

Audio is read in chunks of 26 sectors, one place at a time.

A disc is worked in four stages. Each stage goes in track order and covers only
what still needs it, so a clean disc that the database knows is done after the
first.

| Stage | What is read | Ends with |
|---|---|---|
| 1. First read | Every track once | Every track has a version; proven tracks are done |
| 2. Second read | Every unproven track again | Every spot is known |
| 3. Rounds | Each unsettled spot, one re-read per round | Every spot settled or voted |
| 4. Finish | Nothing | Last repair try, files brought up to date |

Disc repair is tried after stage 2, after each round and at the finish. When it
succeeds its corrections are applied to the working audio, every track it covers
is proven, and no more is read for them. It is also tried after stage 1 where
the first read left audio unreadable or skipped, since that is known damage which
repair may make needless to read again.

When a try ends too damaged with attempts, each track an attempt changes keeps,
beside its as-read clips, the audio of every changed place with 5 seconds
either side, as read and as each attempt makes it, and the attempt's words. A
later try that repairs the disc or brings attempts of its own replaces them.
Once the disc's reading has ended, the person may choose an attempt for a track
after hearing it: its words are written into the track's audio, decoded from
its FLAC where the working audio is gone, and its files are made again. The
track keeps its regions and verdict, so its files stay marked as damaged and it
never counts as matching. Going back to as read writes the as-read words back.

Where every unproven track's two reads agree and none has a spot or a region,
there is nothing to mend and no repair is tried, whether or not the tracks match
another rip: many discs have none to match, or one.

A track proven after stage 1 is not read again, except for the parts of the
first and last tracks that the database's checksums do not cover (the first 10
sectors of the disc's audio and the last 10 to 19), which get a second read like
any unproven audio.

**First read.** An unreadable chunk gets one more attempt after a read
elsewhere, and no sector-by-sector attempts; if that fails it is stored as
silence and left as a spot. The slow-failure and repeated-drop skips apply, and
what they skip is a spot.

**Second read.** Read each unproven track start to end, comparing each chunk
with what is stored. A chunk that differs becomes a spot; nothing is re-read
yet. Spots left by the first read are attempted again here, under the retry
rules below. How far a track's second read has got, and its stretches not agreed yet,
go out with every stage report and are kept in the track's record at each save.

**Rounds.** A round visits each unsettled spot once, in disc order, and reads it
once. Between two reads of one chunk at least 2 MB is read from elsewhere, which
neighbouring spots usually supply. A spot settles when two reads are identical
(three for a hard-to-read chunk); the agreed bytes replace the stored chunk.
After 8 rounds a spot that never settled is built by vote: for each sample, the
value most of its reads agree on, the drive's wrong guesses tending to differ
from read to read while correct data repeats; where no value leads, the most
recent read's. It is recorded as a **disagreement region** with the number of
reads voted on, and stays flagged, a vote being a better guess and not a
confirmed read.

A drive reading damaged audio gets it right more often when it comes to the
spot already reading than when asked for the spot alone. So the re-read of a spot
whose reads differ is preceded by a **run-up**, a read of the sectors leading to
it, and followed by a short read past its end. Their lengths change from one
re-read to the next, so the drive does not meet the spot the same way each time.
The spot is still asked for by itself, and only its audio is kept.

The extra reads are not made where the drive has had real difficulty: a spot that
has been answered unreadable, was hard to read, is set aside, or whose extra
reads once failed is read alone, and a run-up never reaches into unreadable,
skipped or drop-prone audio. A place that stalls the drive is asked for no more
than it has to be.

A later read never makes stored audio worse. If a chunk cannot be read at all
after the first read, or has to be skipped because of repeated drops, what is
stored is kept and the chunk is recorded as an **unchecked region**.

Two whole reads, rather than reading each chunk twice in a row, are what make
the comparison meaningful: a drive asked for the same sectors twice in
succession answers from its cache.

A spot whose own re-read drops the drive, or fails only after a long wait, is set
aside. The other spots have all their rounds first, and the set-aside ones then
have theirs, so one place the drive cannot cope with does not hold up everything
that can still be read.

Between two reads of the same spot at least 2 MB comes off the disc, so that the
second cannot be the drive's cache of the first. Whatever has been read since
counts, so a spot the second read went on well past is re-read straight away, and
reading elsewhere is needed only for spots read a moment ago. A spot carried
over a restart counts as read just as the reading began, so 2 MB is read once
and not for each such spot.

**With Verify off:** stage 1, then repair, then rounds for unread audio only.
With no second read nothing confirms the reads, so repair is tried.
An unproven track read this way is marked **not checked**, which is shown
differently from both a checked track and a flagged one.

**Stopping early.** After stage 1 the person can end the disc's reading. Every
track keeps the version it has, unsettled spots are voted from the reads made so
far, and those tracks are flagged.

**In stages 2 and 3, and for unread audio with Verify off**, a chunk the drive
reports as `Unreadable` is retried up to 8 times in all, with the same
cache-defeating read between attempts, then one sector at a time, twice per
sector; sectors that still fail stay silent and are recorded as an **unreadable
region**.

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
  up: silence and an unreadable region in the first read; the first read's audio
  kept and an unchecked region in the second read.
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
- **What counts as two agreeing reads.** The stored first-read copy, the
  second-read read and each re-read are all reads of the chunk. Any two that are
  identical settle it; they need not be consecutive.
- **Trouble in the second read.** A chunk the first read read successfully but
  the second cannot read is retried 8 times and then left as the first read
  stored it, as one unchecked region covering the chunk; it is not broken down
  sector by sector, because nothing would be gained. Sectors the first read had
  to store as silence are attempted again in the second read, and the silence is
  replaced only if two identical reads of them are obtained.
- **When the read elsewhere fails.** If it fails as a drop, it is a drop. If it
  fails as unreadable, another place is tried, up to three. Three unreadable
  places in a row means the drive is reading nothing at the moment, and that is
  handled as a drop at the position being retried, which the repeated-drop rule
  then bounds.

### The drive's own retries

Settings may name a limit on the drive's own read retries (none by default). Each reading of a disc then asks Drive access for it before the first read, asks again when the disc is back after a drop, since a drive that reconnected has forgotten it, and gives the drive its count back however the reading ends. A drive that does not take the limit is read as it is.

The limit covers the whole reading, the first read included, which is where the long waits first show. Little is given up by it: whatever the drive abandons the pipeline asks for again, after a read elsewhere, as often as its own rules say.

While a limit is in force, a failure that takes 3 seconds or longer is a slow failure. A drive that retries little and still takes that long is in real trouble, and without the shorter figure its failures would count as quick ones and draw the full eight retries and the sector-by-sector attempts.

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

## Saving files early

A track is encoded and placed as soon as stage 1 has read it, proven or not. An
unproven track's files are marked as still being checked. When its audio changes
(a spot settled, a vote, a repair) it is encoded and placed again, once, at the
end of the stage that changed it, replacing the earlier files.

A disc's working audio is kept until its reading ends, since repair works on the
whole disc at once. It is at most about 850 MB, and audio kept only for repair
does not count towards the backlog limit.

Before a repair's corrections are applied, each place to be changed is saved as
read, with five seconds either side, so the person can hear both. These clips are
kept until the disc is ripped again. Forgetting a disc whose reading has not
ended keeps the files already saved and flags those not yet settled.

## Checkpoints

Every 5 seconds while reading, and whenever a region is recorded, the pipeline:

1. flushes the `.pcm` file to disk;
2. writes the checkpoint: the disc's stage and round, the track and next sector
   to read, regions and spots so far, the drop count per position, whether speed
   was reduced.

The distinct reads of each unsettled spot are kept in a file beside the track's
audio, so that rounds and votes carry across a restart.

On resume:

- **In stage 1**, the `.pcm` file is truncated to the checkpointed
  position and reading continues from there.
- **In stage 2 or a round**, the `.pcm` file keeps its full length and work
  continues from the checkpointed position. A chunk that was being replaced when
  the interruption happened is simply compared again; the stored copy counts as
  no more than one of the reads.
- **A repair** interrupted while being applied is worked out again from the
  audio as it stands, which gives the corrections still to make.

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
region is recorded, and reading continues after it. In the first read the
skipped audio is stored as silence and recorded as an unreadable region; in the
second read the first read's audio is kept and recorded as an unchecked region.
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
- **Flagged tracks again:** always read with two reads, whatever the Verify
  setting. The candidate replaces the existing files only if the total length of
  its flagged regions is less; otherwise it is discarded.

A re-read rides through drops like any read, but it is not carried across the
app closing, another disc taking its place, the drive giving up, or the presence
guard being cancelled: candidates not yet used are deleted and the existing files stand.

Where the database has repair data for the disc and a re-read track is still
unproven, the other tracks are read once into working audio and repair is tried.
A repaired candidate replaces the existing files like any better read.

## Jumping ahead and skipping a song

Some damage costs hours and yields nothing the person wants to wait for. While a
track is being read, in either pass, a round or a re-read, the person can have
the reading **jump** 5 seconds ahead in that track, or **skip** the rest of it.
Only the track being read can be named.

**When it acts.** A read already handed to the drive is let finish: a request
cannot be withdrawn safely. The request is acted on before the next one is made,
including a retry or a read elsewhere. While the drive is being waited for, it is
held and acted on when the drive answers. Jumps asked for while one is waiting
add up. A request not yet acted on is forgotten when the app closes.

**What a jump leaves.**

| Where the reading is | The 5 seconds | The rest of the track |
|---|---|---|
| First read | Silence, recorded unreadable | Read as usual |
| Second read | First read's audio kept, recorded unchecked | Read as usual |
| A round, at a spot | Unsettled spots starting in them are given up: voted where 3 or more reads were made, else kept and recorded unchecked | Settled as usual |

The 5 seconds are counted from the chunk in hand, or the spot being re-read, and
never run past the track. Regions so recorded are marked as stalled, so that a
deep read can ask for them again. No later pass of this reading asks for them,
whether second read, retry of silence or read after cleaning.

**What a skip leaves.** A skip in the first read is a jump over everything not yet
read: the track is saved with what was read and silence after it, and it gets no
second read. A track of which nothing at all was read is unreadable and has no
file, as ever. A skip in the second read or a round keeps the audio there is,
passes over the 5 seconds it was at as a jump does, gives up the track's
unsettled spots, and reads no more of it. The audio that simply had no second
read is left not checked, not flagged: nothing suggests it is wrong.

Either way the other tracks are read in full, and the disc completes and ejects
as usual. Repair may still fill what was passed over, since it asks nothing of
the drive for this track.

**With an earlier copy.**

- A track being read afresh after cleaning, skipped: the earlier read is taken up
  wherever it lost less audio, and the track is read no more.
- A track of a finished disc being read again, skipped: the reading of it ends
  and its files and record stay as they were.
- A track being read again in which a jump was made replaces the files only if it
  ends with no more flagged audio than the track had.

A track the person has skipped or jumped within is not counted toward asking for
the disc to be cleaned, and is not read again after it.

## Encoding

When a track's reading is complete it becomes an encode job. Jobs run on a pool
of background workers sized to half the machine's logical processor count
(minimum one), under the limits of `../heavy-work/heavy-work-design.md`. A job:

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

Besides progress, the pipeline reports the moments of reading a person watching would want to know about, as structured activities rather than text: a pass of a track starting, the two reads differing at a spot, that spot settling after so many re-reads or being recorded as a disagreement, a spot that cannot be read being retried and then recorded as unreadable or unchecked, and the drive accepting a lower speed. Each carries the track number and, where it concerns a spot, its position in sectors from the start of the track. The log keeps its own fuller wording; activities exist for the window.

## Comparing after a restart

A finished track is compared while the next one is read, so the drive does not fall idle between tracks. The track is saved first, unchecked, and the comparison only reads: the checkpoints belong to the reading alone, and a verdict goes into the disc record as a change to that one track, which the record makes one at a time. Comparisons are made one after another. A track counts as unchecked until its verdict is recorded, so one cut short by a close, an eject or a crash is simply made again.

Three things keep the two from disturbing each other. The first sectors of the next track, which the comparison needs, are read before that track is begun and kept in memory, because its own reading takes over the file they came in. Every comparison is finished before the first read is taken as ended, so what to read again, whether to ask for cleaning and whether to repair are decided with all verdicts in. And a verdict on audio that has since changed is dropped. A track read afresh after cleaning is the exception: whether its new read or the earlier one is kept depends on the verdict, so the next track waits for it.

The working files are looked in once for each run of sectors they hold, since asking for each sector of a track costs a second or more.

A disc can finish reading before the rip database has answered, or the app can close first. When the app starts, such a disc is looked up where comparing was on for it, every track has been read, and a track without a verdict still has its working audio. The disc need not be in the drive, and the request carries only its track layout.

## Hard-to-read regions

A chunk the drive first reported unreadable and then delivered was got with difficulty, and audio got with difficulty deserves more suspicion than audio that came at once. The first read records each such chunk on the track as a hard-to-read region. In the second read a chunk overlapping one must show three identical reads, not two, before it is accepted, re-reading as for a disagreement; where three never agree it is settled by vote and flagged like any other. The regions are kept in the disc record with the others, so the person can see where the disc was hard going.

## Reading one track again

A person who hears a fault in one track can have that track alone read again, from the start and under the present rules, whether or not it was flagged. The files already in the library stay until the new ones are placed, so nothing is lost if the read is interrupted, and a read that gets nothing at all leaves the track as it was.

## Stalls

A stall costs about half a minute and works the drive hard, so the rounds hold each spot to two, and give up a patch of 2 to 5 seconds of audio where three lie close together. A given-up part can be read deeply by hand, which reads it alone and past those limits. See `decisions/stalling-spots.md`.

## Recovered regions

A spot where the two reads differed and re-reading then produced two identical reads ended well, so it is not flagged; but it is where the disc was hard to read, and the person may want to see that. The pipeline records each such chunk on the track in the disc record as a recovered region, beside the flagged regions, and clears them when the track is read afresh.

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

## Trying a repair again

A finished disc with unproven tracks can have repair tried again without being
in the drive: the database may have gained entries or repair data since, and
disc repair may have become able to do more. Everything it needs is at hand.
The lookup is made afresh from the disc's table of contents, and the audio is
the saved FLAC files, which hold the working audio exactly. Each is decoded into
a copy in the disc's working folder, a chosen attempt's words are written back
as read in that copy, and disc repair is given the whole disc as in a read. The
try reports its step as it goes, reading back the files and then repairing, and
its answer carries how close disc repair came and whether the card did the
arithmetic.

The try needs every audio track. It is not made, and the reason is given, where
the disc was saved as MP3 only, a FLAC cannot be found, a track has no audio,
some file of the disc is still to be saved, or the disc is being read.

Repaired audio is held to the same proof and applied the same way as during a
read: each changed place is kept as read, the corrections are written into the
copy, the copy becomes the track's working audio and its files are made again.
Every track is then proven, so regions, ratings, "sounds fine", attempts and a
chosen attempt, which all describe the old audio, are cleared. A try that
proves nothing changes no file and lifts no damage label. It may bring
attempts, kept as during a read, except while a track has a chosen attempt:
its words are what Go back to as read writes, so the kept attempts then stay as
they are.

A reading of the disc that starts during a try stops the try first. Once
corrections are being applied they are finished.

## A best guess for a part

Where repair cannot prove a track, the person may still prefer a smoother guess
to what the drive gave for a part of it. A best guess changes only the samples
of the part that stand out from the music around them, and nothing else of the
track.

A sample stands out when both the forward and the backward prediction of it, by
a 32nd-order model fitted to the music either side, miss it by more than eight
times the typical miss of the quieter nine tenths of its stretch of 2048
samples; five times for a part the person marked, since they have heard
something there. Each such sample and its neighbour either side are refilled by
least-squares interpolation from that model, fitted on 1024 samples either side,
in runs of at most 64 samples, each channel on its own. The guess is worked out
from the part as read, so putting it in again gives the same audio.

The guess is written into the track's audio the way an attempt is, decoded from
the FLAC where the working audio is gone, and the track's files are made again.
Its words, each with its value as read and as guessed, are kept in a file of the
disc's working folder and the part is recorded on the track in the disc record,
so going back to as read writes exactly the as-read values back and makes the
files again. A clip of the part as read, with 5 seconds either side, is kept
beside the words so the two can be compared by ear. A part where nothing stands
out changes nothing and is not recorded. A guess is never proof: the track keeps its regions, verdict and
damage label.

A guess and a chosen attempt both rewrite samples and both undo by writing
as-read values, so a track has only one kind at a time: no guess is put in while
an attempt is chosen, and no attempt is chosen while a guess is in. Trying a
repair again writes each guess's words back as read in its copy, as it does a
chosen attempt's, so the repair data is checked against the audio as read; a
try that proves the track clears its guesses with everything else. Reading a
track afresh drops its guesses.

### The AI guess

Beside the best guess the person may ask for an **AI guess**: the same samples
that stand out are refilled, but runs of up to 8 wrong samples are filled by a
small network that has learnt this disc's own sound, and longer runs by the
interpolation of the best guess. Judging which sounds better is left to the
person's ear; the two often differ only slightly.

The network learns from the disc's tracks that match other rips, since only
their audio is known to be right. From up to four of them, decoded from their
FLAC, it takes up to a minute each from the middle of the track, and learns to
give a run of 1 to 8 samples from the 32 samples either side, each channel on
its own: two hidden layers of 256, trained for 20,000 steps of 64 examples with
Adam, on the processor. What it learns is how this disc's music departs from a
straight line across a gap, scaled by the loudness around it. Learning takes
under a minute on a desktop processor, runs only when the person first asks for an AI guess on the disc,
reports how far it has got, can be stopped, and is kept in the disc's guess
folder so later AI guesses on the disc are quick. A disc with no track that
matches other rips has nothing to learn from and offers no AI guess.

An AI guess is put in, kept, taken out and dropped exactly as a best guess is,
and its record says which kind it is. A part holds one guess at a time: asking
for the other kind takes the one in out first.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Order of work | Whole disc once, then second reads, then re-reads in rounds | Finish each track before the next | Every track gets a version early, proven tracks cost one read, the amount of trouble is known, and repair can spare most re-reading. |
| Comparing a finished track | While the next track is read, with every verdict in before the first read ends | Before the next track starts | Waiting idles the drive for a fifth of a second or more a track. During the first read nothing changes a finished track, so its working audio can be compared as it lies, without a copy. |
| Re-reading spots | One read per spot per round | All 8 at one spot before moving on | Repair is tried between rounds, so easy spots are not held behind hard ones, and neighbouring spots defeat the cache for each other. |
| Coming at a differing spot | A run-up of varying length before the spot and a short read past it | Ask for the spot alone each time; read one long stretch and cut the spot out | A run-up gives fewer wrong samples than asking alone, for a fraction of a second a read. Keeping the spot's own request unchanged leaves what a failure or a slow answer means unchanged. Damage that hangs the drive is left alone, as nothing shows a run-up is safe there. |
| Catching concealed errors | Two full passes compared | Read each chunk twice in succession; C2 error pointers; online checksum databases | Successive reads hit the drive cache. C2 is inconsistently supported. Checksum databases need per-drive offset calibration and say nothing about discs they do not list. |
| Settling a disagreement | Accept any two identical reads out of up to 8 | Majority vote over a fixed number of reads on every damaged chunk; give up at once | Two identical reads of damaged data are unlikely to both be wrong; voting first would cost more reads on every damaged chunk. |
| A chunk whose reads never agree | Vote sample by sample over the reads already made | Keep the most recent read; fewer re-reads in a badly damaged stretch | The reads are already paid for, and a per-sample vote recovers audio no whole read got right. Cutting re-reads would trade certainty for speed, against *Intact audio over speed*. |
| Acting on a jump or skip while the drive is busy | Let the read in hand finish | Cancel the request in the drive | A cancelled request can leave the drive or its driver hung, which costs far more than the under a minute saved. |
| Audio a skip leaves without a second read | Not checked, not flagged | Flag the whole remainder | The first read delivered it without complaint; flagging it would label a good song as damaged. |
| Unreadable audio | Replace with silence, keep length, flag | Drop the samples; fail the track | Keeping length keeps the rest of the track in time; failing would lose a mostly good track. |
| A spot the drive takes long to give up on | After a failure that took 10 s or longer: one more attempt, then give the chunk up; skip ahead in doubling steps while it continues | Keep the full eight retries and sector-by-sector attempts; a time limit per track | Full retries cost about half an hour per third of a second of audio, which stalls the stack for no realistic gain. A per-track limit would abandon the good audio after the damage. Given-up audio stays flagged and can be tried again later. |
| Where audio goes first | Raw file on local disk | Straight to the encoder; to the save drive | A raw file has a resume point at every sample, and is unaffected by either removable drive dropping. |
| Read order | One track at a time, in order | Several tracks at once | One laser: concurrent reads only add seeking, which is slower and harder on damaged discs. |
| Encoding | Background pool, independent of reading | Encode before reading the next track | Encoding is processor work; running it alongside reading shortens each disc's time in the drive. |
| FLAC check | Decode and compare before deleting the raw audio | Trust the encoder | The FLAC is the master copy; confirming it costs little and the raw audio is gone afterwards. |
| FLAC encoder | A managed .NET library (candidate: `CUETools.Codecs.FLAKE`), accepted only if it passes the decode-and-compare test on real tracks | Bundling the reference `libFLAC` native library | Managed code keeps the app a single folder with no native build variants. The reference library is the fallback. |
| MP3 encoder | LAME through `NAudio.Lame` | Windows Media Foundation's MP3 encoder | LAME's output quality at 320 kbps is the accepted reference, and it ships inside the package. |
| What a best guess changes | Only samples that stand out, refilled from the music either side | Refill the whole part | Refilling a whole part smears seconds of real music, and least-squares interpolation over a long gap is unsound. |
| The AI guess | Offered beside the best guess, from a small network learnt on the disc's verified tracks | Leave it out; a large pretrained music model | Measured on single wrong samples it misses by more than interpolation, but the person judges by ear and asked for it. A pretrained generative model writes new music rather than the disc's, and needs gigabytes installed. |
| Where the AI guess learns | On the processor, when first asked, kept per disc | During the rip; on the graphics card; one model for every disc | Learning while reading would slow the drive. Under a minute on the processor is short enough without adding a graphics path. Each disc's sound differs, and its verified tracks are the only audio known to be right. |
| Undoing a guess | Keep every changed word with its value as read | Keep a copy of the part as read; decode the old FLAC | The words restore the as-read audio exactly and take little room, as attempts already do. |
| Stubborn drops | Skip forward in doubling steps after 3 drops in one place | Retry forever; abandon the disc | Forever blocks the stack on one disc; abandoning loses the readable remainder. |

## Open Questions & Future Decisions

### Deferred
1. Whether the backlog limits (4 GB, 2 GB) should be settings.
2. Giving up on spots at the same angle as a known scratch, once logged sectors
   from a scratched disc show that the angles line up. See
   `decisions/stalling-spots.md`.

## References

- `docs/high-level-design.md`
- `docs/intent/drive-access/drive-access-design.md`
- `docs/intent/disc-handlers/disc-handlers-design.md` (presence guard)
- `docs/intent/library/library-design.md`
- `docs/intent/naming/naming-design.md`

## Asking for a dirty disc to be cleaned

A smudge costs hours of re-reading that a cloth saves, so a damaged disc is asked
to be cleaned, once. Damaged means audio that would not read, or two or more
tracks differing from other rips beside tracks that match: one odd track, a disc
the database does not know, or a pressing where nothing matches says nothing
about dirt.

The request comes when the first read has been through every track, so that each
has a saved version, and before repair and the second read. A first read that is
already struggling offers it at once: three bad places, ten seconds of lost
audio or three drop-outs, so that a single bad spot does not. The offer leaves
reading going. Turning it down answers the request; ignoring it does not, and
the disc is still set aside when the first read ends.

Setting aside stops the reading where it is, like closing the app. Each damaged
track's audio and checkpoint are put by, and it is read from the start when the
disc is back, so that reads of the dirty disc do not vote against clean ones.
If the new read matches no other rip and lost more audio than the old, the old
one is taken up again. Other tracks carry on from their checkpoints.

The save of a damaged track may still be under way when the disc is back. The
track is not read until that save has finished, since a save finishing during the
new read would record the track as saved and the new audio would never be. A save
waiting for the save folder is let go instead, and the new read is saved in its
place.
