---
parent: high-level-design
prefix: SES
---

# Session

## Context and Design Philosophy

Session is the conductor. It knows nothing about audio, tags or sectors; it
knows what is happening to each disc and what the person should be told. It
turns events from the other components (a disc arrived, reading finished, a name
is needed, something broke) into the app's observable behaviour: what starts,
what is signalled, and when the tray opens.

Its guiding lean is that the person is not at the screen. Signals are sounds and
notifications first, and nothing Session does waits for a click except setup.

## Setup

The app has two required settings: the optical drive (by drive key) and the save
folder (path and volume serial number). Until both are valid, the app is in
**setup** and no disc in the drive is read.

Setup is shown:

- on first run;
- at start, when the remembered drive is not attached or the remembered save
  folder is not reachable;
- on request, from the main window.

Validation:

| Setting | Valid when |
|---|---|
| Drive | It is in the current drive list |
| Save folder | It exists or can be created, a test file can be written and deleted in it, and it is not on the selected optical drive |

With exactly one optical drive attached it is preselected; the person still
confirms with **Start**. Setup shows, for the chosen folder, free space and the
estimated discs remaining.

Setup gates only the reading of discs. Work left from earlier (encoding,
placing, renames, lookups) carries on while setup is showing, for every disc
whose own save folder is reachable.

The drive and the save folder can be changed whenever no disc is being read. A
new save folder applies to discs started afterwards; discs already started keep
the save folder they were started with and finish there.

Other settings, with defaults: Verify (on), eject when a disc is read (on).

## One disc at a time in the drive

At most one disc is being read. Discs whose reading is complete continue to be
encoded and placed in the background while the next is read.

## When media arrives

Media arriving in the selected drive is first offered to any handler waiting on
the presence guard. If none takes it, Session builds the disc description,
computes the identity, and looks up the record:

| Record | Session does |
|---|---|
| None, and a handler claims the disc | Checks space; if there is room, creates the record and starts the claiming handlers |
| `reading` | Resumes; clears any problem reason and set-aside mark |
| `read` | Nothing to read. Shows "Already read, finishing files"; opens the tray if eject is on |
| `finished`, nothing flagged, unreadable or failed | Shows "Already ripped on <date>" with **Rip again**. Does not eject. |
| `finished`, with flagged tracks or unreadable items | Shows "Already ripped on <date> — N need checking" with **Try those again** and **Rip again**. Does not eject. |
| `finished`, with failed items | Adds "N could not be saved" and offers **Try again** |
| `read` or `finished`, a lookup still unanswered | Retries the lookup, showing "Looking this disc up" for up to 10 seconds, then as the matching row. Still no answer: opens the naming question in its could-not-look-up form. |
| `read` or `finished`, a part needs a name | Opens the naming question for that part, in addition to the matching row |
| Listed as a problem, no record | Describes the disc again. If a handler now claims it, it is treated as a disc never seen and its problem entry is removed. |
| Record from a newer version of the app | Problem disc, not processed |
| No handler claims the disc, or it has no identity | Problem disc; no record is created |

The record Session creates holds the description of the arrived disc, the save
folder, and the Verify setting in effect as the disc's Verify mode.

A disc already in the drive when setup completes or the app starts is treated as
arriving media.

**Not enough space.** The disc is not started. Session shows "Not enough space
on <drive>", the drive named by its letter (as `I:`), with what is needed and
what is free, plays the problem sound once,
and leaves the disc in the tray. No record is created. It is checked again when
space changes or the save folder is changed: if there is now room the disc
starts by itself, and if not the figures are updated silently.

**Rip again** reads the whole disc afresh. It is offered only while that disc is
in the drive and no other disc is being read, and is subject to the space check.
The existing library files stay in place; each is replaced only when the newly
read version of that track has been placed. The disc keeps its names and
folders and is not looked up again; its record stays `finished` throughout, and
it counts as the one disc being read. It rides through drops like any read, but
is not carried across the app closing or the disc being swapped: what was not
yet replaced simply stays as it was. When it completes, the sound, notification
and tray behave as for a named disc read for the first time.

**Try those again** re-reads only the flagged tracks and unreadable files, under
the same conditions. Flagged tracks are always re-read with two passes, whatever
the Verify setting, and a track's existing files are replaced only if the new
read has less flagged audio in total.

### Tracks said to sound fine

