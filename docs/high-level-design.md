# High-Level Design: CD Ripper

## Problem

Getting a large stack of music discs onto a hard drive is slow, attention-hungry
work. Each disc needs to be read, converted, named and filed, and the tools that
do this expect a person to drive every step. Old collections make it worse:

- Discs are scratched. Drives hide damage by smoothing over it, so a rip can
  "succeed" and still contain glitches.
- A badly damaged disc can make Windows drop a USB optical drive and reconnect
  it mid-read, which ordinary rippers treat as a fatal error.
- Audio CDs carry no reliable names. Windows shows `Track01.cda` stubs of 44
  bytes that contain no audio.
- The stack is mixed: pressed audio CDs, burned discs of MP3s or other audio
  files, and discs of kinds not yet seen.
- With many discs handled in a batch, it is easy to lose track of which disc
  was which once it has left the drive.

## Approach

A single self-contained Windows desktop app that stays open while discs are fed
to it. After a one-time setup (which drive, where to save), inserting a disc is
the only action required. The app works out what kind of disc it is, copies the
music off it, names and tags the result, and signals clearly when the disc can
be swapped.

### Read the disc ourselves

The app reads audio sectors and the table of contents directly through Windows'
CD-ROM device interface rather than driving an external ripping tool. Owning the
read path is what makes the resilience, verification and diagnostics below
possible.

### Every interruption is resumable

Progress is checkpointed to the computer's own disk every few seconds. A drive
that disappears, a save drive that disappears, a crash, a power cut, or a disc
pulled out part-way all end the same way: the app waits or restarts, confirms it
has the same disc, and continues from the last checkpoint. A drive drop is never
mistaken for a scratch, and no partly written file ever appears under its final
name.

### The whole disc first

A disc is read from start to finish once before any spot is read again. Every
track then has at least a first version, the database has said which tracks are
already proven, and the app knows how much of the disc is in trouble. Effort
goes where it is still needed: a second read of the unproven tracks, a repair
from the database's repair data, and only then re-reading what is still in
doubt, a little at each spot in turn, trying the repair again after each round.

### Read in sequence, encode in parallel



An optical drive reads one place on the disc at a time, so tracks are read one
after another; asking for several at once would only make the drive seek back
and forth, which is slower and harder on a damaged disc. Encoding has no such
limit. As soon as a track has been read once it is handed to background
encoders, which produce its MP3 and FLAC while the drive carries on, and its
files are replaced if the audio is later bettered. Reading never waits for
encoding.

The disc is therefore finished with as soon as its last track is read, not when
its last file is written: it is ejected then, and the next disc can start
reading while the previous disc's remaining tracks finish encoding. Tracks
waiting to be encoded live in the working files, so they survive a restart and
do not need the disc.

### Verify what was read

Each audio track is read twice and compared; disagreements are re-read until two
reads agree. Tracks that never settle are still saved but flagged. Verification
is on by default and can be switched off for clean discs.

Where the disc is known to the CUETools Database, each track is also compared
with the checksums other people's rips of it produced. A track that matches
them is proven and needs no second read; one that differs is shown as such.
The database also holds repair data that can correct a small amount of wrong
audio. A repair counts only when the corrected audio then matches the database,
and the person can turn repair off.

### Names: local first, then online, then ask

Names come from the cheapest trustworthy source: information already on the disc
or inside its files, then an online lookup, then the person. The app applies a
name automatically only when the match is confident. Otherwise it files the disc
under a placeholder, ejects it so the label can be read, and asks, by typing or
by speech. An unanswered question never holds up the next disc.

### An assistant can ask what is going on

While the app runs, a coding assistant on the same PC can ask it what it is
doing and what it knows about its discs, so a question or a fault can be looked
into without copying logs or screenshots by hand. It is answered from what the
app already holds. It can change nothing, and it never reaches the drive.

### Disc kinds are pluggable

Each kind of disc is handled by a self-contained disc handler behind a common
shape. A disc no handler recognises produces a clear alert and a problem report
containing everything needed to write a handler for it without the physical
disc.

## Target Users

One person at a Windows PC with a USB optical drive and a few hundred music
discs of uncertain condition, feeding them in batches while doing something
else. They think in outcomes (albums that show up properly in a car stereo), not
in formats or tooling. They need to be able to walk away between discs and to
hand a problem back to a developer as a file.

## Goals

