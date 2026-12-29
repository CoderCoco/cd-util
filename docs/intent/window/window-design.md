---
parent: high-level-design
prefix: UI
---

# Window

## Context and Design Philosophy

The window is what the person sees. It is glanced at from across a room far more
often than it is operated, so its first duty is to make the current state
obvious at a distance: what is happening, whether anything needs them.

It holds no decisions. Everything it shows comes from Session; everything it can
do is a request to Session. View models are plain objects that tests can drive
without a screen.

## Staying responsive

The window's thread does two things: draw, and answer the person. It holds no work of Session's (see `docs/intent/session/session-design.md`, Threading). What it is given by Session it takes up behind painting and input, so that however fast a disc is being read, a click, a change of focus and the next frame of the chart come first.

Dragging the window's edge asks for a new layout at every step, and a step is meant to fit one frame of a 60 Hz screen, 16 ms. Laying out words is most of the work, so it is not done more than it has to be:

- What depends on the width is chosen from the width on offer, before anything is laid out for it. Chosen from the width a view turned out to have, it would come after a layout that is then thrown away.
- Words that fit on their line are measured with all the room they want and placed at their own width, so a wider or narrower line is nothing new to them. Only words that have to wrap follow the width.
- A list lays out the cards in view, and leaves those kept above and below until the width has stood still for a fifth of a second.

The step from two areas to three is the dearest, since every area changes at once.

## Where the window opens

The window opens where it was left: position, size, screen and whether maximized,
saved as it closes or as Windows ends. The placement is the window's own affair
and is kept in `window.json` in the data folder, apart from the settings Session
owns. Losing it costs nothing, so it carries no version and an unreadable file is
ignored. A screen that has since gone must not take the window with it.

## Views

### Setup

```
┌ ◎ CD Ripper  (● Reading audio CD · F:)       Drive F:  Save to I:\  Free 212 GB · ~470 discs  ⚙ ┐
├───────────────────────┬──────────────────────────────────────────┬──────────────────────────────┤
│ [cover] Album    (71%)│ (Finishing 1)(Needs a name 2)… [Filter]  │ This disc     Album · Artist │
│         Artist        │ ┌──────────────┐ ┌──────────────┐        │ ┌ Disc ring ┐ ┌ Disc map ┐   │
│ ┌ Right now ────────┐ │ │ card         │ │ card         │        │ └───────────┘ └──────────┘   │
│ └───────────────────┘ │ └──────────────┘ └──────────────┘        │ ┌ Read speed ─────────────┐  │
│ ✔ 01 Track name       │ ┌──────────────┐ ┌──────────────┐        │ └─────────────────────────┘  │
│ ◐ 02 Track name   71% │ │ card         │ │ card         │        │ time · spots · reads · spin  │
│   03 Track name       │ └──────────────┘ └──────────────┘        │ ┌ Saving ─────────────────┐  │
└───────────────────────┴──────────────────────────────────────────┴──────────────────────────────┘
```

- The status line shows the single current state or waiting reason, in words,
  with a colour: working, waiting on the person, problem.