The person can say that a saved track with a flagged region or a verdict of differs **sounds fine**, with or without the disc. This settles it: it needs no checking, Try all again does not read it, its ring shows no voted, unchecked, silent or rebuilt spot, and its files carry no damage label. The verdict and regions stay in the disc record, so the app still knows the track differs from other rips. Taking it back marks the files again.

The person can also rate a section of a saved track from 1 to 5, where a section is a stretch of flagged spots, a rebuilt place, or the whole of a track that differs from other rips with no spot to point at. A rating of 1 says it sounds fine; 2 to 5 say how bad it is, and are kept for a later repair. The disc record keeps the stretch by its sectors, so it holds however the window groups spots into clips. A region inside a stretch said to sound fine counts as no damaged audio for the track's label, and once every flagged region is inside one the track sounds fine as a whole. Reading the track afresh drops what was said.

What the ring, the disc map, the spot lists and the counts show of a rated sector is its rating, worked out from the record each time: a sector rated 1 is shown as sounding fine and left out of the counts, one rated 2 to 5 is shown by that number, and one not rated by how it was read. The regions and spots in the record are never rewritten, so a rating taken back restores the picture, and later repair work can still tell what was judged by ear from what matched other rips. A track said to sound fine shows all its spots as rated 1.

Two reads that agree show only that the drive gave the same answer twice. A
stretch whose second read matched the first at once, or a track proven by other
rips, is trusted; any other stretch that needed re-reading before two reads
agreed (a recovered region) may hold audio the drive got wrong the same way
twice, such as a stretch read from slightly the wrong place. On a track not
proven by other rips such stretches are offered as **to confirm**: sections to
hear and rate like flagged ones, but softer. They add no damage label, keep no
track from sounding fine and put no disc in the Problems list; only a rating of
3 or worse given one marks the track, as any rating does. On a track that
differs from other rips with no flagged spot to point at, they are where to
listen, so they stand for its sections in place of the whole track and settle
it when each is rated 1.

A section can be split into pieces, each rated on its own. Until every piece is rated 1, the whole section counts as damaged: a spot may lie across a divider, and a piece with no spot in it may still have been heard to be bad. A piece keeps its rating when a divider is moved; dividing a piece gives both parts its rating; joining two pieces keeps the rating they share and otherwise leaves the joined piece unrated. Splitting alone therefore never settles a track or unsettles it.

Ratings are taken for a finished disc that is not being read, since a reading under way may replace the very audio that was heard.

A failed item needs only its save, which uses the kept working files, so it is left out of "need checking" counts and is never read from the disc while those files are kept.

### Flagged tracks that match other rips

A flagged track whose verdict is matches is **repaired**: the app could not settle it alone, and other people's rips say the audio is right. It does not need checking. It is left out of every "need checking" count, Try those again does not read it, and a disc with no other flagged, unreadable or failed item counts as having none.

It stays marked repaired until the person has listened and says so. Rating each of its sections 1, or **Sounds fine** where the window offers it, clears the mark for good and needs neither the disc nor the drive. The app does not try to tell whether a clip was played. Reading the track afresh and keeping the new audio clears what was said, along with the old regions and verdict.

## When reading completes

This is the moment the person may swap discs.

| Disc | Sound | Notification | Tray |
|---|---|---|---|
| Named, nothing flagged | Done | "<Artist> – <Album> is read. Next disc." | Opens if eject is on |
| Named, items flagged or unreadable | Done | As above, plus "N need checking" | Opens if eject is on |
| Needs a name | Needs-a-name | "Needs a name — check the label" | Always opens |
| Name not known yet (the lookup got no answer) | Needs-a-name | "Couldn't look this one up — check the label" | Always opens |
| Nothing could be read from it | Problem | The reason | Always opens |

The three sounds (done, needs-a-name, problem) are distinct from one another.

A lookup still in progress when reading completes is given up to 10 seconds to
finish before the row is chosen.

**Unanswered lookups are asked about too.** If the lookup later fails to
identify the disc, the label will be needed, and by then the disc would be back
in the stack. So the question is asked while the disc is in hand. If a later
retry identifies the disc confidently before the person has answered, the name
is applied and the question is withdrawn.

For a disc that needs a name, the naming question opens at this moment and comes
to the front. Only one question is on screen at a time: it is always for the
disc that has just come out of the drive, and says so. A question still open for
an earlier disc is closed and that disc stays in the needs-a-name list. **Later**
closes the question the same way. Inserting the next disc does not close or
block it.