1. After setup, a disc needs zero interaction unless the app genuinely cannot
   name it.
2. Every audio CD yields, per track, an MP3, a FLAC or both as the person has
   chosen (both unless changed), carrying artist, album,
   title, track number, year, genre where one is known, and cover art, readable by
   simple players such as car stereos.
3. Discs that already hold audio files have those files copied with their audio
   untouched, organised the same way as ripped discs, with missing information
   filled in when it can be found.
4. An interrupted rip, whatever the cause, resumes without losing more than a
   few seconds of work and produces the same files as an uninterrupted one.
5. Audio the app is not sure of is always flagged; it is never presented as
   good.
6. Every finished, failed or waiting disc is signalled in a way noticeable from
   across the room, and distinguishable by sound.
7. A disc the app cannot process yields a report sufficient to add support for
   it.

## Non-Goals

- Playing music or managing a library after it is ripped.
- General tag editing. The only naming actions are choosing or supplying the
  album for a disc the app handled.
- Converting audio files found on a data disc to another format.
- Identifying music by how it sounds.
- Burning discs; video discs; defeating copy protection.
- Recovering audio a drive cannot physically read, beyond retries, slower
  reading and the CUETools Database's repair data.
- Putting a track's audio in from outside the disc, such as a bought download,
  even one that matches the disc's checksums.
- Platforms other than Windows.
- Requiring any separately installed tool or runtime component.

## Tenets

- **Intact audio over speed.** When a faster path and a more certain path
  diverge, take the certain one.
- **Keep the stack moving.** Nothing waits on the person; whatever needs their
  attention is set aside to be answered later.
- **Ask, don't guess.** When the app is unsure of a name or a match, it asks or
  leaves things as they are rather than applying a plausible answer.

## System Design

```mermaid
flowchart LR
    subgraph Hardware
        CD[Optical drive]
        SAVE[Save drive]
    end

    DRIVE[Drive access] --> CD
    DISC[Disc handlers] --> DRIVE
    RIP[Rip pipeline] --> DRIVE
    RIP --> WORK[(Working files<br/>local disk)]
    RIP --> LIB[Library]
    DISC --> RIP
    DISC --> COPY[File-disc copy]
    COPY --> LIB
    LIB --> SAVE
    NAME[Naming] --> LIB
    NAME --> MB[(MusicBrainz /<br/>Cover Art Archive)]
    RIP --> CHECK[Rip check]
    RIP --> REPAIR[Disc repair]
    REPAIR --> CTDB
    CHECK --> CTDB[(CUETools<br/>Database)]
    SPEECH[Speech to text] --> NAME
    REC[(Disc record)] <--> SESSION
    SESSION[Session] --> DISC
    SESSION --> NAME
    SESSION --> DIAG[Diagnostics]
    UI[Window] --> SESSION
    ASK[Assistant access] --> SESSION
    ASK --> DIAG
```

| Component | Responsibility |
|---|---|
| **Drive access** | Lists optical drives, notices inserts and removals, reads the table of contents, on-disc text and raw audio sectors, sets read speed, ejects. Distinguishes "the drive is gone" from "this sector is unreadable". The only component that talks to the optical drive. |
| **Disc handlers** | Builds a neutral disc description and asks each registered handler whether the disc is its kind. Ships with two handlers: audio CD and audio-file disc. A disc may be claimed by more than one. |
| **Rip pipeline** | For audio CDs: read the whole disc, then verify and repair what is unproven, checkpoint, resume; encode completed tracks to MP3 and FLAC on background workers that run alongside reading and may outlast the disc's time in the drive. Owns the working files on local disk and limits how many may queue up. |
| **File-disc copy** | For audio-file discs: finds audio files, reads the information inside them, copies them byte-for-byte with the same resumability. |
| **Naming** | Decides what a disc is called. Reads on-disc text, queries MusicBrainz, judges confidence, searches by typed text, fetches cover art, writes tags, fills in missing tags on copied files. |
| **Rip check** | Looks a disc up in the CUETools Database by its track layout and says, track by track, whether this rip's audio matches other people's rips. Sends and receives no audio. |
| **Disc repair** | Fetches the database's repair data for a disc and works out the corrections that make this rip match it, on the graphics card where the person allows it. Where no correction can be proven, offers its best attempts for the person to listen to. Sends no audio and writes none. |
| **Library** | Decides where files live on the save drive: folder layout, safe file names, collisions, free-space checks, placing finished files atomically, renaming when a name arrives late. The only component that writes to the save drive. |
| **Disc record** | Durable record of every disc started: identity, state, progress, output location, naming status. The basis for resume, "already ripped", and late naming. |
| **Session** | The state machine that ties a disc's life together: setup, inserted, working, done, needs a name, problem. Decides what the person is told and when the disc is ejected. |
| **Speech to text** | Turns a spoken phrase into editable text, entirely on the local machine. |
| **Diagnostics** | Running log and problem reports. |
| **Heavy work** | Holds repair, encoding and sound learning to a share of the processor and memory that leaves the PC usable, and logs what the app is using while they run. |
| **Window** | Presents setup, current progress, and the lists of discs awaiting a name, unfinished, or in trouble. Holds no logic of its own. |
| **Assistant access** | Answers questions from an assistant on the same PC about the running app: what it is doing, its discs, its settings and its recent log. Only the person's own Windows account can ask. It reads what Session and Diagnostics already hold and changes nothing. |

