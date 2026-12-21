# CD Ripper — design

Date: 2026-12-21
Status: awaiting approval

## Intent

A Windows desktop app that stays open while its owner works through a stack of
discs. Putting a disc in the drive is the only action needed: the app copies
the music to a folder on another drive, names it properly, and says when it is
done so the next disc can go in.

Why: getting a CD collection onto a hard drive without babysitting each disc.
(This is the builder's reading of the request, not something the owner stated.)

## What the owner asked for

- A GUI program.
- Inserting a disc starts the copy automatically; the app says when it is done.
- Output organised in folders, using the disc's track information so the files
  are identifiable.
- Audio CD tracks (which Windows shows as `.cda`) converted to MP3.
- If the disc already holds MP3s, or any other audio files, use those files
  as they are instead of converting.

## Goals

1. Zero clicks per disc after the save folder has been chosen once.
2. Files a music player shows correctly: artist, album, title, track number,
   year, cover art where available.
3. A clear "done" signal that is noticeable from across the room.
4. A disc that cannot be identified, or has a bad track, never blocks the queue.

## Non-goals

- Playing music, managing a library, or editing tags after the fact (beyond
  picking a different album match for the disc just ripped).
- Burning discs. DVDs/Blu-ray video. Copy-protected or damaged-disc recovery
  beyond simple retries.
- Converting audio files found on a data disc. Their sound is copied
  unchanged; only missing tag information is added.
- macOS/Linux.

## Anti-goals

- Producing a file that looks fine but contains glitches or silence without
  flagging it.
- Overwriting or duplicating an album that was already ripped.
- Requiring the owner to install anything else (ffmpeg, LAME, Python).

## Constraints found on this machine

- Drive: ASUS BW-16D1HT (USB), letter `F:`. Other drive letters must work too.
- An audio CD appears as a `CDFS` volume labelled "Audio CD" with
  `TrackNN.cda` files of 44 bytes each. These are stubs, not audio; the audio
  must be read from the disc sectors directly.
- Audio CDs usually carry no track names. Names come from an online lookup.
- .NET 8 SDK is installed. Python and ffmpeg are not.

## Approaches

1. **C# / .NET 8 desktop app, reading the disc through Windows itself and
   encoding with a bundled LAME library. (Chosen.)** Everything ships in one
   folder, nothing else to install, native Windows notifications and disc
   insert events. Cost: the disc-reading code is written by hand against the
   Windows CD-ROM device calls.
2. **A GUI wrapper around existing command-line tools (e.g. ffmpeg, or a
   command-line ripper).** Less code, but the owner must install and keep
   those tools, and progress/error reporting is scraped from text output.
   Rejected: breaks "nothing else to install".
3. **Python app (tkinter) with ripping libraries.** Quick to write, but Python
   is not installed here and the Windows CD libraries for it are thin.
   Rejected.

The owner spoke only about outcomes, so the choice of approach 1 and every
technology choice below is the builder's call.

## Behaviour

### The window

```
┌ CD Ripper ─────────────────────────────────────┐
│ Drive: F:   Save to: D:\Music        [Change…] │
│                                                │
│ Artist – Album (Year)            [Wrong album?]│
│  ✔ 01 Track name                               │
│  ▶ 02 Track name            ████████░░  78%    │
│    03 Track name                               │
│  ⚠ 04 Track name   read errors — check file    │
│                                                │
│ Disc 2 this session · ripping track 2 of 15    │
└────────────────────────────────────────────────┘
```

States: waiting for a disc · identifying · ripping/copying · done · problem.

### Setup comes first (owner's request)

Nothing is ripped until the app has been told two things:

```
┌ CD Ripper — setup ─────────────────────────────┐
│ Which drive do the CDs go in?                  │
│   (•) F:  ASUS BW-16D1HT  — Audio CD loaded    │
│                                                │
│ Where should the music be saved?               │
│   [ I:\                          ] [Browse…]   │
│   SANDISK USB · 233 GB free · about 550 discs  │
│                                                │
│                               [ Start ]        │
└────────────────────────────────────────────────┘
```

- The drive list shows every optical drive Windows reports, with its model
  and what is loaded. With exactly one drive it is pre-selected but still
  shown for confirmation.
- The save location is any folder on any drive (a USB stick, a folder on a
  hard drive). It must be writable and must not be on the CD drive.
- This screen appears on first run, and again whenever the remembered drive
  or folder is missing at start (USB stick not plugged in, drive letter
  changed). Both can be changed later from the main window while no rip is
  running.
- A disc already in the drive is not touched until **Start** is pressed.

The choices and the options below are remembered between runs.

### When a disc goes in

The app decides what kind of disc it is:

| Disc | What happens |
|------|--------------|
| Audio CD | Each track is read from the disc and encoded to MP3. |
| Data disc with audio files | The audio files are copied unchanged. |
| Both (audio tracks plus a data part with audio files) | Both of the above. |
| Neither, or something unexpected | "Can't process this disc" — see below. Nothing is copied. |

A disc already in the drive when the app starts is treated as just inserted.

### Disc types can be added later (owner's requirement)

Only one real disc has been seen so far (an audio CD that Windows shows as
`CDFS`). Other discs in the stack may look different, so the app is built to
grow:

- Each kind of disc is handled by its own self-contained **disc handler**
  with two jobs: "is this disc mine?" and "process it". The first version
  ships two: audio CD, and data disc with audio files. A mixed disc is simply
  claimed by both.
- The rest of the app (window, record, resume, naming, notifications) talks
  to handlers only through that common shape and knows nothing about any
  specific disc type. Supporting a new kind of disc means adding one handler
  and its tests, with no changes elsewhere.
- Before any handler is asked, the app gathers a neutral **disc description**
  — everything it can read about the disc without interpreting it — and
  handlers decide from that. The same description is what goes into a
  problem report (below), so a report contains exactly what a new handler
  would need.

### When a disc can't be processed (owner's requirement)

If no handler claims the disc, or a handler fails in a way it cannot recover
from, the app does not go quiet or pretend:

- The window shows **"Can't process this disc"** with a plain one-line reason
  ("No music found: this looks like a video DVD", "Unrecognised disc
  layout", "Unexpected error while reading track 4").
- A distinct sound and Windows notification, and the disc is ejected, so the
  stack keeps moving and the disc can be set aside.
- The disc is added to a **Problem discs** list in the main window with the
  time and reason.
- A **problem report** is written automatically as a single text file, with
  buttons **Open report** and **Copy report** so it can be handed over to
  get support for that disc added. It contains:
  - app version, Windows version, drive model and firmware;
  - what Windows says about the disc: file system, label, size;
  - the disc's table of contents: sessions, every track with its type
    (audio/data), start and length — both decoded and as the raw bytes the
    drive returned;
  - on-disc text (CD-Text) if any, decoded and raw;
  - a listing of the files and folders on the disc (names, sizes, types),
    capped at a few thousand entries;
  - which handlers were asked and why each said no;
  - the error, with full technical detail, and the last few hundred lines of
    the app's log.
  It contains no audio and nothing from outside the disc and the app.
- Reports are saved in a `Reports` folder next to the app's settings; the
  main window has an **Open reports folder** link.
- The raw bytes in a report are in a form that can be loaded straight into a
  test, so a disc that failed becomes a repeatable test case for the new
  handler without needing the physical disc.

The app also keeps a running log file of everything it does (inserts,
decisions, reads, retries, drops, lookups, renames), rotated so it cannot
grow without limit. Any ⚠ track or unexpected error, even on a disc that
otherwise succeeded, is recorded there and can produce the same report from
the disc's entry in the window.

### Audio CDs

- Naming never delays ripping: reading starts at once and names are applied
  when they are known. Sources are tried in this order (owner's request:
  local before online):
  1. **On the disc (CD-Text).** Some CDs carry album, artist and track titles.
     If album and every track title are present, they are used and no online
     call is needed for names. (Cover art and year are still fetched online
     when available; failure there is silent.)
  2. **Online, by the disc's track layout (MusicBrainz).**
  3. **Ask the owner** — see "When the match isn't good enough".
- Each track is written twice from one read of the disc: an MP3 and a FLAC
  (owner's decision: MP3 plus FLAC).
- Output, two parallel trees so the MP3 tree can be copied to a phone or
  player on its own (builder's call):
  `<Save to>\MP3\<Album artist>\<Album>\NN - <Title>.mp3`
  `<Save to>\FLAC\<Album artist>\<Album>\NN - <Title>.flac`
  Multi-disc sets: `...\<Album>\Disc N\NN - <Title>.<ext>`.
  Compilations: album artist "Various Artists", track artist in the tag.
- MP3 at 320 kbps constant bitrate (builder's call). FLAC at its default
  compression level. Both carry the same tags and cover.
- Renames, collisions, Rip again, resume and the Unknown fallback apply to
  both trees together; a track counts as complete only when both files are.
- Tags, written into every MP3 and FLAC the app produces: title, artist,
  album artist, album, track number/total, disc number, year, and the front
  cover embedded in the file when one is available. Discs named by "Use this
  name anyway" still get artist, album, track number and `Track NN` titles.
- **Made to work in simple players such as a car stereo (owner's request).**
  MP3 tags are written as ID3v2.3 (the version old players understand) plus
  a basic ID3v1 tag, not ID3v2.4. The embedded cover is a JPEG marked as
  front cover, scaled down to at most 600×600 so players with little memory
  show it. The FLAC copy keeps a larger cover (up to 1200×1200).
- A match is **confident** when the disc's exact ID is in MusicBrainz and
  every release listed for it has the same album title and artist (different
  pressings of one album). It is applied automatically; **Wrong album?** lets
  the owner pick another or type one. Changing it renames the folders and
  files and rewrites the tags; no re-rip.
- Anything else is **not confident**: only an approximate layout match,
  several different albums for one ID, or nothing found. The app does not
  guess. It rips to
  `<Save to>\<MP3|FLAC>\Unknown Artist\Unknown Album (yyyy-MM-dd HHmm)\Track NN.<ext>`
  and asks for the name.

#### When the match isn't good enough (owner's request)

```
┌ What album is this? ───────────────────────────┐
│ 15 tracks · 58:12 · inserted 3:42 pm           │
│                                                │
│ Possible matches:                              │
│   ( ) Artist A – Album One (1998)              │
│   ( ) Artist B – Album Two (2003)              │
│                                                │
│ Or tell me:                                    │
│   Album  [                         ] [🎤 Speak]│
│   Artist [                         ] [🎤 Speak]│
│                              [Search]  [Later] │
└────────────────────────────────────────────────┘
```

- **Timing (owner's request): the box appears at the moment the disc is
  ejected**, so the owner can read the label off the disc in the open tray.
  The disc is ripped in full first under the Unknown name and renamed once
  answered; it is never ejected early, since that would throw away the rip.
  While it is still ripping, the main window says "This disc will need a
  name when it finishes" so it is no surprise.
- A disc that needs a name is **always ejected** when finished, even if the
  eject option is off, and uses a different sound and notification from the
  ordinary "done" ("Needs a name — check the label").
- It still never blocks the stack: **Later** closes the box, and putting in
  the next disc starts it as usual. Unanswered discs collect in a **Needs a
  name** list in the main window (with a count), each openable later without
  the disc. Each entry shows what the app does know — track count, total
  length, when it was ripped, any partial on-disc text — to help tell them
  apart, but the intended habit is to answer while the disc is in hand.
- The owner picks a listed candidate, or types (or speaks) the album name,
  optionally the artist, and presses **Search**. The app searches MusicBrainz
  by that text and keeps only releases whose track count matches the disc and
  whose track lengths are close; results are listed for the owner to pick.
- If the search finds nothing suitable, **Use this name anyway** files the
  disc under the typed artist and album with titles `Track NN`.
- **🎤 Speak**: one click starts listening, speech is turned into text in
  that box, listening stops on a pause or a second click. The text stays
  editable before searching. Recognition runs on this computer; no audio
  leaves it. If no microphone is found the buttons are disabled with a
  tooltip saying so. Speech only fills the box — it never triggers a search
  or a rename on its own.
- Read errors: retry the affected sectors a few times. If they still fail,
  finish the track, mark it ⚠ in the list, and include it in the done message.
- **Verify, on by default (owner's decision: the discs are in rough shape).**
  Drives often hide scratches by smoothing over them and reporting success,
  so the rule above only catches errors the drive admits to. With Verify on,
  every track is read twice and the two reads are compared. Where they
  differ, the differing region is re-read until two reads agree, up to a
  retry limit; if they never agree the track is finished from the last read
  and marked ⚠. Files are encoded only from the verified audio. This roughly
  doubles the time per disc. Verify can be switched off in the options for
  clean discs. The list shows a track's state as reading · verifying · ✔ · ⚠.
- Characters not allowed in Windows file names are replaced; very long names
  are shortened.

### Data discs with audio files

- Any file with a common audio extension counts: mp3, flac, wav, m4a, aac,
  ogg, opus, wma, aiff/aif, ape, wv. Other files are ignored.
- The sound in a copied file is never touched, and information already saved
  in a file is never overwritten. The app only decides where the file goes,
  what it is called, and — see "Filling in what's missing" — adds
  information the file lacks.
- **Local first (owner's request):** the app reads the information saved
  inside each file (artist, album, title, track number). No online call is
  made for a file that has it.
  - File has album and title: it goes to
    `<Save to>\<MP3|FLAC|Other>\<Album artist or artist>\<Album>\NN - <Title>.<ext>`
    — the same trees the ripped CDs use, so the collection is organised one
    way. `Other` holds formats that are neither MP3 nor FLAC. (Builder's
    call.)
  - File lacks that information: it keeps its own name and the disc's folder
    layout under `<Save to>\Discs\<Disc label>\...` (or
    `Disc (yyyy-MM-dd HHmm)` when there is no usable label).
- **Filling in what's missing (owner's request).** When a copied file lacks
  artist, album, title, track number or cover art, and the online search
  supplies it, the app writes the missing pieces into the copy on the save
  drive, in the same car-friendly form as ripped MP3s. Fields the file
  already has are left exactly as they are. The disc itself is never
  written to.
  - Files that have artist and album but no cover: the app looks the album
    up online by those names and embeds the cover only if exactly one album
    matches by name and track count. Otherwise the files are left as they
    are; nothing is guessed.
  - A disc whose files mostly lack names joins the **Needs a name** flow
    (ejected, box shown, as for audio CDs). The typed or spoken name is
    searched online; candidates are kept only if their track count equals
    the number of files and their track lengths are close to the files'
    lengths, taken in file-name order. Picking one fills in the tags and
    cover and files the tracks under `<MP3|FLAC|Other>\<Artist>\<Album>\`
    with `NN - <Title>` names.
  - **Use this name anyway** writes just artist, album and track number
    (from file order) and files them under `<Artist>\<Album>\` keeping their
    own file names.
  - Formats whose tags the tagging library cannot write are moved and named
    but not tagged.
- There is still no identification by sound: a nameless file disc is only
  identified through a name the owner gives.

### Free space

The owner's save drive is a 250 GB FAT32 USB drive (`I:`), and MP3 plus FLAC
averages about 450 MB per disc, so roughly 550 discs fit. The window shows
free space on the save drive and an estimate of how many more discs fit.
Before starting a disc the app checks there is room for it (worst case: the
disc's uncompressed size for FLAC plus its MP3 size; for data discs, the total
size of the audio files). If not, it does not start: it shows "Not enough
space on <drive>" and leaves the disc in the tray. Unknown-album folders on
audio CDs live under both trees as `Unknown Artist\Unknown Album (…)`; data
discs go under `<Save to>\Discs\<Disc label>\...`.

### When a disc is finished

- Windows notification with the album name and any flagged tracks.
- A sound.
- The tray ejects (option, on by default).
- The app returns to "waiting for a disc".

### The disc record (builder's calls)

The app keeps a record of every disc it has started, keyed by the disc's
identity, not by its output folder:

- Audio CD: its MusicBrainz disc ID (derived from the track layout).
- Data disc: a hash of the volume serial number, label, and the list of audio
  files with their sizes.

Each entry stores: state (in progress / finished), date, the track layout,
whether it was named or left as Unknown, the output folder, and which tracks
or files are complete and which are flagged.

What happens on insert, by record state:

| Record for this disc | What happens |
|----------------------|--------------|
| None | Rip it. |
| In progress | Resume: rip only the missing tracks/files. |
| Finished, named | "Already ripped on <date>" with **Rip again**. Nothing else. |
| Finished, left as Unknown | Retry the lookup. If it now matches, rename and retag; then show "Already ripped" as above. |

**Folder collisions.** If the folder a disc would use already exists and does
not belong to this disc's record (a different pressing of the same album, a
burned disc with a generic label like "NEW", or files put there by hand), the
app never writes into it. It uses a sibling folder with " (2)", " (3)"…
appended, carries on without asking, and says so in the done message. The
same rule applies when a late lookup or **Wrong album?** renames a folder.

**Rip again** re-reads the whole disc and replaces that disc's own files in
its own folder. It never touches another disc's folder.

### Second chance at names

A disc ripped as Unknown (no internet, lookup down, no match at the time) is
not stuck that way. Besides the re-insert case above, the app retries the
lookup for every Unknown entry in the record when it starts and after any
lookup succeeds (a sign the connection is back), using the stored track
layout. A match renames the folder and files and rewrites the tags; the disc
does not need to be in the drive. Discs that genuinely have no match stay
Unknown; they are retried at most once per app start.

### Surviving interruptions (owner's requirement: "super resilient")

Observed on this machine: with badly damaged discs Windows drops the USB CD
drive and reconnects it from time to time. The save drive is a USB stick and
may do the same. The app must ride through any of these and carry on from
where it was, with no action from the owner:

- the CD drive disappears and comes back (possibly with a different letter);
- the save drive disappears and comes back;
- the app is closed, crashes, or the computer loses power or sleeps;
- the disc is taken out part-way and put back later.

Rules:

1. **A drop is not a read error.** "The drive went away" is recognised
   separately from "this spot on the disc is unreadable". A drop never marks
   a track ⚠ by itself and never counts against the retry limit for
   scratches.
2. **Pause, wait, resume.** On a drop the app shows
   "CD drive disconnected — waiting for it to come back" (or the same for the
   save drive), keeps everything it has, and waits with no time limit. When a
   drive returns, it confirms the disc is the same one by its track layout
   and continues from the last saved position, not from the start of the
   track or the disc.
3. **A reconnect is not a new disc.** The reappearing drive looks to Windows
   like a fresh insert; the app matches it to the in-progress record and
   resumes instead of starting over or reporting "already ripped".
4. **Progress is saved as it goes.** Audio read from the disc is kept in a
   working file on the computer's own drive (not the CD, not the USB stick),
   with the position and verify state checkpointed every few seconds. The
   record of the disc is updated at each checkpoint. After any interruption,
   at most those few seconds are re-read.
5. **No half-finished file ever looks finished.** MP3 and FLAC files are
   encoded only from audio that is complete (and verified, when Verify is
   on), written under a temporary name, and renamed into place only when
   fully written. The record file itself is replaced the same way, so a
   crash cannot corrupt it. Leftover temporary files are cleaned up on the
   next start.
6. **One bad spot cannot loop forever.** If the drive drops repeatedly
   (builder picks the count, around three) while reading the same place on
   the disc, that region is treated as unreadable: it is skipped, the track
   is marked ⚠ "unreadable section at m:ss", and the rip moves on.
7. **Go gentler on rough discs.** After a drop or read errors on a disc, the
   app asks the drive to read more slowly for the rest of that disc, if the
   drive supports it.
8. **Different disc inserted while one is unfinished:** the unfinished disc
   stays in the record as in progress and shows in the main window as
   "Unfinished: <name> — put it back in to continue"; the new disc is ripped
   normally.

Closing the app mid-rip is safe at any moment for the same reasons.

## How it is built (builder's calls)

- C# on .NET 8, WPF, single window. Solution split into a core library with
  no UI or hardware dependencies, and the app.
- Disc access: Windows CD-ROM device control calls (`IOCTL_CDROM_READ_TOC_EX`
  for the track layout, `IOCTL_CDROM_RAW_READ` for audio sectors,
  `IOCTL_STORAGE_EJECT_MEDIA`). Behind an interface so the rest can be tested
  with a fake drive.
- Insert detection: Windows device-change messages, with a slow poll as a
  safety net.
- MP3 encoding: NAudio.Lame (ships the LAME library; LGPL).
- FLAC encoding: a managed .NET FLAC encoder library (e.g. CUETools.Codecs.FLAKE
  or equivalent), chosen at plan time; output must be verified bit-exact
  against the PCM read from the disc in tests.
- Tagging: TagLibSharp.
- Lookup: MusicBrainz web service by disc ID, falling back to its
  track-layout fuzzy match; covers from the Cover Art Archive. Requests are
  rate-limited to one per second and identify the app by name and version
  only, with no personal details.
- CD-Text: read with `IOCTL_CDROM_READ_TOC_EX` (CD-Text format) and decoded
  in the core library.
- Speech to text: Whisper running locally (Whisper.net) with a small
  multilingual model, microphone capture through NAudio. The model file
  (about 150 MB) ships with the app so nothing is downloaded or installed
  separately. Chosen over Windows' built-in dictation because that depends
  on a privacy setting being switched on and sends audio to Microsoft, and
  over the older offline Windows recogniser because it handles band and
  album names badly. Misheard words matter less than usual: the text feeds
  a fuzzy search and stays editable. Behind an interface so it can be faked
  in tests and swapped later.
- Settings and the ripped-disc record: JSON files in the app's own
  per-user data folder.

## Testing

- Unit tests (written first) for everything in the core library: disc ID from
  a track layout (checked against known MusicBrainz examples), disc-type
  decision, file and folder naming, audio-file discovery, the ripped-disc
  record, lookup-result parsing and the confident/not-confident decision,
  CD-Text decoding, the naming-source order (CD-Text, then online, then ask),
  reading tags from files and routing them, text search filtering by track
  count and length, verify (double-read compare) logic, free-space check,
  setup validation, rip orchestration against a fake drive including read
  errors and cancel/resume. Resilience gets its own tests against fakes that
  misbehave on purpose: the CD drive vanishing mid-read and returning (same
  and different letter), the save drive vanishing mid-write, a simulated
  crash at every checkpoint boundary followed by restart, repeated drops at
  one position, and a different disc appearing on reconnect. In every case
  the final files must be byte-identical to an uninterrupted rip, except for
  regions deliberately skipped under rule 6. Speech is tested with a fake recogniser; the
  real one is checked by hand.
- Manual check against the real drive: the audio CD currently in `F:`, and a
  data disc with MP3s if one is to hand.

## Left to the builder

- Exact visual styling of the window.
- Number of retries and the read chunk size.
- How candidates are ordered in the "Possible matches" list, and how close
  track lengths must be to count as matching.
- Which Whisper model size gives acceptable speed on this machine.