While such a disc is still being read, the main view shows "This disc will need
a name when it finishes".

**If the tray does not open**, Session tries once more after 2 seconds. If it
still does not, the notification and main view say "Open the tray and take the
disc out". Everything else proceeds.

With eject off, the main view shows the disc that has been read as "Read — can
be removed" until it is taken out.

## When a disc completes

No sound when everything was placed. The disc's entry changes to finished.

If any item failed to be placed, Session plays the problem sound, shows a
notification naming the album and how many items failed, and lists the disc
under problems with **Try all again**, which re-runs encoding and placement from
the kept working files without the disc. One failed audio track can also be saved
again alone. Every file of a track tried again is made again, so an earlier file
left in the library is replaced.

## Problem discs

A disc is listed as a problem when no handler claims it, when it has no
identity, when a handler stops with an error it cannot recover from, when the
drive stops being able to read it (**Gave up**), when nothing at all could be
read from it, or when items failed to be placed. Session:

1. asks Diagnostics for a problem report;
2. records the reason and report path;
3. plays the problem sound and shows a notification with the one-line reason;
4. opens the tray, if the disc is still in the drive;
5. adds the disc to the problem list.

A disc the drive gave up on keeps its `reading` state and everything read so
far; putting it back in continues it.

## What the person can always see

| List | Contents | Actions |
|---|---|---|
| Now | The disc being read: per-track state and progress; what the app is waiting for, if anything | |
| Finishing | Discs read but not yet complete, with items remaining | |
| Needs a name | Discs waiting for the person, each with track count, total length, time inserted, any partial on-disc text | Open the question |
| Unfinished | Discs in `reading` that are not in the drive and not set aside: "put it back in to continue" | Forget this disc |
| Problems | Time, reason | Open report, copy report, Try again (when items failed) |
| Finished | Every finished disc with at least one placed item, newest first, searchable by name, with flagged and not-checked tracks marked | Wrong album?, Make report |

**Forget this disc** sets the disc aside. Its working files are deleted, its
queued encoding and placing are cancelled, its space reservation is released,
and it leaves the Unfinished list. Its record stays, with every item in `read`
or `reading` returned to `pending` and unreadable and failed items left as they
are, so its library files still belong to it. If the
disc is ever inserted again it continues from there instead of starting a
second copy of the album.

**Picking while it reads.** A disc that needs a name and has candidates offers
them in the main view as soon as the lookup answers, one press each, with a
notification so it is noticed while the disc is still in the person's hand.
Nothing waits for the answer: the rip carries on, the pick names the files
already saved and those still to come, and `None of these` opens the full naming
question. A disc still unnamed when reading completes is asked about as usual.
The choices are in the main view rather than a window that opens by itself,
which would take focus from whatever the person is doing.

**Wrong album?** opens the naming question for a named disc. It does not need
the disc.

**Edit songs** gives the songs of a named disc the titles, artists and genres
the person types (`../naming/naming-design.md`, *Editing songs*). It does not
need the disc either.

## Start over

Resuming is the default for an unfinished disc, and almost always right. Start over is the person's way to say otherwise: for an unfinished disc in the drive it throws away what was read but not yet placed and reads the whole disc again, with the Verify setting and output formats in effect at that moment. It behaves like Rip again in what it keeps: files already in the library stay until their freshly read versions replace them, and the disc's naming is untouched. A finished disc has Rip again instead.

## Jump and skip

While a track is being read, Session offers to jump 5 seconds ahead in it or to
skip the song, and passes the choice to the rip pipeline, which says what each
leaves. Until the reading has acted on it, Session says that it is waiting for
the drive, so a press during a stall is seen to have been taken. Neither asks for
confirmation: what was passed over can be read again.

## Activity list

Session keeps the last three things that happened to the disc being read, newest first, each stamped with the time: the activities the rip pipeline reports, a track being read and handed to encoding, a track being saved, and the drive dropping away and coming back. It is a glance at what the app is doing now, not a history: it is not stored, starts empty each run, and on a rough stretch of disc older entries simply fall off. Entries are structured; the window words them.

## The last disc

A disc ejects when it is read, which is when the person wants to see how it went. While no disc is in the drive and none is being read, Session provides the last disc: the disc that left the drive last, as a finished disc is described (name, items, ring, figures, sizes, disc map, lookup outcome), with the time it came out, the figures of the disc being read and its read speeds. It need not be complete: a disc just out is often still being encoded.