Boundaries that matter:

- Everything above Drive access is testable with a fake drive, including one
  that misbehaves on purpose.
- Everything that needs the network sits inside Naming, Rip check and Disc
  repair. A machine
  with no internet still rips; it names later and checks by reading twice.
- Working files never live on the optical drive or the save drive, so losing
  either does not lose progress.

### Output layout

```
<save folder>\
  MP3\<Album artist>\<Album>\[Disc N\]NN - <Title>.mp3
  FLAC\<Album artist>\<Album>\[Disc N\]NN - <Title>.flac
  Other\<Album artist>\<Album>\...          copied files in other formats
  Discs\<Disc label>\...                    copied files with no usable names
```

### Shared terms

- **Disc description**: everything readable about a disc without interpreting
  it (drive, volume, table of contents, on-disc text, file listing).
- **Disc identity**: a stable key derived from the disc description, the same
  every time the same disc is inserted.
- **Working files**: audio or file data captured from a disc onto local disk,
  awaiting placement in the library.
- **Reading complete**: every track or file of a disc is in working files. The
  disc is no longer needed and is ejected.
- **Disc complete**: every output file of a disc is in the library.
- **Placeholder name**: the folder and file names used while a disc's real name
  is unknown.
- **Confident match**: a name the app may apply without asking.
- **Flagged**: a track or file the app is not sure is intact; shown as ⚠.
- **Proven**: a track whose checksum equals that of at least 2 other rips.
- **Spot**: a stretch of a track that two reads do not agree on, or that has
  not been read.
- **Rebuilt**: audio corrected from the database's repair data.
- **Attempt**: corrections a repair worked out but could not prove; audio that
  becomes part of a track only when the person chooses it by ear.
- **Drop**: the optical drive or save drive disappearing from Windows, as
  distinct from a spot on a disc being unreadable.
- **MB, GB**: 1 MB is 1,000,000 bytes and 1 GB is 1,000,000,000 bytes.

## Key Design Decisions

**A self-contained app that reads the disc itself.** Alternatives: a window
around an existing ripping tool, which is far less code but limits mid-track
resume, checkpointing and handling of unfamiliar discs to what that tool
exposes, reports errors as text to be scraped, and must be installed or shipped
alongside; and a background ripping service with a separate window, which
survives a window crash but is harder to install and awkward for noticing disc
inserts, while checkpointing already covers crashes. Owning the read path is the
only option where resilience and diagnostics are fully in the app's hands.

**C# on .NET 8 with WPF.** A native Windows toolkit gives device-change
notifications, Windows notifications and direct device calls without bridging,
and publishes as one self-contained folder. Cross-platform toolkits were not
considered further because Windows is the only target and the device layer is
Windows-specific regardless.

**The window's thread only draws and takes input.** Session, and everything it
calls, runs on a thread of its own. The window is given finished views to draw,
a few times a second at most, and passes the person's requests back without
waiting on the work. A disc being read produces about fifty pieces of audio a
second, each changing something on screen; doing that work, and redrawing for
each change, on the window's thread leaves no time to paint or answer a click.
Alternatives: keep one thread and only limit how often the window is redrawn,
which is a smaller change but leaves file writes and drive queries able to stall
the window; and move only the drive reading away, which leaves the bookkeeping
and the gathering of each view, the larger costs, where they were.