- Track states: not started, reading, checking (second pass), read, encoding,
  placed and checked (✔), placed but not checked (○, when the disc's Verify mode was off; copied files are always checked),
  flagged (⚠ with the kind and time of each region), failed.
- While Session offers **Rip again** for the disc in the drive, the view offers
  it. Trying flagged tracks again and trying failed items again are one button,
  **Try all again**, which saves what failed before reading what has spots. A
  selected track row has **Try again** where something is wrong with the track,
  saving it again where its save failed and reading it again otherwise.
- In the Problems list each section of a listed track is rated on its own, so a
  track can be worked through a stretch at a time. A clip is kept short enough to judge: spots 4 seconds or more apart
  are heard separately, with 2 seconds either side, so no clip runs into the
  next.
- A track with something to rate is settled by its ratings alone. A saved track
  with spots to check, or audio that differs, that cannot be rated offers
  **Sounds fine** on its selected row. A listed track with no spot to point at is
  played whole. What a rating of 1 last settled in the Problems list is named
  there with **Undo**, and a selected row said to sound fine offers **Undo sounds
  fine**.
- Unfinished entries offer **Forget this disc**. Finished entries offer **Wrong
  album?** and **Make report**, and typed text filters them to those whose artist
  or album matches, ignoring case.
- Each list below opens in place. A count greater than zero for *Needs a name*
  or *Problems* is emphasised.
- ⚙ opens settings: change drive and save folder (disabled with a reason while
  work is in flight), Verify, eject when read, open reports folder, open log
  folder.

### What album is this?

```
┌ What album is this? ───────────────────────────┐
│ The disc that just came out                    │
│ 15 tracks · 58:12 · inserted Dec 23, 3:42 pm   │
│                                                │
│ Possible matches:                              │
│   ( ) Artist A – Album One (1998)              │
│   ( ) Artist B – Album Two (2003)              │
│                                                │
│ Or type it:                                    │
│   Album  [                         ] [🎤]      │
│   Artist [                         ] [🎤]      │
│                              [Search]  [Later] │
└────────────────────────────────────────────────┘
```

- The first line says which disc the question is for: "The disc that just came
  out" when opened by a disc finishing, otherwise the time it was inserted. Beneath
  it the window says why a name is asked for: no match, the lookup site
  failing with its error, no connection, or no answer in time.
- Only one question window exists at a time.
- Choosing a candidate and confirming applies it.
- **Search** shows that it is searching, and any further attempt, then its
  outcome, and lists results in place of the candidates; each shows artist,
  album, year and track count.
- **Use this name anyway** is shown whenever the Album box has text other than
  whitespace.
- The **Disc number** box is for one disc of a set and is left empty otherwise. It
  takes digits only and applies to **Use this name anyway**; a picked match
  brings its own number.
- 🎤 shows each stage beneath its box — getting ready, listening, working out
  what was said — and can be clicked again to stop.
  It is disabled, with the reason on hover, when speech is unavailable. Text it
  produces replaces the contents of its box and is selected for editing. When
  nothing was heard it shows "Didn't catch that — try again" there; when
  listening failed it shows the reason there.
- **Later** closes the window.
- The window appears in front of other windows when opened by a disc finishing,
  and does not take keyboard focus from another application.

### Problem details

Shows the reason, the time, and **Open report** and **Copy report**. Copy places
the full report text, obtained from Session, on the clipboard. Both are disabled
when the problem has no report path.

### Disc ring

Beside the disc's name sits a ring that stands for the whole disc: one arc per track, long tracks long, filling clockwise as each track is read, checked and saved. Trouble is drawn where it happened: yellow where a spot needed re-reading and came out matching, orange where a spot is marked for the person to check, a red arc for a track that could not be read. The ring is small, so marks have a minimum width; it is a picture of how the disc went, and the track list holds the detail. Only the overall percentage sits inside the ring; the count of tracks done sits beside it, where it has room.

### The areas of the window

The window has a bar along its top and up to three areas under it, each with one job, so that nothing the person has learnt the place of moves when a rip starts or ends.

- **The disc**, on the left: the disc in the drive with its cover, ring, what it needs from the person, its tracks and what is happening right now; with the drive empty, a line asking for the next CD and the last disc.
- **The lists**, in the middle: one tab for each of the five lists, and the open list's cards.
- **The figures**, also called the dashboard, on the right: the disc's ring large enough to read the marks, its map, the read speed, tiles for time, trouble spots, extra reads and an estimate of the disc's spin, what has been saved in each format, and totals for this run.

| Width of the window | Areas |
|---|---|
| from 1,900 | the disc 600 wide, the lists, the figures 700 wide |
| from 1,000 | the disc 420 wide, the lists; the figures are a tab, **This disc**, before the lists' tabs |
| below 1,000 | one at a time: **This disc** shows the disc, the other tabs a list |

The widths of the disc and the figures are fixed and do not depend on whether a disc is being read, so the lists keep their width. In a wide window the middle always has a list open, the Finished list to begin with. Where one area is shown at a time and a list is open, the **This disc** tab takes the needs-attention colour while the disc is asking for a name or to be cleaned, since the question itself is out of sight.

Everything about the disc scrolls together where it does not fit, except the heading that says which disc it is and the *Right now* card, which stands directly under that heading while there is a current step. Before anything has to scroll, the track rows give up height, from 38 units down to 24. In a window too short to hold both, the *Right now* card gives its room to the tracks.

Drives do not report how fast the disc turns, so the spin is worked out from the read speed and how far out the laser is, and is labelled an estimate.

A track with many spots to check says how many on its row and lists them when selected, so a rough track does not push a column of times across the window.

### Current step

A person watching a drive grind on one spot for a minute needs to see at a glance that something is happening, what it is, and whether it will get past. The *Right now* card answers with a short headline naming what the app is doing and one line under it: the place (the track and the position in it, which moves along during a read), and the try, as `try 4 of 8` beside a row of marks, or what ends a wait; and how long it has been at it once that passes three seconds. Steps follow one another several times a second while differences are being settled, so the card keeps one size for all of them: nothing is added or taken away, only the words change, and a headline too long for the card shrinks instead of wrapping. Positions are written to a tenth of a second throughout, because chunks are about a third of a second long and neighbouring spots must not read as the same one.

What happens next is a tip on those two lines. It is given only for what the app does in every case of that step.

| Step | Headline | Beneath it |
|---|---|---|
| Hanging on a spot (a re-read or retry in the rounds, quiet for 15 seconds) | Stuck on a damaged spot | Next: Moves on if it can't get through, and comes back later if it has a try left. |
| Retry | Waiting for the drive to read a spot | |
| Re-read | Re-reading a damaged spot | Next: Stops once reads agree. If they never do, the spot is marked for you to check. |
| First read | Reading for the first time | |
| Second read | Checking against the first read | Next: Anything that differs is read again later. |
| One sector at a time | Reading a spot one small piece at a time | Next: A piece it still can't get is left silent and marked for you to check. |
| Silent audio tried again | Trying again for missing audio | Next: Keeps the audio only if two reads agree; otherwise the silence stays. |
| Repair | Working out a repair | The drive is not needed for this. |
| Drive away | Waiting for the drive to come back | Next: Carries on when the drive answers again. |
| Save drive full | Waiting for room on the save drive | Next: Goes ahead once there is room on it. |
| This computer's disk full | Waiting for room on this computer's disk | Next: Carries on by itself once there is room. |
| Conversion behind | Waiting for conversion to catch up | Next: Carries on by itself once there is room. |
| Starting over | Starting this disc over | Waiting for the drive to finish what it is doing. Next: Reads the disc again from the beginning. |

The speedometer card states the speed, the drive's limits and the audio read, so this card does not repeat them. Where the window shows no speedometer (a narrow window, or a list open at middle width), the card states the current speed itself (`Speed`: `3.0 MB/s · 18x`) and, beside it, the audio read as the dashboard words it (`Read from this disc`, or `Read again to check`), so that both are always somewhere to be seen. Otherwise it names only why the drive is going slowly where the headline does not already say it (`Speed`): that it was slowed after a read problem or that the drive has limited it for this disc. An ordinary read at whatever speed the drive picks has nothing to add.

While there is a step the card stands above the disc's scrolling part, under the heading that names the disc, with an accent edge and its headline in large type. A spot the drive is hanging on, and a retry that has run ten seconds (the point at which the pipeline treats the spot as hopeless), turn the card to the needs-attention tone. With no step the card stands at the foot of the disc's area as a plain card whose headline is the status line.

The card carries `Open log`, which opens the log file being written: the running record of what the app has been doing is read in the program Windows opens such files with. The settings panel's `Open log folder` reaches the earlier files too.

### Finished discs

A finished disc is where a person judges how damaged it was, so it keeps the picture the rip had: the ring, the figures, and the count of spots by how each was settled. An open card shows the ring and one line on how the disc compares with other rips; the counts, the figures and the colour key are under `Rip details`, folded until asked for, so the tracks are what the card leads with. Spots are coloured by hue, in order from certain to lost — green, teal, blue for audio confirmed by matching reads; yellow and orange for audio worth listening to; red for a gap — because shades of one colour cannot be told apart on a thin ring.

Its tracks are rows that open, folded until pressed. An open track with something to hear is the same block as under Problems, so that rating works in one way wherever a track is met; a track that needs nothing is one line with `Verified`, and opens to a player of the whole song. The whole row is the button. A row never opens or folds by itself: rating the last section of a track must not take the player away from under the pointer. An open row shows its players and no more words than their ratings. Under its one `Details` link are the track's damage note, how it compares with other rips, its counts, what repair changed, every spot by position with those of one kind run together on a line, the players of spots lying outside every section, and reading the track again, so a badly damaged track does not flood the list.

**Players are made only when asked for.** A damaged track can have well over a hundred sections, and a player with its ratings for each of them at once is tens of thousands of controls to make, lay out and keep up to date. So a track's block, like its row, is folded until pressed, holds no player while folded, and once open shows ten sections with `Show more` for the next ten. The same goes for the play buttons under the last disc's selected track. What is open and how far it has been shown stays as the person left it.

```
│ ▾ 03  Low Tide Letters        repaired: 6 places · matches 109 … │
│   (section players)                                              │
│   Details                                                        │
│ ▸ 04  The Ferry Home                                 ● Verified  │
│ …                                                                │
│ Put it back in to rip it again [Rip again] Wrong album? [Make report] │
```

`Read this track again` and `Rip again` need the disc, so they work while it is in the drive and nothing is being read, and otherwise stand disabled beside the reason. The Now view's offer for the same disc decides, so the two never disagree.

### Editing songs

`Edit songs` stands beside `Wrong album?`, on a Finished card and on the last
disc, for a named audio CD. It opens one list of the disc's songs, each with its
number and a box for title, artist and genre, filled with what the song has now.
The genre box offers the genres already used on the disc and also takes any
word. `Save` applies every change at once, so the files are rewritten once;
`Cancel` changes nothing. The list needs no disc. Tabbing into a box selects all it holds, so typing replaces it; a click
puts the caret where it was pressed.

Closing the list by accident, with `Esc`, the title bar or by opening another
disc's list, keeps what was typed: it is there when the list is opened again in
the same run of the app, and the list says so. `Cancel` throws it away. A box
whose song has been renamed some other way since shows the new value instead.

```
Edit songs · 2006 FOCA National Basketball Tournament
     Title                  Artist             Genre
01   [Opening Ceremony    ]  [Various Artists]  [Spoken   v]
02   [Track 02            ]  [Various Artists]  [         v]
…
                                        [Cancel]  [Save]
```

### Trying a repair again

The open Finished card and the last disc show **Try repair again** at their foot
where Session offers it, with a few words under it. While the try runs they
name the step (reading back the files, checking the repair data, searching the
unsure spots) and how far it has got, so that a try that ends within a second
still shows it ran. Afterwards they stay until the next try and say in a few
words what came of it, or why it could not be made, and which tracks have
attempts to listen to. The full detail is on hover: where the arithmetic is
done, whose repair data was checked, and for a result that proves nothing how
close it came, as the parts of the disc mended out of all of them. None mended
means the damage is spread over the whole disc, and reading it again is the way
on.

```
[ Try repair again ]
Checking repair data… 40%

[ Try repair again ]
Couldn't repair. Attempts on tracks 2, 3.
```

### Disc map

The ring shows tracks; the disc map shows the disc. It draws the audio as a spiral from the centre outward, as a disc is written, coloured run by run from Session's disc map. A disc holds far more sectors than a screen has pixels and some twenty thousand real turns, so a full disc's spiral is drawn with 110 turns, trouble is drawn at a minimum size, and the worst status wins a shared pixel; zooming shows finer detail. Audio changes colour as it is read again: the drive's reads of a stretch either agree or they do not yet, and "read once" is kept for audio that has had one read. Distance from the centre is true to a CD's: audio starts 25 mm out and the radius follows from the sector's number at a CD's usual density, so a short disc leaves its outer part empty, filled in a colour of its own as `No audio`. A disc holding more than fits at that density ends at the edge. Discs differ a little in density, so the radius is good to a couple of millimetres. Angle is not true, since the drive does not report how a disc is wound, so spots that line up across turns say nothing about a scratch's shape.

The map is painted as one picture: each pixel of the screen is asked which sector it shows and takes that sector's colour, or none. The cost of a redraw then follows the size of the window, not the length of line in view or the number of runs, so wheeling and dragging stay smooth at every zoom. Track marks and their numbers are drawn over the picture.

While the disc is being read the map marks the sector the drive is on: the spot being tried again where the current step is one, else the position of the pass. The mark is a ringed dot of fixed size, so it is found on the whole disc as easily as close up, and it is a layer of its own, so its movement never repaints the disc. The view does not follow it; a person who has zoomed in to look at a spot stays there.

Session gives the position a few times a second at most, and the mark would visibly hop at that rate, so it travels along the spiral from where it is to each new position, taking as long as the position took to arrive. It therefore trails the drive by one update. A move backwards or a long way forwards is a jump to somewhere else on the disc, and the mark goes there at once.

A ring does not look like something to press, so the words `Open disc map` sit with every ring as a link that opens the map, and the ring opens it too.

The dashboard also shows a small disc map, so damage can be seen appearing while the disc is read without opening anything. At that size the turns of the spiral cannot be told apart, so the audio is drawn as rings, each stretch of one status lying between the radii where the spiral puts it, and each spot or stretch not agreed yet is drawn over them as an arc at its own angles, made thick and long enough to see. It is representative of the full map and not exact. It has no track lines, numbers, zoom or pointer text; clicking it opens the full map. It costs little to draw: its rings and arcs are few, places are rounded to 10 degrees of a turn, and it is redrawn only when that changes what it draws and no more than once a second. The drive's mark lies over the map, where the full map would put it, on a layer of its own.

### Asking for a name

The window speaks as an app, never as "I". A person asked for a name needs to know whether the disc is unknown or the lookup site failed, because the first means typing and the second may only mean waiting; and every press of Search or the microphone shows at once that it was taken and what is happening.

### Hearing a spot

Whether a spot matters is decided by ear, so each can be played from the saved file — what a player will actually get — with five seconds either side for context. Spots close together are heard as one clip, since a cluster is one audible event and playing ten overlapping clips would tell nothing more. Playback uses the operating system's own player, which reads both saved formats.

### Rating a section

A section is what is heard as one clip and judged as one: a cluster of spots, a rebuilt place, or a whole track that differs with no spot to point at. On finished discs (the Problems and Finished lists, the last disc, the disc map) each is rated from 1 to 5:

| Rating | Name | What is heard |
|---|---|---|
| 1 | Sounds fine | Nothing wrong, even on headphones. Clears the damage note. |
| 2 | Barely there | One faint tick or soft dull moment, caught only by listening for it. |
| 3 | Noticeable | A clear click, pop or short fizz; the music stays in time. |
| 4 | Bad | Several clicks, a stutter, a dropout, a jump or a repeat. |
| 5 | Ruined | Long silence, harsh noise or garbled sound. |

A stretch Session offers to confirm (one the drive agreed on only after re-reading, on a track not proven by other rips) is a section like any other, with the big rating buttons and splitting, but its words say `3 spots to confirm` rather than `3 spots`, and a folded row whose only sections left are these says `To confirm`. It is softer than a flagged spot: until a rating of 3 or worse is given it adds no damage tag to the disc or the track.

A long section can be bad in one place and fine elsewhere, so it can be split. The split editor shows the section alone, zoomed to its width, with a divider between pieces. A divider is added at the playhead or where the bar is double-clicked, moved by dragging, and removed by joining a piece with the next. Pieces are at least a second long, since times are shown in seconds. A divider being dragged moves on screen at once and is recorded when it is let go.

A section is the same object wherever it is listed, like its clip, so an open editor and the playhead survive the lists being brought up to date. Neighbouring sections never share a sector: where the audio heard around two of them overlaps, each section ends half way between them. Stretches to confirm can lie all through a track, among its other spots, so one that falls among a section's spots is part of that section, and the rest are grouped only as far as the next section. A rating is then of one section and no other: it replaces what was said of those sectors alone, and what a wider rating said of the sectors either side stands.

### The section player

A section is one block wherever it is listed: a round play button, the section in words, how far in it is, its bar with the spots marked, and the rating under it. The bar covers everything the play button plays: a clip runs a little past its spots, and where a neighbouring section starts close by, the section itself stops half way to it, so what is heard outside the section is drawn dimmer. The times under the bar and beside it count what is played; the section's title gives the section, which is what is rated.

The bar is a scrubber. Pressing or dragging it moves the playhead, and while something of the section is playing it carries on from where the playhead is let go. The play button stops and carries on, so a doubtful second can be heard again without hearing the whole section: it starts from the playhead, or from the start where the playhead is at the end. A piece's button does the same within the piece, and starts at the piece's beginning while the playhead is elsewhere.

The playhead is drawn last, over the marks, the pieces and the dividers, in the strongest colour of the appearance with a rim of the card's colour, since a section with many spots is nearly solid marks. While something of the section is playing, its block is raised and its button shows a pause mark.

Each rating has one colour, the same on its button, its name, its piece of the bar, its marks, the help card, the disc ring and the disc map: green for 1, then lime, tan, brown and wine from 2 to 5, lighter for milder and darker for worse, and unlike any colour that says how a spot was read. A spot mark not yet rated is amber.

### What a rating does to the picture

Once a stretch is rated, its rating is what the disc's pictures say of it: a 1 makes its bad sectors green like any verified audio, and 2 to 5 give them the rating's colour. A piece of a split section colours only its own sectors. The record still holds how each spot was read, so Undo puts the old picture back, and later repair work can tell what was judged by ear from what matched other rips; hover text and spot lists say `sounds fine to you` rather than claiming a match. Spots rated 1 leave the counts.

A rating of each section is also how a track is settled, so a track with something to rate has no `Sounds fine` button: once every section is rated 1 the track is taken as sounding fine, and any 2 to 5 keeps it open. The button stands only where nothing can be rated: a disc not yet finished, a track still being checked, or one with no saved file.

```
┌ (▶) 2:37 – 2:50 · 6 spots              0:05 / 0:17 ┐
│     ━━━━━━━●──▮─▮──▮▮▮─────────────                │
│     Rate it [1][2][3][4][5]  Bad  Undo      Split… │
└────────────────────────────────────────────────────┘
┌ 2:51 – 3:33 · 81 spots  0:37 / 0:42 [Split at playhead] [Done] ┐
│ ▒▒▒▒┃▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓▓┃░░░░░░░░░┃▓▓●▓▓                         │
│ 2:51     3:00       3:10      3:20      3:30                   │
│ ▌(▶) 2:51 – 2:55  9 spots  [1][2][3][4][5]      Join with next │
│ ▌(▶) 2:55 – 3:33  72 spots [1][2][3][4][5]                     │
└────────────────────────────────────────────────────────────────┘
```

`Split…` puts the editor in the block's place, and `Done` brings the block back. The block of a split section says how many pieces it is in and how many are rated where the rating would be, and `Split…` opens the pieces again. A row too narrow for its parts wraps them onto a further line.

A rebuilt place adds `Hear it` with `As read` and `Rebuilt`, each played from its start so that the two can be compared.

### Choosing what a part plays

A section of flagged spots, a stretch to confirm or a part the person marked
adds a `Use` row: `As read`, `Best guess` and `AI guess`, the one in the track
marked `in use`. Pressing `Best guess` or `AI guess` puts it in, and the section's player then plays
it; pressing `As read` takes it out. While a guess is in, a `Hear it` line
under the row plays the kept clip as read, so the two can be compared. The row says
`Putting in the guess…` while that works, and `Nothing here stands out to
change` where the guess found nothing. A guess changes only that part, and
the song keeps its damage label. The row is not
offered while an attempt of the track is chosen, nor an attempt while a guess
is in.

The first AI guess on a disc waits while the app learns the disc's sound: the
row says `Learning this CD's sound… 40%` with `Stop`. Where no track of the disc
matches other rips, `AI guess` is disabled, and hovering it says `Nothing to learn
from: no song on this CD matched other rips`.

```
┌ (▶) 0:42 – 0:45 · 4 spots                          0:00 / 0:03 ┐
│     ━━━━━●──▮─▮▮─────────                                      │
│     Rate it [1][2][3][4][5]  Bad                       Split…  │
│     Use  [As read]  [Best guess · in use]  [AI guess]          │
│     Hear it  [(▶) As read]                                     │
└────────────────────────────────────────────────────────────────┘
```

### Marking a part

An open row or track block of a track that does not match other rips has
`Mark a part…`. It opens the whole song as one bar, with the sections already
listed shaded, and a stretch three seconds long from the playhead whose two
edges can be dragged, its times beside it. `Mark` makes it a section of its own,
and is disabled with the words `Overlaps a part already listed` while it does;
`Cancel` closes the editor. A marked part says `marked by you` where a section
gives its spots, and has `Remove`.

```
┌ Mark a part of The Stubborn One    0:43.0 – 0:46.0   [Mark] [Cancel] ┐
│ ━━━━━━━━━━▒▒▒━━━━━━━┃████┃━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━ │
│ 0:00        0:30         1:00         1:30         2:00             │
└─────────────────────────────────────────────────────────────────────┘
```

A section holding a place that a repair's attempts change adds `Attempts` with `As read` and a clip for each attempt, `Attempt 1 · solved parts` and `Attempt 2 · solved and filled`, played from their starts like the rebuilt pair. Where the section can be rated, each attempt not chosen has `Use this`. A chosen attempt shows `Chosen by ear`, with `Go back to as read` beside it, so the person can hear the choice in the track and take it back.

```
 Attempts  [▶ As read] [▶ Attempt 1 · solved parts] Use this
           [▶ Attempt 2 · solved and filled] Chosen by ear  Go back to as read
```

The bar and the dividers can be reached with the keyboard; the left and right arrows move them by one second.

### Read speed dial

The speed is what a person checks from across the room, so a wide window shows it as a speedometer above the chart: a needle on an arc, the speed in bytes under it, and the familiar multiple beneath that. The dial and the chart share one scale, so the needle's height and the line agree, and a tick on the arc marks the disc's limit where it is known. The needle glides to each new value in a quarter of a second, so a reading that arrives in steps does not jump. A drive stuck on a spot shows the needle at rest with `stalled on a spot` in the needs-attention tone.

Beside the dial is how much of the disc's audio has been read out of its total. Narrower windows have no dial or chart, and state neither.

Once the first read is over, that figure would sit at the total for the rest of the reading, so it gives way to how much audio has been read again to check it, an amount with no total because nothing says in advance how much the rounds will take. A repair being worked out leaves the drive idle, and the dial rests at zero with `not reading`.

Speeds in bytes are worked out from the multiple, 1x being 176,400 bytes a second, and units follow Windows: 1 KB is 1,024 bytes.

### Steady numbers

Numbers that change several times a second must not push the words beside them about. The font's ordinary digits differ in width, a 1 being narrower, so the main view and the dashboard use its tabular ones. Each is given the width it can grow to, filled with spaces as wide as a digit, so only the digits change. This is done where the line is drawn; the words the window is given stay plain.

### Read speed chart

A chart that is redrawn from scratch each second must not let what it has already drawn change. Speeds are therefore grouped by whole seconds of the clock before they reach the chart, so a point once drawn keeps its height and only moves left; the vertical scale is fixed from the disc's limit and grows only in clean steps; and the line ends at the last real reading, with no dot on it. A zero is the exception: it says nothing is arriving, and that stays true until something does, so the line holds at zero up to the right edge, however far apart the zeros are reported.

Entries arrive a second or two apart, and a line drawn up to the present would jump forward with each one, its shading with it. So the right edge stands a little behind the present, long enough that the next entry is known before the edge reaches its moment: 3 seconds for the read speed, whose idle entries come 2 seconds apart and take up to a second to be shown, and 1.5 for the once-a-second lines below. The line and the shading then grow evenly towards an entry already known, and leave the left edge the same way. The speedometer has no lag. The chart keeps moving for as long as any reading is in view, whether or not the drive is busy. Each chart redraws as often as its width needs to move a quarter of a unit at a time, a few times a second, which looks continuous and costs little during a rip. An entry's age is worked out from the clock when it is drawn, not from when the window was given the history: the window shows the same view again each second while no newer one has come, and a view can be taken up late.

### Speedometer and activity graph

The speedometer answers "how fast now" at a glance, and the graph answers "what has been going on", so each has its own card. The graph spans the dashboard and holds the read speed on top, taking what height is spare, with four low lines under it for what else the app was busy with: downloading, writing to the music folder, processor and graphics card. All five share one time axis, so a dip in one can be matched with a rise in another.

Percentages and bytes a second have no common scale, so the lines are stacked, each with its own, rather than laid over one another. A rate's scale starts at a floor (100 KB/s for the network, 1,000 KB/s for writes, 10% for the two shares) and rises in steps of 1, 2 and 5, so that an idle line lies flat instead of magnifying noise.

The lines count this app alone. The app starts no helper programs, so its own process is all there is to measure. Downloads and music folder writes are counted by the parts of the app that do them, which is exact and costs nothing; Windows offers no dependable per-program figure for either without administrator rights. A write is counted as the app hands it to Windows, which may reach a slow drive moments later. The processor and graphics shares come from the process's own processor time and Windows' GPU Engine counters. Sampling is once a second, off the window's thread, and these lines glide as the read speed does.

The last disc's figures show the read speed alone: the other lines describe the present, not that disc.

### Reading one track again

Selecting a track's row in the Now view, or opening it on the Finished card, shows a Read this track again button, which works while Session offers it: the disc is in the drive and nothing is being read. It is the way to give one track another go after hearing a fault in it. Where part of a saved track was given up after stalling the drive, the Finished card also offers `Deep read the given-up parts`, which asks the disc for those parts alone, past the limits on stalls.

### A repaired track

A repaired track's row, in the Now view and in the Finished list, reads `repaired` in place of flagged, with its count of matching rips. Its spots keep their kinds, colours and players, since they are where to listen; once each is rated 1 the row reads `verified`. A track marked as damaged loses the mark the same way, and its row stays flagged.

### Stages and rebuilt audio

Repair works on the whole disc at once, so while one is tried the light that shows it runs round the whole of each ring and spreads across the whole disc map. A repair that worked is said in the middle of the ring and on the repaired rows; one that did not says that nothing was changed.

During the first read, the stage line and the time left sit under the disc's
name. Once every track has been read, the files are usually saved while there is
still reading to do, which a percentage of files saved cannot say. A checking
panel heads the track list in the lines' place, scrolling with the list so that a
short window loses nothing below it. It answers, in this order: whether the music is
saved, whether the disc may be ejected, what is being done now and how far along
it is, what is still to come, and which tracks are settled.

The panel lists the steps of the reading with the current one marked and the
later ones visibly still to come: the second read of the tracks not yet proven,
the re-reading of the bad spots, and the finish. The disc ring's middle says how
many tracks are checked rather than the share saved. A repair outcome is stated
only once there is one.

While the disc is read in stages a track's row carries one status, so that two
remarks never have to be weighed against each other. A track saved before it is
proven is pink and says what is going to happen to it: `will read again`,
`reading again`, or, where nothing more is to be read of it for now, `read
twice`, `comparing`, `trying a repair` or `finishing up`. `will read again` is
said only where reading is still to come. A track that is done with reads
`matched` or `not matched`. The warning that a track differs from other rips is
kept for when the disc is no longer being read, and until then the comparison,
with its numbers and the reason for the status, is in the hover text. The line
above the tracks counts those read, matched and to be read again. A track left
unsettled on a disc that is not being read reads `saved, not fully checked`,
which promises nothing. A rebuilt
track's row reads `repaired:` and its number of places, with its count of matching rips; selecting it shows
what was changed, and each place has two play buttons, `As read` and
`Rebuilt`. Rebuilt places have their own colour on the ring and disc map,
purple.

### A spot waiting for its check

A hard-to-read spot waiting for the check is drawn in pale blue and named `hard to read, check pending`. On a disc ripped with Verify off no check is coming, so the same spot is named `hard to read, not verified`.

### Hearing spots after the disc is out

A disc ejects when it is read, which is when the person wants to hear how its hard spots came out. While no disc and no last disc is shown, the main view offers the spots of the disc it last showed: the disc's name, and each track with an unsettled or rebuilt spot with its sections to hear and rate. After the app starts, before any disc has been shown, it offers the newest finished disc that has such spots. Spots that reading settled are left to the Finished list. The heading says what is asked of the person: `Repaired spots` where every track listed was repaired and matches other rips, which proves it, and `Spots to check` where any still needs an ear.

A spot to listen to is often two or three seconds long, so a press has to be heard at once and the playhead has to run with the sound. Windows' own player takes about half a second to open a file, so a stretch of FLAC up to a minute long is decoded into memory, at half volume as that player plays, and played from there, with the playhead timed by the clock. Longer stretches and MP3 files go through Windows' player.

A track can have hundreds of spots. Wherever a row lists them, its play buttons stand above the list.

### The last disc

While Session provides a last disc, the window keeps it in view until another disc goes in: its cover and name, when it came out and how many of its items are saved, how it stands, its ring and disc map, its figures, its tracks with what can be done to each, its unsettled and rebuilt spots to hear and rate, `Wrong album?`, `Make report` and `Rip again`, and the dashboard of the disc being read, at rest. Its tracks, ring and actions are those of a finished disc's card, so nothing offered there is lost here. Trouble spots are told as settled (matched on re-reading or confirmed by three reads) and left (voted, not checked or silent).

Above it, `Put the next CD in drive F:` says what the app is waiting for. The figures area takes the last disc's figures under the title `Last disc`, so that everything that was there while it was read is still in its place.

Ripping again needs the disc in the drive, so with it out `Rip again` is shown unavailable and says to put the disc back. Once it is back, the Now view offers Rip again and Read this track again as for any finished disc.

The read speed chart of a disc at rest stands still, so that how it read can still be seen.

### Damaged discs under Problems

A finished disc is a problem while a track of it differs from other rips, or is flagged without matching them. A flagged track that matches is repaired and is no problem. The Problems list shows such a disc under its problems, with its name, which tracks and why, and their sections to hear and rate, and counts it. The help card *What to listen for* stays in sight while the list scrolls, since the ratings are chosen by it: where the cards have room for two columns it stands in a column of its own at the right, and otherwise it is pinned above the list, folded to the five numbers and names until opened. A disc's card also lists the disc's rebuilt tracks that the person has not yet said sound fine, with their rebuilt places, and a green tag `Track N repaired`, so that everything on the disc worth hearing is in one place. It is worked out from what the Finished list holds, so it plays no sound, sends no notification and writes no report, and the disc stays in Finished.

### Disc cards

The five lists (Finishing, Needs a name, Problems, Unfinished and Finished) are where a person picks a disc out of many, so each disc is a card of its own on the window's background, recognised by its cover before its words are read.

```
┌──────────────────────────────────────────────────────┐
│ ┌────┐ Album title                   [Try all again] │
│ │    │ Artist                                        │
│ └────┘ (2 tracks do not match other rips)            │
│ ──────────────────────────────────────────────────── │
│ 02  Track name                   (1 section to hear) │
│ (▶) 4:07 – 4:18 · 3 spots                0:00 / 0:11 │
│     ━━━━━●───▮─▮──▮────                              │
│     Rate it [1][2][3][4][5]                   Split… │
└──────────────────────────────────────────────────────┘
```

A card's head is the cover, the album, the artist, and a tag that says in words and colour how the disc stands: amber for something to check, red for something that failed, green for good, grey for the rest.

A finished disc stands as its worst track does, in the words the songs' labels use: `Ruined`, `Damaged`, `Flawed`, `Scratched` for something not yet rated, and `Barely there` for a 2, each rating in its own colour.

A 2 is a slight defect and nothing major. Once every section of a track is rated and none worse than 2, there is nothing left to do about it: it leaves Problems and the counts of tracks to check, and the song's name is unchanged, with a note of slight defects in its files. It is not called verified either. It reads `Barely there` in the colour of rating 2 wherever it is listed, and stays under Finished, where the rating can be changed or taken back. Since the track leaves Problems on that press, the same line with `Undo` follows it as follows a 1. It is `Verified` once every track is shown right by other rips or by the person's ear, whether that was said by rating every section 1 or with the earlier `Sounds fine`. What the person has checked by ear is not shown as a warning: that it differs from other rips stays as a quiet detail. The status is worked out from the record each time it is shown, so a rating taken back changes it at once and a disc rated long ago stands the same as one rated today. The disc's actions sit at the head's right. A list entry's name is shown as album over artist where it has the form `Artist – Album`, and as one line where it does not.

- **Finishing**: how many tracks are still to finish, and a bar of those done with `N of M saved` beside it.
- **Needs a name**: the plain disc in place of a cover, the track or file count, length and insertion time, and **Name it…** as the card's one filled button. A card of audio tracks has a chevron that opens its disc details under its head.
- **Problems**: a card for each problem and for each damaged disc. A damaged disc's tracks are blocks of its card, each with its section players and their ratings.
- **Unfinished**: when the disc was inserted, and **Forget this disc** as a plain link.
- **Finished**: the newest disc's card is open, showing its figures, ring, tracks and actions. The others are folded to their head, and each opens and folds with a chevron. A person with hundreds of finished discs looks for one by its cover and name, and wants the figures of that one only.

A clip offered outside a section, on a track of the disc in the drive or among all the spots of a finished one, has a play button that is a rounded chip with a round play mark, and a track's chips wrap side by side. The count buttons that open the lists carry their count in a badge.

The cards stand in columns, as many as fit at 560 units each, and no card is wider than 720 units, so that none is stretched and a track's actions stay near its name. A card's column follows from its place in the list, reading left to right, and each card sits under the one before it in its column: opening a card moves only the cards under it, and a short card beside a tall one leaves no gap. A long list builds only the cards near what is in view. When its size changes, as in a drag of the window's edge or on maximizing, it keeps the cards it has built until it is next scrolled, since a card dropped at one size is often wanted at the next and building it is slow: a window maximized, restored and maximized again builds nothing the second time. The cards out of view keep the size they had until the list's size stands still. Those near view are then built or laid out one at a time, because a maximized window has more of them than one frame can hold; a list first shown fills up the same way.

### Work on discs already ripped

Genres for discs ripped earlier are looked up and written after the app starts. This is shown with what is happening now, in the Right now card: how far it has got, the disc being done, and what it is waiting for, MusicBrainz or the music drive. While a disc is being read the card belongs to that disc, and the genres shrink to one quiet line under it. They go when there is nothing left to do, and they share the card's absence on a window too short for it.

### Covers

A cover is the front picture embedded in the disc's saved audio, the same one a music player shows, so the window keeps no store of art and shows a changed cover once the files are rewritten. A card with no picture to show (the disc has none, nothing is saved yet, the save drive is away, the file cannot be read) shows a plain disc.

Reading a picture means opening a file on the save drive, which may be slow. Cards are drawn at once with the plain disc and take their covers as they arrive: pictures are read off the window's thread, one at a time so that saving a rip is not crowded out, only for cards that are on screen, decoded off that thread too, scaled down to the size shown, and kept for the run. A file that could not be read is tried again when its card is next shown.

### The disc's cover

The header of the disc in the drive shows its cover as Session gives it: a
downloading cover with its percentage and `Cover: downloading from MusicBrainz ·
60%`, the picture once found, and `No cover found online` with `Search for a
cover…` where there is none.

`Search for a cover…` opens *Find a cover* and searches at once for the disc's
album and artist, which the person can change and search again. Pictures appear
as they are found; pressing one selects it, and the first found is selected until
then. `Choose a picture file…` adds a picture of the person's own and selects
it. `Use this cover` uses the selected one. `Later` closes the panel, stopping a
search under way; what was found is there when it is opened again. The panel
closes by itself once the disc has a cover or leaves the view.

### A cover for a finished or problem disc

A card in the Finished or Problems list, and the last disc, offers `Search for a
cover…` where the disc has a name and no cover. It opens *Find a cover* on that
card and works as above, with the disc out of the drive; the cards of one disc
share one search. `Later` closes it there too.

A chosen cover shows on the disc's cards at once, taken from the disc record,
without waiting for the files to be read again. Where the save drive is away the
search says that the choice will be kept, and until a cover is written into the
files the card shows it with a line that says it is still to be added, so that a
choice is never left looking lost.

### Appearance

The app follows the Windows light or dark app mode as found when it starts. Everything that can be clicked shows the hand cursor.

One palette for each look holds every colour, by what it is for: the lists' background, the sides and the bar, cards, what is raised on a card, hairlines, three strengths of text, and for good, attention, problem and unsettled a fill, a tint and a text colour. The fills are the same in both looks; text in a status colour has a colour of its own, light on dark and dark on light, because the fills are too dim to read as text.

### A repair being tried

Nothing on the disc changes while a repair is being worked out, and the drive is idle, so without a sign of work the window would look stopped. Two lights, a bright one and a faint one opposite, travel round each disc ring, and a beam sweeps over the small disc map from its middle to the edge of its audio, one turn in 2.4 seconds. They say only that work is going on; how far it has got is in the words inside the ring. They stand still where Windows is set to show no animations, and stop while they are out of sight.

### Start over

An unfinished disc in the drive has a `Start over` button beside it. Because one click would throw away reading that may have taken a long time, the main view asks first: `Start this disc over? Everything read so far will be read again.` with `Start over` and `Cancel`.

### Output format checkboxes

Settings carry two checkboxes, `MP3` and `FLAC`. The last one ticked cannot be cleared. While a disc is being read they carry the same note as Verify: a change takes effect from the next disc.

### Jump and skip

The Right now card carries `Jump 5 seconds` and `Skip this song` while Session
offers them. After a press it shows `Will jump when the drive answers` or `Will
skip when the drive answers` until it has happened. A skipped song's row says
`skipped`, together with whatever flags the audio passed over gives it.

## Settings, setup and the small windows

These share one look: a side-coloured surface with rounded edges, a heading in
the display font, filled text boxes, and the buttons of a row at its right with
at most one filled.

**Settings** is a panel over the window's top right, headed `Settings`, in three
named groups, *Reading* (Verify, eject when read), *Save as* (FLAC, MP3) and
*Other people's rips* (compare, repair), followed by three rows with icons:
change drive and save folder, open reports folder, open log folder.

**Setup** is a card in the middle of the window. Each drive is a row with its
letter and model, and `Disc loaded` or `No disc` at the row's end; the chosen row
is tinted.

**What album is this?** shows each match as a row: the album over the artist and
year, with the track count among search results. The chosen row is tinted.
`None of these` under the matches chooses no match, so the name is typed
instead. `Later`, **Search**, **Use this name anyway** and **Use this match** share
the bottom row.

**Problem details** heads the reason with a warning mark, with the disc's name,
where the problem has one, and the time beneath.

**Confirmations** (start over, stop checking and finish) are asked on a card in
the disc's area, where the button that was pressed stands. The button that
goes ahead is outlined in the problem colour and stands beside `Cancel` at the
card's right.

**The app's own pop-up** shows a plain disc, `CD Ripper` and what the
notification is about (`Finished`, `Needs a name`, `Problem`, `Not finished`),
then its text, with a border in the attention or problem tone for the two that
ask for something.

## The disc map window

The map fills the window's left, with zoom out, the zoom as a percentage, zoom
in and `Whole disc` over its lower corner. A panel 440 wide at the right says
what the map says, from the top: the disc's cover, album, artist, track count,
length and tag (and when a finished disc was inserted); *Under the pointer*;
*Hear this spot*; *Colors*, the legend; how far from the centre the audio ends
on the real disc; and how to use the map. In a window narrower than 860 the
panel stands under the map and scrolls.

*Hear this spot* holds the section player of the lists for the spot last
clicked, with its rating and splitting, so a spot found by its place on the
disc is rated where it is found. A disc still being read has no sections, and
its spots have the plain play button. Before a spot is clicked it says that
clicking one plays it.

## App icon

The app's icon is a disc map: a ring mostly read in green, with a stretch in amber and a stretch not yet read, on a dark rounded tile. Windows shows it for the program file, its windows, its taskbar button and on its notifications. The tile has a light rim and the colours are brighter than the window's own, so that the icon stands out on a dark taskbar as well as a light one.

## Notifications and sounds

Windows notifications are raised for: a disc read, a disc that needs a name, a
problem disc, and unfinished work at close. Clicking a notification brings the
window forward: a needs-a-name notification shows that disc's naming question, a
problem notification shows that problem's details, and any other shows the main
view. Each of the three sounds plays once per
event, whether or not the window is visible.

Notifications are Windows app notifications, so they appear as Windows shows
every other app's and stay in the notification centre until dismissed. The app
registers itself for them when it starts and needs no installer to do so. A
click reaches the running app; when the app has closed since, the click starts
it. If Windows will not take a notification (the app could not register, or
sending fails), the window shows the same text in a small pop-up of its own in
the corner of the screen, which behaves the same when clicked, so that a
request from Session is never silently lost. Notifications the person has
switched off for the app in Windows settings stay off: that is their choice,
and no pop-up replaces them.

## Details that fix the outcome

- The status line shows one state or waiting reason and takes its colour from
  that one. A save-drive message (disconnected, or full) is a separate banner,
  so both can be seen at once.
- A track or file can also show as unreadable.
- While a disc is being read, the Verify setting says that a change takes effect
  from the next disc.
- The naming question says which part of the disc it is about when the disc has
  both audio tracks and files, and shows that part's count and length. It opens
  with any suggested text from incomplete on-disc text, or with what the person
  typed before it was last closed, which takes precedence.
- Notifications and sounds are raised only when Session asks, one for each
  request. The window never decides to raise one itself.

## Disc details

A card in Needs a name opens to show everything known about an unnamed audio
disc, so that the person can find the album elsewhere or report it. One card is
open at a time. The view model gives the values; each value that stands for
something on the disc can be copied on its own, and all of them together as
text.

| Group | Values |
|---|---|
| Disc IDs | MusicBrainz disc ID, FreeDB / CDDB ID, AccurateRip ID, CUETools TOC ID |
| On the disc itself | CD-Text, barcode, ISRC of the first audio track, layout |
| Track lengths | each audio track's number and length |
| Where it looked | MusicBrainz by disc ID, MusicBrainz by track lengths, CUETools Database |

The layout says the count of audio tracks, their total length, whether there is
a data track, and whether there is room for audio before track 1. The app does
not read what is before track 1, so where there is room it says how much rather
than that a hidden track is there.

Where it looked says only what was asked and what came back. A disc-ID lookup is
one request that carries the table of contents, so it answers both MusicBrainz
rows; the row by track lengths is shown only where the disc ID itself matched
nothing. `Look again` asks MusicBrainz again. `Open MusicBrainz search` opens,
in the person's browser, MusicBrainz's page for the disc's table of contents,
which searches for the album and lets the disc ID be attached to it.

## Decisions & Alternatives

Rating a section:

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Pressing the rating a section already has | Does nothing; Undo takes it back | Takes it back | A double click must not lose a rating. |
| When the Undo line of the Problems list appears | When a 1 settles the track, which then leaves the list | After every rating | Every section still listed has its own Undo. |
| What the play button of a section does while it plays | Stops, and carries on from the playhead when pressed again | Always starts over | The playhead stays where playing stopped, and a playhead that can be placed is of use only if playing starts from it. |
| Undoing the rating of a piece | An `Undo` on the piece's row while it is rated | Pressing the chosen number again | The same as for a whole section, and a double click must not lose a rating. |
| A split section whose editor is closed | Says how many pieces and how many are rated | Lists the pieces; shows five buttons for the whole | The list stays short, and the pieces have no rating in common. |
| Rebuilt tracks on a damaged disc's card | Listed in track order, among the damaged ones | Listed first; left to the Finished list | Track order is how the other lists go. |
| A disc whose only listed tracks would be rebuilt ones | Not under Problems | Listed | A repaired disc needs nothing from the person. |
| A verdict of not fine kept without a rating | Shown as `Not fine`, with no number chosen, and counted as not rated | Shown as a 3 or a 4 | The person never gave a number, and the choice of one is theirs. |
| Where the help card stands | Pinned: a column of its own where two fit, else folded above the list | A card in the list; always pinned open above it | It is read while rating cards far down the list, and open above a narrow list it would cover the cards. |
| Sounds fine on a track with sections | No button | A button that overrides the ratings | Rating each section and then overriding it says two things of one track. |
| What the Undo line brings back | What was said before the 1 | No rating | A slip must not cost the rating it replaced. |

The rest of the window:

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Notifications | Windows app notifications through the Windows App SDK, bundled with the app | The app's own pop-up only; tray icon balloon; the older toast toolkit | Only real Windows notifications are kept in the notification centre, which matters when the person is away from the screen while a stack is ripping. The SDK is Microsoft's recommended route for an app with no installer; the older toolkit is in maintenance only, and a balloon carries one line and crude click handling. Bundling the SDK keeps the app self-contained. |
| Toolkit | WPF | WinUI 3; Avalonia | Mature on .NET 8, no packaging requirements, and Windows is the only target. |
| Logic in the window | None; view models over Session | Code-behind driving components directly | Keeps all behaviour testable without a screen. |
| Lists | Collapsed counts in the main window | Separate windows or tabs | The counts are the at-a-glance signal; details are one click away. |
| Taking up what Session gives | Behind painting and input | In the order it arrives, ahead of painting | Work that arrives steadily ahead of painting can keep the window from ever painting. |
| The naming question | A separate window that comes forward without stealing focus | A panel inside the main window; a modal dialog | It must be noticed when a disc ejects, must not swallow keystrokes meant for another program, and must not block the next disc. |
| Showing the current speed | A speedometer above the speed chart | A second line on the chart for audio read; a bigger number only | A dial is read at a glance from across a room. A line of audio read only climbs, and needs a second scale on a chart that already has one. |
| What "read" counts | The disc's audio got so far, out of its total | Every byte pulled from the drive, check pass and extra reads included | A figure with a known end tells the person how far along the disc is. Extra reads are already counted on their own tile. |
| Painting the disc map | A picture computed pixel by pixel | Stroking the spiral as lines; keeping a stroked picture and scaling it while dragging | Stroking tens of thousands of line segments takes 60 to 140 ms a redraw, whatever the joins. A scaled picture only hides that while dragging, and still stalls on every update of a rip. |
| Where the drive is, on the disc map | A fixed-size ringed dot on its own layer | Colouring the sector in the picture; moving the view to follow | One sector is far smaller than a pixel, a colour would compete with the status colours, and a view that moves by itself takes the disc away from the person looking at it. |
| Moving the mark between updates | Travel to each new position after it arrives | Guessing ahead from the read speed; handing the window views more often | A guess runs past a spot the drive has stopped on. More views cost the whole window work, and the drive reports only once a chunk, which at slow speeds is a few times a second. |
| Where covers come from | The picture embedded in the saved files | Keeping a thumbnail in the disc record; fetching it online again | The files already hold it, for discs ripped before covers were shown too. A stored thumbnail goes stale when a disc is renamed, and fetching again needs a connection. |
| A verified track's player | The whole track, with no marks | Marks where reading settled a spot | The marks elsewhere mean something to listen to. |
| Settled spots of a finished track | Behind `Show spots` | Listed whenever the row is open | A rough disc has hundreds, all shown to be right. |
| A data file's row | One line that does not open | Opens to nothing | There is nothing to play or read again by itself. |
| Older finished discs | Folded to their head | Every card open | Open cards are tall, so a few discs fill the window and the covers cannot be scanned. |
| `Rip again` for a disc that is out | Shown unavailable, saying to put the disc back | Hidden; a press that rips the disc when it next goes in | Ripping again needs the disc, and a remembered request would start a long read the person may no longer want |
| The last disc after a restart | The finished disc inserted most recently | Nothing until a disc leaves the drive | The details of the last disc stay until a new one goes in, across a restart too |
| Speed chart of a disc at rest | Stands still at the disc's last report | Keeps scrolling until empty | A chart that empties itself would lose the figure the disc is kept on screen for |
| How the window shares its width | Fixed sides, the lists taking the rest | Shares of the width; the figures only while a disc is read | With shares or a side that comes and goes, starting a rip narrows the list the person is reading |
| The figures at medium width | A tab beside the lists | Under the disc; hidden | Beside the disc and a list there is no room for them, and they are worth the whole middle when wanted |
| What opens when the window becomes wide | The Finished list, if none is open | An empty middle | The middle has no other use, and the finished discs are what is most often looked up |
| Pressing the open tab | Nothing changes | Closes the list | A tab that empties the area it stands over is surprising, and **This disc** closes the list where there is something else to show |
| The step of the track rows' height | A whole pixel of the screen | A whole unit; any height | Layout rounds a row that is a part of a pixel either way, so the rows would fit at one height, not at the next, and never settle |
| The offered spots while a list is open | They stay in the disc's area | Hidden to give the list room | The areas have their own widths, so hiding them gives the list nothing |
| The button that carries on, in the light appearance | A darker green than the rings' | The rings' green | White words on the rings' green are too faint to read |
| Pointing the ring's lights | Turning at a steady rate | An arc growing with the share done | A repair's share stands still for long stretches, which reads as a hang |
| When a cover search starts | On opening the panel | Only on pressing `Search` | The disc's own album and artist are the likely search, and opening the panel is asking for it. |
| A picture from a file | Selected, then used with `Use this cover` | Used as soon as it is chosen | The person sees it beside the others before it is written into the files. |
| FreeDB mirror row | No row: the app asks no FreeDB service | Asking gnudb, a further service and request | Nothing is shown that was not asked |
| What Look again asks | MusicBrainz only | Asking the CUETools Database again, giving an outcome no track was compared with | The CUETools outcome goes with the comparison of the tracks, which needs the disc |
| MusicBrainz search address | The table-of-contents page, `cdtoc/attach` | The plain search page, which opens empty | Needs no typed words and can attach the disc ID |
| Which ISRC | The first audio track only | Every track, a seek each | One quick request identifies the pressing |
| Where confirmations are asked | On a card in the disc's area | A dialog window | The question stays beside the disc it is about, and the next disc is never blocked |
| `None of these` in the naming window | A choice that clears the picked match | No such row | Gives a way to take back a pick before typing a name |
| The tag of a Needs a name card | `Waiting for a name` | `No match found online` | A list entry does not say why it has no name |
| What the pop-up says of its notification | The kind and the text | A cover and a title of its own | A notification request carries only its text, kind and disc |
| The disc map in a narrow window | The panel under the map | Keeping it at the side; hiding it | At the side it would leave the map no room, and the legend and the clip are needed |
| When the layout for a width is chosen | As the view is measured, from the width on offer | When its size has changed | By then everything has been laid out for the old arrangement, and is laid out a second time |
| The cards out of view during a drag of the window's edge | Left as they are until the width stands still | Laid out at every step; dropped | Three views' worth of cards would be laid out for one that is seen; a dropped card is slow to build again |
| The cards near view after a jump in size | One at a time, between frames | All together once the size stands still | A maximized window has some fifteen of them, which together hold it up for several frames just after it has jumped |
| Cards out of view after a restore | Kept until the list is scrolled | Dropped at once | Maximizing again would build them all again; what is kept is never more than the largest size called for |
| Digits while the window is resized | Tabular, as always | The font's ordinary digits, which are laid out faster | Digits would shift during a drag, and numbers would look different |
| How the zoom buttons zoom | One wheel notch about the middle of the view | A list of fixed steps | One way of zooming, so the buttons and the wheel agree |

## Open Questions & Future Decisions

### Deferred
1. Visual styling beyond layout: colours and fonts.
2. A tray icon for running minimised.

## References

- `docs/high-level-design.md`
- `docs/intent/session/session-design.md`
- `docs/intent/speech/speech-design.md`

## Asking for a dirty disc to be cleaned

One card above the tracks serves both moments: the offer, with its two buttons,
and, once the disc is out, what was wrong and how to wipe it (a soft dry cloth,
straight lines from the center out).

## The ring through the stages

In the first read each track fills green as it is read, so the ring and its
percentage are how much of that read is done. Afterwards a track that is done
stays green, and only one still being read again changes: faint pink while it
waits, filling pink as it is read, and then as the rounds are used up. A ring
never falls back within a stage and never jumps when a track matches.