A disc whose drive stopped being attached has no time it came out. A disc with no record (unrecognised, or held for lack of space) leaves no last disc, and neither does a disc set aside by Forget this disc. A disc taken out before Session has identified it leaves the one before it in place. Before any disc has left the drive since the app started, the last disc is the finished disc inserted most recently, with no time it came out.

Time on disc, time spent re-reading and extra reads are the totals in the disc's rip figures, over every run of the app, where the record has them. The read speeds are those of the last five minutes of the disc's reading, as they stood at its last report in this run; they do not age.

## Disc ring

For the disc in the Now view Session provides the makings of a progress ring: one segment per track or file, weighted by its size so a long track is a long arc, each with how much of its work is done and where on it reading was troubled. A track's work is reading, checking and saving, so its share grows through all three: with Verify on, the first pass takes it to 0.45 and the check to 0.9; without, reading takes it to 0.9; being placed completes it. Marks come from the disc record, recovered regions and flagged regions alike, so a disc looked at again after a restart draws the same ring. While a track is being read, its marks come from what that read has found, the regions it has set aside as well as the spots it has matched, so a spot settled by vote shows as voted from the moment it is settled and never as agreed. On a track being read again, the earlier read's flagged regions are left out of the marks until the new files are placed or the new read is given up.

## Disc figures and speed history

For a wide window the main view has room to show how the disc is going in numbers. Session gathers them for the disc in the Now view: time spent and a rough time left, counts of recovered and flagged spots from the disc record, those of a read under way included, how many extra reads the disc has cost and how long re-reading took, what has been saved in each format, where on the disc the laser is, and the last five minutes of read speeds. Counts that come from the disc record survive a restart; the rest describe this run of the app and start again with it. Time left is described under Stages and what is left.

## Audio read

The disc figures also carry how much of the disc's audio has come off the disc and how much there is, both in bytes: a sector is 2,352 bytes. A track counts in full once its first pass is over, and in proportion while that pass runs, so the figure measures how much of the music has been got. The check pass and extra reads add nothing, since they fetch audio already counted; the extra reads have their own count. A track that could not be read adds nothing. The figure follows from the disc record and the progress reports Session already has, so the rip pipeline reports nothing new and a disc looked at after a restart shows the same amount.

Past the first read, the figures also give the audio read again: everything the drive has delivered since the first read ended, re-reads and reads from elsewhere included. The rip pipeline counts it and sends it with each read speed, so it starts from nothing again when the app is restarted. While a repair is being worked out the drive is idle, so Session provides no speed.

## Stages and what is left

The Now view names the stage the disc is in and what is left of it:

| Stage | Shown |
|---|---|
| First read | `Reading every track — 4 of 10` |
| Second read | `Second read — 2 of 5 tracks left` |
| Rounds | `Re-reading 37 spots — round 2 of up to 8` |
| Finish | `Saving` |

Spots set aside for stalling the drive have their rounds after all the others,
so the round number starts low again and their reads take far longer than the
average. While only they are left, no round is given and no time left is
estimated.

While a repair is being worked out, at the end of any stage, the drive is idle
and the view says a repair from other copies is being tried.

With it, the outcome of the last repair try: not needed, rebuilt, not yet
possible, or not available for this disc.

Time left is for the current stage, from the average time its reads have taken so
far; in the rounds it is the reads still possible at that average, and is worded
`at most`, since a repair or an agreement ends them sooner. It is shown however
long it is.

**Stop here and keep what I have** is offered for the disc being read once its
first read is over, with a question first.

## Rebuilt tracks

A track changed by repair is **rebuilt**, with its count of matching rips, the
number of samples changed, the number of places, and the share of the track that
is as read. It does not need checking. **Repair from the CUETools Database** is a
setting, on by default, stored with a disc when it is started like Verify.

A track a repair could not prove may come with **attempts** to hear: for each, the
places it changes, each with its clip as read and as the attempt makes it. Once
the disc's reading has ended the person may choose one by ear, or go back to as
read. A chosen attempt is shown as chosen, and the track keeps its spots and its
verdict, so it is never taken as matching.

### Parts the person marks, and best guesses