**Store, then encode.** Audio is first captured to a working file on local disk
and only encoded once the track is complete. Streaming straight into the
encoder would be simpler and use less disk, but an interruption would leave an
encoder mid-stream with no safe point to resume from, and later reads and repair
need the raw audio to work on. Separating the two also lets
encoding run in parallel with reading and continue after the disc has left the
drive, so the drive is the only thing a disc ever waits on.

**The whole disc before any re-reading.** Finishing each track before starting
the next can spend hours on one track while others are unread, leaving the
person unable to tell what remains, and it keeps repair, which needs the whole
disc, out of reach until the end. Reading everything first costs a little
seeking and more bookkeeping.

**Repair from other people's rips, proven by checksum.** Re-reading cannot
recover what a drive never reads correctly. Repaired samples are computed from
data derived from others' rips, so repair is a setting. Where the repair data
alone cannot place every wrong sample, the sound around a sample can show which
ones a drive filled in itself, and the repair still counts only when the
checksums then match. A repair that cannot be proven changes nothing by itself:
its best attempts are kept for the person to listen to, and a track whose audio
the person chooses that way is marked damaged and never counted as matching
other rips. The arithmetic can run on the graphics card through Windows' own
Direct3D, giving exactly the processor's answers, and falls back to the
processor whenever the card cannot be used.

**Two output formats from one read.** MP3 at 320 kbps for universal playback and
FLAC as the lossless master, in parallel folder trees so the MP3 tree can be
copied to a player on its own. MP3 only would mean re-ripping fragile discs to
ever improve quality; FLAC only would not play in many cars. Both are made
unless the person unticks one in settings; the choice in effect when a disc is
started is that disc's for good, and at least one format is always chosen.

**Tags written for old players.** MP3 tags use ID3v2.3 plus ID3v1, with a JPEG
front cover no larger than 600×600. ID3v2.4 and large covers are more capable
but are the usual reasons a car stereo shows nothing.

**Automatic naming only on a confident match.** A disc is named without asking
only when it carries complete text of its own, when its exact identity is known
online and every release recorded for it agrees on album and artist, or, with no
exact identity on record, when only one album among the similar layouts has the
disc's track lengths almost to the second. A best-guess policy would need fewer answers from
the person but would silently mislabel some albums, which is harder to notice
and undo than a placeholder.

**Naming questions are asked at eject.** The disc is ripped in full under a
placeholder and the question appears as the tray opens, so the label can be read
with the disc in hand. Asking earlier would mean waiting on the disc anyway;
ejecting earlier would discard the rip.

**Speech recognition runs locally (Whisper).** Windows' online dictation depends
on a privacy setting and sends audio off the machine; the older offline Windows
recogniser handles artist and album names poorly. A bundled model costs about
150 MB of app size.

**MusicBrainz for identification.** It identifies a disc from its track layout
with no account or key, covers both exact and approximate layout matches, and
pairs with the Cover Art Archive. Requests identify the app by name and version
only and are limited to one per second.

**Saved data carries a version and is upgraded at start.** Code that reads an
old shape lives in an upgrade step that is deleted once nobody needs it, and
the rest of the app knows only the newest shape. The alternative, every reader
tolerating every past shape, grows without end. See
`intent/data-versions/data-versions-design.md`.

## Success Metrics

- A stack of clean, well-known audio CDs is processed with no interaction
  beyond swapping discs.
- Pulling the USB cable of either drive mid-rip and reconnecting it yields
  output byte-identical to an uninterrupted rip.
- Killing the app at any moment and restarting loses at most a few seconds of
  reading and leaves no partial file under a final name.
- Ripped MP3s show artist, album, title and cover on a car stereo.

Falsification signals:

- A track with an audible defect that was not flagged.
- An album filed under the wrong name without the person having been asked.
- A disc that leaves the drive with no signal, or with files in an unknown
  state.
- An unrecognised disc that produces no report, or a report from which a
  handler could not be written.

## References

- MusicBrainz disc ID calculation and web service: https://musicbrainz.org/doc/Disc_ID_Calculation, https://musicbrainz.org/doc/MusicBrainz_API
- Cover Art Archive API: https://musicbrainz.org/doc/Cover_Art_Archive/API
- Windows CD-ROM I/O control codes: https://learn.microsoft.com/windows-hardware/drivers/ddi/ntddcdrm/
- Design tree: `docs/intent/`