The app's own sections miss what a misplaced read hides: two reads that agree
by chance sound like a skip, and nothing flags them. So the person may **mark a
part** of any placed track of a finished disc that does not match other rips,
outside the sections already offered. A marked part is a section like the
others, rated and split the same way, and its ratings count the same; marking
alone settles nothing and adds no label. Removing it drops what was said of it,
going back to as read first where a guess is in.

For a section of flagged spots, a stretch to confirm or a marked part, the
person may have the pipeline put in a **best guess** and go back to as read, one
part at a time. Rebuilt places are proven and take no guess. A guess leaves the
track's spots, verdict, ratings and label as they are: it is a choice made by
ear, not a repair. Reading the track afresh drops its marked parts and guesses
with its ratings, since they describe the old audio.

The person may ask instead for an **AI guess**. The first one on a disc has the
pipeline learn the disc's sound first; Session shows how far learning has got
on the part that asked, lets the person stop it, and puts the guess in when it
ends. Learning never runs while a disc is read: it is refused then, and stopped
if a read starts. A disc whose tracks match no other rips has nothing to learn
from, and Session says so instead of offering it. Asking for one kind of guess
where the other is in takes that one out first.

## Speed while nothing is read

The pipeline reports a speed only when audio arrives. When the drive is stuck on a spot nothing arrives, and saying nothing would leave the speed line and chart blank just when the person most wants to know what is going on. After five seconds without a report Session therefore states the speed as zero, with a reason, and fills the history every two seconds so the chart shows an unbroken line along the bottom.

## Trying a repair again

Session offers it for a finished disc where repair and comparing are on for the
disc, the database is not known to lack it, the disc is not being read, and some
saved track is neither proven nor said to sound fine and is flagged, differs
from other rips or has attempts. One try runs at a time. Session provides how
far it has got, the step it is at and the rips whose data it is checking, and
then what came of it, which it keeps until the disc is tried again or the app
closes.
While it runs, an attempt cannot be chosen for that disc. A repaired track's
damage mark is taken off once its new files are saved.

## Output formats

Settings hold which of MP3 and FLAC are made from audio CDs: both by default, never neither. Like Verify, the choice in effect when a disc is started is stored on the disc and governs it from then on, so a change reaches only discs started afterwards. Ripping a disc again in full takes the choice in effect at that moment; files of a format no longer chosen stay in the library as they are. Discs whose files are copied are unaffected.

## Read speed

The Now view carries the read speed the rip pipeline last reported for the disc being read: the measured speed, the drive's maximum if known, and the reason if one was given. The maximum a drive states for a disc is its own forecast and can fall short, so once a higher speed has been measured on the disc that becomes the maximum, up to the drive's best. It is absent while reading is paused for any waiting reason, when no audio track is being read, and for discs whose files are copied.

## Waiting states

Whenever reading is not progressing, Session shows one reason. When several
apply, the first in this order is shown:

1. "Not enough space on <drive>"
2. "CD drive disconnected — waiting for it to come back"
3. "CD drive not responding — waiting"
4. "Disc removed — put it back to continue"
5. "This computer's disk is nearly full"
6. "Waiting for encoding to catch up"
7. "Waiting for a disc"

Two conditions do not stop reading and are shown alongside whatever else is
happening: "Save drive disconnected — files will be written when it returns" and
"Save drive is full — files will be written when there is room". Each plays the
problem sound once per save folder when it begins, however many discs wait on
it.

Session does not wait for something else to happen before noticing the save
drive. While any disc is unfinished it asks Library every 10 seconds whether
each such disc's save folder is reachable and whether there is room for the
files waiting to be written, so a drive pulled out while nothing is being
written is shown within seconds, and the message goes away as promptly when the
drive is back.

## Running and closing

- Only one instance of the app runs; starting it again brings the existing
  window forward, and starting Session tells the new instance that it must exit.
- While any disc is in `reading` or `read` state and able to progress, the app
  asks Windows not to sleep.
- App start, with the settings in effect, and app stop are logged.
- Closing the app needs no confirmation and is safe at any moment. If work is
  unfinished, a notification says how many discs will continue next time.
- At start, before anything else: stale temporary files are removed, pending
  renames and retags are completed, unplaced items are queued, and lookups due
  for retry are scheduled.

## Threading

Session runs on a thread of its own, which takes one piece of work at a time from a queue. All of Session's state is touched on that thread and nowhere else: events raised elsewhere are posted to it, no await leaves it, and the components Session calls start there. Nothing on it needs a lock against the window.

The window never calls Session directly. It is given a stand-in that offers the same requests:

- **The view** is the last one Session handed over, held on the window's side. Reading it costs nothing and waits for nothing. A view is not changed once handed over.
- **A request** is queued for Session's thread, and requests are begun in the order the person made them; a long one, such as a search, does not hold up those after it. Its completion reaches the window only after a view showing its effect has, so a control that shows what Session gives does not flick back to its old value. A failure reaches whoever made the request.
- **What Session asks of the window** (a notification, a sound, the naming question, coming forward) is delivered on the window's thread, in the order asked, after any view that was due before it.
- **Progress of a search** reaches the window on its own thread.
- **A request from a naming question** carries which question it was made from. The window can act on a question in the instant before it hears that the question has been replaced, and such a request must not land on the new one. It is dropped: the last thing typed in that instant is lost, what was typed before it is kept, and a pick is not reported as failed.

### How often the window is told

A disc being read changes something on screen about a hundred times a second, more than anyone can see and more than the screen can show. Session hands over a new view no sooner than 100 ms after the last, gathering what changed in between into one, and never holds a change longer than that. A view answering the person's own request is not held. Once a second a view is handed over even with nothing changed, because times shown move on by themselves and a read stuck on one spot reports nothing.

A view is gathered only when it is about to be handed over, so changes that are combined cost nothing. If gathering one fails, the error is reported once and gathering is tried again a second later, until it works.

### Starting and ending

Whether another instance is already running is settled before the window is shown, so the window waits for that one answer. Closing is a request like any other. When Windows is ending the session there is no time for a full close, but the window waits up to two seconds for the stop to be recorded.

## Details that fix the outcome

**Settings are checked at two moments only:** when the app starts and when
Start is pressed. A drive or save folder that goes away while the app is running
never throws the person back into setup; it shows as a waiting reason or a
save-drive message, and reading carries on or resumes by itself.

**Setup opened from the main window** does not interrupt a disc being read (the
drive and folder choices are locked meanwhile). A disc that arrives while it is
open waits. Cancel closes it with nothing changed; on Start or Cancel, a disc
waiting in the drive is treated as arriving.

**Verify is per disc.** A change applies from the next disc started.

**A disc with two parts.** Each part is named on its own. The disc as a whole
needs a name if any part does; otherwise it is a could-not-look-up disc if any
part's lookup is unanswered; otherwise it is named. Each part gets its own
naming question, audio tracks first. Notifications name the disc by its audio
tracks' album, or its files' when there are no named tracks.

**Lookup at the end of reading.** A lookup still running 10 seconds after
reading completes is treated as having given no answer. A disc already named
from its own text is named; its year-and-cover lookup is never waited for.

**One naming question.** Whatever opens a question, it replaces the one that is
open. What the person had typed in the replaced question is kept and shown again
when it is reopened.

**Listing a problem is one procedure**, done once per listing whatever the
cause: report, reason, problem sound, notification, tray, list entry. A disc
that completes with failed items is listed this way with a Try again action; a
disc on which nothing could be read is listed this way and gets no done sound. A
disc with an identity has one problem entry at a time: listing it again replaces
the entry. A handler stopping does not list the disc at once: Disc handlers
reports the problem after the disc's other handler has finished, and that report
is what triggers the listing. Entries are cleared when the cause is: resuming a
disc clears its entry, as does Try again leaving nothing failed.

**Not enough space** as a waiting reason applies only to an arriving disc that
cannot be started. A disc being read is never paused because the save drive is
full; that is a save-drive message, shown as a second line beside the status.

**A capped file listing** is stated in the disc's notification and entry: how
many items were not examined.

**At start**, pending renames and retags are completed for discs whose own save
folder is reachable. Those of a disc whose save folder is away wait for it, and
do not hold up accepting discs.

**Dates** in messages use the system short date format.

## Disc map

The disc record keeps only the stretches of a track that had trouble, with everything between them implied good. Session turns that, with each track's progress, into one list of runs for the whole disc — a start sector and a status, a new run only where the status changes — so a clean disc is a single run and a view can draw any disc by reading the list in order. While a track is being read again, the rip pipeline says how far its second read has got and which stretches there have not agreed yet, so the list shows what has really been read once, what has agreed and what has not.

## Rip figures

The time a disc took, how much of it went to re-reading, and how fast it read are known only while it is processed, so Session adds them up as it goes and keeps them in the disc record; the finished list reads them back. The kind of each spot needs no extra record: it follows from which regions cover it.

A disc is named in lists, messages and notifications as artist and album. A disc
of a set has its number after them, `Artist – Album – Disc 1 of 2`, so that the
discs of one album can be told apart.

## The disc's cover

The Now view carries the cover standing Naming gives for its disc, and is renewed
whenever that standing changes. A search for a cover, and the use of a picture,
go from the Window through Session to Naming, naming the disc. Neither stops,
slows or restarts the reading.

Finished entries, the last disc and problem entries of a recorded disc carry the
cover standing too, with whether the save folder's volume is away and whether a
found cover is still to be written into the files. While any naming result waits
to be written, Session looks every 10 seconds at whether those discs' save
folders are reachable, a finished disc's included, so that Library notices one
coming back and the writing is completed without restarting the app.

## Disc details

The window asks Session for a disc's record to show its details, and asks it to
look the disc up again; Session then says the view has changed, since a lookup
that finds nothing new changes no naming status.

The barcode and ISRC are read for audio discs still without a name, once nothing
else wants the drive: when reading completes, or when such a disc arrives already
read, in both cases before the tray opens. A failure there changes nothing about
how the disc is finished. A reading asked for while the codes are being read has
the drive: the request is abandoned and the disc stays in.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| When to signal and eject | At reading complete | At disc complete | The disc is not needed after it is read; waiting for encoding would idle the drive. |
| Second signal at disc complete | None unless something failed | A second "finished" sound | Two sounds per disc teach the person to ignore them. |
| A needs-name disc ignores the eject setting | Always ejects | Honour the setting | The question is only answerable with the label visible. |
| A disc whose lookup got no answer | Ask at eject; withdraw the question if a retry succeeds | Retry silently later | If the retry comes back uncertain, the label is needed and the disc is gone. |
| Joining pieces rated differently | The joined piece is unrated | The worse of the two; the first one's | The person has not said how the two sound together, and the app does not make up a rating. |
| A partly fine split section | Counts as damaged in full | Count only the pieces not rated 1 | One rule covers spots cut by a divider and pieces without a spot. |
| Rating a split section as a whole | The split goes | Give every piece the rating | What was said is about the section, so pieces no longer say anything. |
| Several discs needing names | One question on screen, always for the disc just ejected | One window per disc | With several windows open, a label is easily typed into the wrong one. |
| Re-inserting a finished disc | Show "already ripped", do not eject | Eject at once; rip again | The person may have inserted it on purpose; ejecting takes the choice away. |
| Replacing files on a re-read | Only when the new version is placed, and for flagged retries only if it is better | Delete the old files first | A failed second attempt must not cost the result of the first. |
| Not enough space | Leave the disc in, do not start | Start and stop when full | Partial albums on a full stick are worse than a clear refusal. |
| Save drive away | Keep reading; hold the files | Stop reading | The disc and the save drive are independent; the local working files absorb the gap up to the disk-space floor. |
| Where Session runs | A thread of its own, with a stand-in for the window | Locks inside Session; only the drive reading moved off the window's thread | Session keeps its one-thread rule and needs no locks; the window cannot be held up by any of its work. |
| Telling the window of changes | At most every 100 ms, on Session's side | Every change at once; the window discarding what it cannot keep up with | Views that would never be seen are not gathered at all. |
| Problem at placement | Reported when the disc completes | Reported per file as it happens | One report per disc is easier to act on than a burst of alerts. |
| When the disc codes are read | After the tracks, for unnamed discs, before the tray opens | With the disc description, delaying every rip; during reading, seeking away from the audio | Cannot slow or disturb a rip, and only unnamed discs show them |

## Open Questions & Future Decisions

### Deferred
1. Whether the sounds should be configurable or mutable.

## References

- `docs/high-level-design.md`
- `docs/intent/disc-handlers/disc-handlers-design.md`
- `docs/intent/disc-record/disc-record-design.md`
- `docs/intent/diagnostics/diagnostics-design.md`

## Asking for a dirty disc to be cleaned

The offer made during a struggling first read is shown and notified, and taken
up or turned down from the window. Setting a disc aside, by the offer or at the
end of the first read, ends the reading with the disc still unfinished, ejects
it even where ejecting when read is off, and says what to do until a disc is put
in. Any other disc put in is read as usual; the one set aside carries on when it
returns.
