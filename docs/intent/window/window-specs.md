# Window — Specs

Design: `window-design.md`

## General

- [x] **UI-001**: The window shall make no decisions of its own: everything it shows shall come from Session, and every action it offers shall be a request to Session.
- [x] **UI-002**: The window's view models shall be drivable by tests without a screen.
- [x] **UI-602**: When the app starts, the main window shall open at the position and size it had when it last closed, on whichever screen that was, and maximized if it then was, or if it was minimized from maximized.
- [x] **UI-603**: If no placement is saved or it cannot be read, then the main window shall open as it does on first run; if no screen shows enough of the saved title bar to drag it by, then the window shall open at the saved size, no larger than the main screen, in the middle of that screen.

## Setup view

- [x] **UI-010**: The setup view shall list every attached optical drive with its letter, model and either `Disc loaded` or `No disc`, and update the list as drives are attached and removed.
- [x] **UI-011**: The setup view shall let the person choose a save folder by typing a path or browsing.
- [x] **UI-012**: While either setup choice is invalid, the setup view shall disable Start and show the reason beneath the invalid choice.
- [x] **UI-013**: While a valid save folder is chosen in the setup view, the setup view shall show that volume's label, free space and estimated discs remaining.
- [x] **UI-080**: While Session says setup was opened at the person's request, the setup view shall offer Cancel.

## Main view

- [x] **UI-020**: The main view shall show a status line stating in words the single current state or waiting reason, coloured by what that one state or reason is: working, waiting on the person, or reporting a problem.
- [x] **UI-030**: While Session gives a save-drive message (save drive disconnected, or save drive full), the main view shall show it as a banner separate from the status line, so that both are visible at once.
- [x] **UI-021**: The main view shall show the selected drive, the save folder, its free space, and the estimated discs remaining.
- [x] **UI-022**: The main view shall show, for the disc being read, its name and each track or file with one of these states: not started, reading, checking, read, encoding, placed and checked, placed but not checked, flagged, unreadable, failed.
- [x] **UI-023**: While a track is being read or checked, the main view shall show its percentage progress.
- [x] **UI-111**: While Session provides a disc ring, the main view shall draw it as a ring of arcs, one per segment, clockwise from the top in order, each arc's sweep its weight's share of the ring less a gap of 1.5 degrees or half the share, whichever is smaller, with no gap for a ring of one segment.
- [x] **UI-112**: The main view shall fill each arc of the disc ring from its start through its filled share, in the colour for reading going well, over a track of the neutral colour.
- [x] **UI-259**: The main view shall draw the arc of a segment being read again in faint pink, filled from its start in pink through how far that has got, in place of the neutral track and the colour for reading going well.
- [x] **UI-260**: While a repair is being tried after the first read, the checking panel shall show it as the current step, after the stage it ends, with the copy it is on out of how many and a bar of its share done, and the current-step line shall say that a repair is being worked out and the drive is not needed.
- [x] **UI-261**: While a repair is being tried after the first read, the disc ring shall show in its middle `Repairing` and the share of the try done.
- [x] **UI-293**: While a repair is being tried, each disc ring of the disc shall show two lights on it, one brighter than the other and opposite it, travelling clockwise once round every 2.4 seconds.
- [x] **UI-294**: While a repair is being tried, the small disc map shall show a beam from its middle to the edge of the audio, turning clockwise once every 2.4 seconds.
- [x] **UI-295**: While no repair is being tried and a track of the disc shown has been repaired, the disc ring shall show in its middle `Repaired` and how many tracks were.
- [x] **UI-296**: While the last repair tried on the disc shown could not mend it, the window shall say, on hovering the status of a track that differs from other rips, that a repair did not change it.
- [x] **UI-266**: While a spot that would be left to later has been re-read or retried for 15 seconds or more with no report, the Right now card shall give the headline `Stuck on a damaged spot` and, as what happens next, `Moves on if it can't get through, and comes back later if it has a try left.`
- [x] **UI-113**: The main view shall draw each mark of a ring segment whose item is not unreadable over the arc at its position, in its kind's colour, no narrower than 3 degrees and never beyond its arc, a mark of a kind later in the order of SES-188 over one earlier.
- [x] **UI-114**: The main view shall draw the whole arc of an unreadable item in the problem colour, with no marks on it.
- [x] **UI-115**: The main view shall show the disc's overall progress in the middle of the disc ring as `N%`.
- [x] **UI-116**: The main view shall show beside the disc ring `K of N tracks`, or `K of N files` for a disc with no audio tracks, K being the items placed.
- [x] **UI-117**: While Session provides no disc ring, the main view shall show no ring and no count.
- [x] **UI-118**: While the main view is at least 1,900 units wide, it shall show the disc in an area 600 units wide on the left, the figures in an area 700 units wide on the right, and the lists between them.
- [x] **UI-119**: The dashboard shall show the disc ring again at least 160 pixels across, with the overall percentage and the count inside it.
- [x] **UI-120**: The dashboard shall chart the read speed history as a line over the last five minutes, with a dashed line at the maximum for the loaded disc where known, shading the stretches whose reason was re-reading a damaged spot. The latest speed is stated once, by the speedometer of UI-212. The chart carries the scale of UI-561.
- [x] **UI-121**: The dashboard shall show the time spent on the disc as `h:mm:ss` and, where Session provides an estimate, `about N min left`, N rounded up to a whole minute.
- [x] **UI-122**: The dashboard shall show the number of trouble spots, being the disc's spots of all kinds, with their counts by kind in the form of UI-156 without its first part.
- [x] **UI-123**: The dashboard shall show the number of extra reads with `N min spent re-reading`, N rounded to a whole minute, or `under a minute spent re-reading`.
- [x] **UI-124**: While Session provides a read speed above zero and a position being read, the dashboard shall show an estimate of the disc's spin as `~N rpm`, N rounded to the nearest 10, labelled as an estimate worked out from the speed: the speed times 1.3 metres per second, divided by the circumference at the position's radius, the radius being the square root of 25 mm squared plus the position in sectors times 0.00883 square millimetres.
- [x] **UI-125**: The dashboard shall always show the spin tile while it is shown, and while there is no estimate shall show `—` in its place, with `stalled on a spot` beneath it while Session provides a read speed of zero, and `not reading` otherwise.
- [x] **UI-126**: The dashboard shall show, for each output format chosen for the disc, the size of its saved files, and the numbers of tracks saved, converting and waiting.
- [x] **UI-127**: The dashboard shall show the run totals as `This run: N discs, D`, D being the time since the app started in hours and minutes.
- [x] **UI-128**: While an item has more than one flagged region, the track list shall show `N spots to check` on its row in place of the list of regions, and shall show the list of regions under the row while the row is selected.
- [x] **UI-129**: The main view shall describe a disagreement region built by vote as `pieced together from N reads` in place of `reads disagreed`, N being the number of reads voted on.
- [x] **UI-130**: The main view shall write every position within a track as minutes, seconds and tenths of a second, `M:SS.T`, rounded down, wherever a position appears: the current step and the regions listed for a track.
- [x] **UI-131**: While Session provides a current step, the Right now card shall give it a headline: `Reading for the first time`; `Checking against the first read`; `Waiting for the drive to read a spot` for a retry; `Re-reading a damaged spot`; `Waiting for the drive to come back`; `Waiting for room on the save drive`; `Waiting for room on this computer's disk`; or `Working out a repair`.
- [x] **UI-132**: While the current step is a retry or a re-read, the line of UI-604 shall give `try A of L`, beside a row of L marks of which A are filled.
- [x] **UI-133**: While 3 seconds or more have passed since the time the current step carries, the line of UI-604 shall end with `S s`, S being whole seconds, written as `M min S s` from 60 seconds.
- [x] **UI-134**: While the current step is a retry and 10 seconds or more have passed since the time it carries, or the drive is hanging on a spot under UI-266, the Right now card shall show itself in the needs-attention tone.
- [x] **UI-135**: While Session provides no current step, the Right now card shall show no place, try, time or line about what happens next.
- [x] **UI-136**: While a disc is being processed, the main view shall refresh what it shows from Session at least once a second.
- [x] **UI-140**: The dashboard shall draw the read speed line from entry to entry, ending at the latest entry, and shall break the line across any stretch of more than 10 seconds with no entry, except as UI-265 says.
- [x] **UI-141**: The app shall take its light or dark appearance from the Windows app mode setting read once when it starts, and shall use the light appearance where the setting cannot be read.
- [x] **UI-142**: The app shall show the hand cursor over every button, toggle, checkbox, expander header, row of the track list and match in the naming question window.
- [x] **UI-143**: The Right now card shall give the headlines `Waiting for conversion to catch up`, `Reading a spot one small piece at a time` and `Trying again for missing audio` for those steps.
- [x] **UI-146**: While Session offers reading a track again and that track's row is selected, the track list shall show a button on the row, worded as in UI-270, which asks Session to read that track again.
- [x] **UI-147**: While Session does not offer reading a track again, or the track's row is not selected, the track list shall show no such button for it.
- [x] **UI-148**: For the step of starting over, the Right now card shall give the headline `Starting this disc over`, say `Waiting for the drive to finish what it is doing.`, and give as what happens next `Reads the disc again from the beginning.`
- [x] **UI-149**: The dashboard shall place each entry of its charts by how long before the right edge's moment its second was, the right edge standing for the present less the lag of UI-621, and shall redraw a chart while it is shown and any entry is still within the five minutes, whether or not the drive is reading, at least 5 times a second and often enough that a chart up to 1,875 units wide moves no more than a quarter of a unit at once.
- [x] **UI-265**: After an entry of zero, the dashboard shall hold the read speed line at zero until the next entry, however long after, and while the latest entry is zero shall carry the line to the right edge.
- [x] **UI-150**: The dashboard shall scale the read speed chart so that its top stands for 1.25 times the maximum for the loaded disc, or 1.25 times the highest entry where no maximum is known, raised to the next multiple of 4x that holds every entry, and shall not lower the scale while the same disc is shown.
- [x] **UI-152**: The window shall draw disc ring spots matched on re-reading in teal, confirmed by three reads in blue, voted in yellow, not checked in orange and silence in red, over green for audio whose two reads agreed, the six colours being distinguishable from one another in both the light and the dark appearance.
- [x] **UI-153**: Wherever the window shows a disc ring with at least one spot, the window shall show a legend naming each colour present: `both reads agreed`, `matched on re-read`, `three reads matched`, `pieced together by vote`, `not checked`, `silence`, `repaired`, and the names of the ratings 2 to 5 (UI-311); beneath the ring, or on a Finished card under `Rip details` (UI-620).
- [x] **UI-154**: The finished list shall show for each open disc the disc ring, and under `Rip details` (UI-620) the time spent as `H:MM:SS` with `M min re-reading` beneath it, the average read speed as `N.Nx`, the extra reads, the drive drop-outs where there were any, and the saved size of each format.
- [x] **UI-155**: While a finished disc's record has no rip figures, the finished list shall show `not recorded` in place of its time spent, average read speed and extra reads.
- [x] **UI-156**: The finished list shall show on each open track row (UI-510), where the track has any spot, its counts in the form `K extra checks · A matched · B triple-matched · C voted · D not checked · E silent`, leaving out every part whose count is zero.
- [x] **UI-157**: When the spots of a track are asked for, the window shall list them beneath the row: on a selected last disc's track one to a line, each with its position as `M:SS.T` and its kind; and in the finished list, under `Details` (UI-514), one line to each kind, giving how many, the kind and their positions, in the kind's colour.
- [x] **UI-158**: The finished list shall show first under a disc's `Rip details` the totals over all its tracks of the counts of UI-156.
- [x] **UI-159**: The naming question window shall word why a name is asked for by its cause: `No match was found for this disc. Type the name, or leave it for later.`; `The lookup site is not answering (error N). Type the name, or leave it and the lookup is tried again later.`; `No internet connection. Type the name, or leave it and the lookup is tried again later.`; `The lookup site took too long to answer. Type the name, or leave it and the lookup is tried again later.`
- [x] **UI-160**: While a text search is running, the naming question window shall disable Search and show `Searching…`, or `Searching… trying again (K of N)` while Naming reports a further attempt.
- [x] **UI-161**: When a text search ends, the naming question window shall show its outcome: `N matches`; `N matches with album and artist the other way round`; `No matches for ALBUM by ARTIST`; or the cause it got no answer, worded as in UI-159 without the second sentence.
- [x] **UI-162**: When a match found with album and artist exchanged is chosen, the naming question window shall fill the album and artist fields from the match.
- [x] **UI-163**: While speech is being recorded for a field, the naming question window shall mark that field's microphone button as recording and show `Listening…`; while the recording is being turned into text it shall show `Working out what was said…`; when no text results it shall show `Didn't catch that — try again`; and when no microphone is available it shall show `No microphone found`.
- [x] **UI-164**: The window, its dialogs and its notifications shall not refer to the app in the first person (the button `Stop here and keep what I have` speaks for the person pressing it), and the naming question window shall label its album and artist fields `Or type it:`.
- [x] **UI-173**: The naming question window shall word why a name is asked for as `No sure match was found for this disc. Pick one below or type the name.` while possible matches are listed, as `This disc's name could not be read from its files. Type the name, or leave it for later.` for a part that is never looked up online, and as `The lookup got no answer. Type the name, or leave it and the lookup is tried again later.` where no cause was recorded.
- [x] **UI-174**: The naming question window shall word one match as `1 match`, shall show `Type an album name to search` and send nothing when Search is pressed with the album field empty, and shall show `Getting ready…` from the press of a microphone button until recording starts.
- [x] **UI-175**: The window shall draw a spot that is hard to read and awaiting its check in pale blue (#85B7EB), name it `hard to read, check pending` in legends and on the disc map, or `hard to read, not verified` where the disc's Verify mode is off, and leave it out of the counts of UI-156.
- [x] **UI-176**: The disc map shall draw audio that is read and not verified in the colour of read once and name it `read, not verified`.
- [x] **UI-189**: Where a disc's Verify mode is off, the legend of its disc ring shall name green `read, not verified` in place of `both reads agreed`.
- [x] **UI-177**: Wherever the window lists a track's spots, it shall join spots into clips, two spots belonging to the same clip where the later starts less than 4 seconds after the earlier ends, each clip running from 2 seconds before its first spot to 2 seconds after its last, or from 5 seconds before to 5 seconds after on a rebuilt place, and never beyond the start or end of the track.
- [x] **UI-178**: The window shall show for each clip a play button worded `▶ M:SS – M:SS`, followed by `· N spots` where the clip holds more than one spot.
- [x] **UI-179**: When a clip's play button is pressed, the window shall play that stretch of the track's saved file through the default audio output, from the FLAC file where the track has one in the library and otherwise the MP3 file, and shall stop at the clip's end.
- [x] **UI-180**: While a clip is playing, the window shall show its button as a stop button, shall show how far through the clip playback is with a mark at each spot's place and a playhead drawn over the marks, and shall stop playing when that button is pressed or another clip is started.
- [x] **UI-636**: When a stretch of 60 seconds or less of a FLAC file is played, the window shall have it under way within 200 milliseconds of the press, and while it plays shall move the playhead at least 20 times a second to its end.
- [x] **UI-181**: While a track has no saved file that can be opened, the window shall disable the track's play buttons and give the reason: `not saved yet`, or `the save drive is not connected`.
- [x] **UI-182**: When a spot on the disc map is clicked, the disc map shall play the clip that holds that spot.
- [x] **UI-222**: The disc map shall redraw a view of 800 by 800 pixels in no more than 33 milliseconds at every zoom.
- [x] **UI-223**: While Session provides a current step with a position for the disc shown, the disc map shall mark the sector at that position of the step's track.
- [x] **UI-224**: While Session provides for the disc shown a position being read and no current step with a position, the disc map shall mark the sector at the position being read.
- [x] **UI-225**: The disc map's mark of UI-223 and UI-224 shall be a ringed dot at least 10 pixels across at every zoom.
- [x] **UI-226**: When only the marked sector changes, the disc map shall move the mark without repainting the disc.
- [x] **UI-227**: When the marked sector moves forwards by no more than 750 sectors, the disc map shall move the mark along the spiral to it at 30 steps a second or more, taking the time since the sector before it arrived, and no more than 500 milliseconds.
- [x] **UI-228**: When the marked sector moves backwards or forwards by more than 750 sectors, the disc map shall show the mark at it at once.
- [x] **UI-183**: If a clip cannot be played, then the window shall show `Couldn't play this: REASON` beside its button and leave the button usable.
- [x] **UI-184**: The settings shall offer a checkbox `Compare with other people's rips (CUETools Database)`, with beneath it `Sends the disc's track layout. No audio is sent or received.`
- [x] **UI-185**: While the disc is not being read in stages, the window shall show on the row of a track that is not still being checked `matches N other rips` where its verdict is matches, and `differs from other rips` in the warning colour where it is differs, unless UI-543 applies.
- [x] **UI-186**: While a track is repaired and the person has not said it sounds fine, the window shall show the track's row, in the Now view and in the finished list, as `repaired` with the mark ✚ and not as flagged.
- [x] **UI-220**: While a track is repaired and the person has not said it sounds fine, the window shall show a `Sounds fine` button on its row only where UI-258 allows it, which asks Session to take the track as sounding fine, while the row is selected in the Now view or on the last disc and while it is open in the finished list.
- [x] **UI-221**: While the person has said a repaired track sounds fine, the window shall show the track's row as verified and not as flagged, with `verified against other rips` before its counts.
- [x] **UI-187**: The window shall show for a disc with a lookup outcome one line: `K of N tracks match other rips`; `Not in the rip database`; or `The rip database is not answering (error N)`, `No internet connection — not compared with other rips`, `The rip database took too long to answer`, except as UI-576 words it while the disc is being read in stages.
- [x] **UI-165**: When a disc ring is clicked, the window shall open the disc map for that disc in a resizable window of its own, bringing forward the one already open for that disc.
- [x] **UI-166**: The disc map shall draw the disc's audio as a spiral outward between the radii of UI-302, each sector's place along the spiral in proportion to its place on the disc by length of line, a full disc taking 110 turns, each run in its status's colour: the six colours of UI-152, a dimmer green for read once, and grey for not read.
- [x] **UI-167**: The disc map shall draw every run of a spot kind or of a rating from 2 to 5, and of audio not agreed yet, at least 3 pixels long, and where one pixel of the line covers sectors of several statuses shall draw the status latest in this order: not read, both reads agreed, read once, read and not verified, sounds fine, not agreed yet, matched on re-reading, confirmed by three reads, voted, not checked, silence, rebuilt, rated 2, rated 3, rated 4, rated 5.
- [x] **UI-168**: The disc map shall draw a thin line across the spiral at each track's start with the track's number beside it.
- [x] **UI-169**: While the pointer is over the spiral, the disc map shall show for the sector under it `Track N · M:SS.T · sector S · STATUS`, the status worded as in the legend of UI-153, or `not read yet` or `read once, not yet checked`.
- [x] **UI-302**: The disc maps and their marks shall put a sector at the distance from the centre it has on a CD, a full disc of radius 58 mm filling the picture: the radius is the square root of 25 mm squared plus the sector's number times 0.00883 square millimetres, or times as much less as lets the disc's last sector lie at 58 mm.
- [x] **UI-303**: Both disc maps shall fill the part of a full disc outside the disc's audio with a colour of its own, unlike that of audio not read and of every status, and shall name it `No audio` in a legend beside each map.
- [x] **UI-170**: The disc map shall zoom about the pointer when the mouse wheel is turned, from the whole disc up to 40 times, shall move when dragged, and shall return to the whole disc when double-clicked.
- [x] **UI-171**: While the disc shown is being processed, the disc map shall redraw from Session's disc map at least once a second.
- [x] **UI-172**: The disc map shall show a legend naming each colour it uses.
- [x] **UI-471**: The disc map's window shall show beside the map the disc's cover, album, artist, count of tracks, length and tag, and for a finished disc when it was inserted.
- [x] **UI-472**: The disc map's window shall show under `Under the pointer` the place of UI-169 and, in the status's colour beside it, the status, and while the pointer is not over the spiral shall ask for it to be pointed at.
- [x] **UI-473**: The disc map's window shall show under `Hear this spot` the section player of the section of UI-315, or the play button of the clip where the spot has no section, and before a spot is clicked shall say that clicking one plays it.
- [x] **UI-474**: The disc map's window shall show the zoom as a percentage between buttons that zoom out and in by one wheel notch about the middle of the view, and a `Whole disc` button.
- [x] **UI-475**: The disc map's window shall say how many millimetres from the centre the disc's audio ends.
- [x] **UI-200**: While a disc ring's disc map can be opened, the window shall show with that ring a link reading `Open disc map` that opens the disc map as a click on the ring does.
- [x] **UI-201**: While the dashboard is shown and Session provides a disc map, the dashboard shall show a small disc map, at least 160 pixels across, under the heading `Disc map`.
- [x] **UI-202**: While Session provides no disc map, the dashboard shall show no small disc map and no heading for it.
- [x] **UI-203**: The small disc map shall draw the disc's audio, other than its spots and the audio not agreed yet, as rings in the colours of UI-166, each ring lying between the radii at which the spiral of UI-166 puts its stretch of one status, a spot taking on the status around it.
- [x] **UI-204**: The small disc map shall draw each spot and each stretch not agreed yet over the rings as an arc at the angles and radius the spiral of UI-166 gives it, at least 3 pixels thick and 4 pixels long, or as a ring where it takes a whole turn or more, a later one in the order of UI-167 lying over an earlier one.
- [x] **UI-277**: The disc map and the small disc map shall draw audio not agreed yet in pink, distinct from every other colour of the map in both the light and the dark appearance, and the disc map shall name it `read again, not agreed yet` in its legend and pointer text.
- [x] **UI-205**: When the small disc map is clicked, the window shall open the disc map as a click on the disc ring does.
- [x] **UI-206**: The small disc map shall redraw no more than once a second, and only when what it draws, placed to the nearest 10 degrees of a turn of the spiral, has changed.
- [x] **UI-237**: While the small disc map is shown and the drive is at a sector of the disc, as under UI-223 and UI-224, the small disc map shall mark it at its place on the spiral of UI-166 with a ringed dot at least 10 pixels across.
- [x] **UI-238**: The small disc map's mark shall move as under UI-227 and UI-228, without repainting the rest of the map.
- [x] **UI-108**: The main view shall write a position as whole minutes, two-digit seconds and tenths of a second from the start of the track, at 75 sectors a second, rounded down.
- [x] **UI-024**: The main view shall show each flagged track of the disc being processed with the kind and time position of each of its flagged regions.
- [x] **UI-025**: The main view shall show a placed track of a disc whose Verify mode was off with a mark different from both a checked track's and a flagged track's.
- [x] **UI-031**: The main view shall show a placed copied file as placed and checked, whatever the Verify setting.
- [x] **UI-076**: While Session offers Rip again, Try those again or Try again for the disc in the drive, the main view shall offer that action, the last two together as `Try all again` (UI-271).
- [x] **UI-077**: The main view shall offer Forget this disc on each entry of the Unfinished list.
- [x] **UI-078**: The main view shall offer Wrong album? and Make report on each entry of the Finished list.
- [x] **UI-079**: While the person has typed filter text for the Finished list, the main view shall show only the entries whose artist or album matches that text, case-insensitively. Alt+F shall take the person to the filter box.
- [x] **UI-026**: The main view shall show the Finishing, Needs a name, Problems, Unfinished and Finished lists each as a count that opens the list in place.
- [x] **UI-027**: While the Needs a name count or the Problems count is greater than zero, the main view shall emphasise that count.
- [x] **UI-028**: The main view shall offer settings for changing the drive and save folder, Verify, the output formats, eject-when-read, opening the reports folder, and opening the log folder.
- [x] **UI-029**: While a disc is being read, the main view shall disable changing the drive and save folder and show the reason.
- [x] **UI-032**: While a disc is being read, the main view shall show beside the Verify setting that a change takes effect from the next disc.
- [x] **UI-092**: While the measured read speed is under 0.5x, the dashboard shall write it as `under 1x` beneath the speedometer's speed in bytes.
- [x] **UI-094**: The main view shall offer the output formats as two checkboxes labelled `MP3` and `FLAC`.
- [x] **UI-095**: While only one output format is chosen, the main view shall not let that format's checkbox be cleared.
- [x] **UI-096**: While a disc is being read, the main view shall show beside the output format checkboxes that a change takes effect from the next disc.
- [x] **UI-097**: While Session offers Start over for the disc in the drive, the main view shall show a `Start over` button for it.
- [x] **UI-098**: When `Start over` is clicked, the main view shall ask `Start this disc over? Everything read so far will be read again.` with the choices `Start over` and `Cancel`, and shall tell Session to start the disc over only when `Start over` is chosen.

## Staying responsive

- [x] **UI-190**: The window shall take up what Session hands it at a priority below drawing and the person's input, in the order handed.
- [x] **UI-191**: While a disc is being read, the window shall begin handling a click or a change of focus within 100 ms.

## Read speed and audio read

- [x] **UI-210**: The window shall write a read speed in bytes as the multiple times 176,400 bytes a second: in MB/s to one decimal place from 1 MB/s, and in whole KB/s below that, 1 KB being 1,024 bytes and 1 MB 1,024 KB.
- [x] **UI-211**: The window shall write an amount of audio in whole MB from 1 MB and in whole KB below that, rounding the amount read down and the total to the nearest.
- [x] **UI-212**: While the dashboard is shown, it shall show a speedometer whose needle stands at the latest read speed on an arc running from zero to the top of the chart's scale, with a tick at the maximum for the loaded disc where known.
- [x] **UI-213**: While Session provides a read speed above zero, the dashboard shall write beneath the speedometer the speed in bytes and then the speed as `Nx`.
- [x] **UI-214**: While Session provides a read speed of zero, the dashboard shall rest the needle at zero and write `0 KB/s` and `stalled on a spot` in the needs-attention tone.
- [x] **UI-215**: While Session provides no read speed, the dashboard shall rest the needle at zero and write `—` and `not reading`.
- [x] **UI-216**: When the read speed shown on the speedometer changes, the dashboard shall move the needle to the new value over 250 milliseconds.
- [x] **UI-217**: While Session provides audio read and audio total, the dashboard shall show beside the speedometer `Read from this disc` with `R of T`, R being the audio read and T the audio total, leaving out R's unit where it is T's and writing R as T once the audio read reaches the total.
- [x] **UI-248**: While Session provides audio read again, the dashboard shall give that amount in place of the audio read out of the total, beside the speedometer under `Read again to check`.
- [x] **UI-276**: Where a line of the window holds a number that changes while a disc is processed, being the stage line, the time left, the tracks line or the run line, the window shall give the number the width it can grow to, so that the words after it do not move. Every digit of the main view and the dashboard shall be as wide as every other.


## Naming question

- [x] **UI-040**: The naming question shall state on its first line which disc it is for: "The disc that just came out" when opened by a disc's reading completing, and otherwise the date and time that disc was inserted (UI-546).
- [x] **UI-041**: The naming question shall show the track count or file count, and the total length, of the part of the disc it is asking about, and shall say whether it is asking about the disc's audio tracks or its files when the disc has both.
- [x] **UI-054**: When a naming question is opened for a part that has suggested text from incomplete on-disc text, or text the person typed before the question was last closed, the naming question shall start with that text in its Album and Artist boxes, the typed text taking precedence.
- [x] **UI-042**: When the naming question was opened because a lookup got no answer, it shall add that the disc could not be looked up and that the name may be typed now or left for a later retry.
- [x] **UI-043**: The naming question shall list the candidates supplied by Naming and let the person choose one and confirm it.
- [x] **UI-044**: When the person runs a search from the naming question, it shall show the results in place of the candidates, each with artist, album, year and track count.
- [x] **UI-045**: While the naming question's Album box contains text other than whitespace, it shall show Use this name anyway.
- [x] **UI-254**: The naming question shall have a Disc number box that may be left empty, keeps at most two digits and nothing else, is kept with the other typed text, and whose number, when above zero, goes with Use this name anyway.
- [x] **UI-046**: The naming question shall offer a speak button beside the Album box and beside the Artist box.
- [x] **UI-047**: While speech is listening for a box of the naming question, that box's speak button shall show a listening state and stop the listening when clicked.
- [x] **UI-048**: While speech is unavailable, the naming question's speak buttons shall be disabled and show the reason on hover.
- [x] **UI-049**: When speech returns text for a box of the naming question, that text shall replace the box's contents and be selected for editing, and no search or naming action shall be triggered.
- [x] **UI-050**: If speech returns `NothingHeard` for a box of the naming question, then "Didn't catch that — try again" shall be shown beneath that box's speak button.
- [x] **UI-051**: If speech returns `Failed` for a box of the naming question, then the failure reason shall be shown beside that box's speak button.
- [x] **UI-087**: If a pick made in the naming question did not succeed, then the naming question shall stay open and show `Couldn't get that album's details. Check the internet connection and pick it again.` until the person next confirms a pick, searches, chooses Use this name anyway or closes it.
- [x] **UI-088**: While a pick made in the naming question is being fetched, the naming question shall disable confirming a pick, searching and Use this name anyway, and shall keep Later available.
- [x] **UI-052**: When the naming question is opened by a disc's reading completing, it shall appear in front of other windows without taking keyboard focus from another application.
- [x] **UI-053**: The naming question shall offer Later, which closes it.

## Problem details

- [x] **UI-060**: The problem details view shall show the problem's reason and time and offer Open report and Copy report.
- [x] **UI-061**: When Copy report is chosen, the window shall place the full text of the problem report, obtained from Session, on the clipboard.
- [x] **UI-081**: While a problem has no report path, the problem details view shall disable Open report and Copy report.

## App icon

- [x] **UI-249**: The app's program file shall carry the disc map icon, for Windows to show on the file, the app's windows and its taskbar button.

## Notifications and sounds

- [x] **UI-070**: The window shall raise one Windows notification each time Session asks for one, and none of its own accord.
- [x] **UI-071**: When the person clicks a notification, the window shall come forward showing the view relevant to that notification.
- [x] **UI-073**: When the person clicks a needs-a-name notification, the window shall show that disc's naming question.
- [x] **UI-074**: When the person clicks a problem notification, the window shall show that problem's details.
- [x] **UI-075**: When the person clicks a notification that is neither a needs-a-name nor a problem notification, the window shall show the main view.
- [x] **UI-082**: The window shall raise each notification as a Windows app notification that Windows keeps in its notification centre.
- [x] **UI-083**: If Windows does not accept a notification because the app could not register for notifications or because sending it failed, then the window shall show that notification's text in a pop-up of its own that acts as that notification when clicked.
- [x] **UI-084**: While notifications for the app are switched off in Windows settings, the window shall not show a pop-up of its own in place of a notification.
- [x] **UI-085**: When the person clicks a notification after the app has closed, the app shall start.
- [x] **UI-086**: When the app closes, the window shall leave notifications already raised in the notification centre.
- [x] **UI-072**: The window shall play a done, needs-a-name or problem sound once each time Session asks for it, and none of its own accord, whether or not the window is visible.

## Stages and rebuilt audio

- [x] **UI-235**: While the disc being read is in its first read or repairing before a later stage is known, the window shall show under the disc's name the stage line, worded as `Reading every track — N of M`, or `Trying a repair from other copies` while a repair is being worked out.
- [x] **UI-236**: While the disc is being read in stages and Session provides the time left, the window shall show it as `about N min left`, or `at most N min left` in the rounds, written in hours and minutes from 60 minutes, beside the stage line under the disc's name or under the current step of the checking panel, and in the dashboard's time tile.
- [x] **UI-229**: While Session offers Stop here and keep what I have, the window shall show it in the checking panel as a `Stop checking and finish` button, which asks `Stop reading this disc? Spots not yet settled will be saved as they are and flagged.` with `Stop` and `Cancel`.
- [x] **UI-230**: While a placed track is still being checked, the window shall show one status on its row, in pink beside a pink mark, and no words of its comparison with other rips or of its spots, listing the spots while the row is selected.
- [x] **UI-231**: The window shall show a rebuilt track's row as `repaired:` and how many places were rebuilt, with its count of matching rips, and when the row is selected the number of samples changed, the number of places and the share left as read.
- [x] **UI-232**: For each rebuilt place the window shall offer two clips, `As read` and `Rebuilt`.
- [x] **UI-233**: The window shall draw rebuilt places purple on the disc ring and the disc map.
- [x] **UI-234**: The settings shall offer `Repair from the CUETools Database`, saying while a disc is being read that a change takes effect from the next disc.
- [x] **UI-595**: The settings shall offer `Use the graphics card for repairs`, under `Repair from the CUETools Database`, with the note `Faster, with the same results. Uses the processor when the card can't.`, and shall be usable only while repair is on.
- [x] **UI-239**: While the disc is being read in a stage after the first read, the window shall show a checking panel above the track list, scrolling with it, in place of the stage line.
- [x] **UI-240**: The checking panel shall be headed `All N tracks are saved to your library` when every track is placed, and `N of M tracks saved so far` otherwise.
- [x] **UI-241**: Under its heading the checking panel shall say why tracks are still being checked, where the disc was found in the other rips: `Now double-checking the N that don't match other people's copies.` (`the 1 that doesn't match` for one) where none of them matches a rip; `Now reading N tracks again, because only one other rip matches them.` (`1 track again, because only one other rip matches it`) where all of them do; and `Now double-checking the N that don't match other people's copies, and the M that only one other rip matches.` for both. Where the disc was not found it shall say `Now reading them again to check them.`, where no track is still being checked `Finishing up.`, and it shall add `You can eject any time.` when every track is placed.
- [x] **UI-242**: The checking panel shall list the steps `Read and save every track`, `Read the ones that don't match again` (`Read the ones with only one match again` where every track not confirmed by two rips matches one, `Read the unconfirmed ones again` where some do and some do not or none is left unconfirmed, and `Read every track again` where the disc was not found), `Re-read the bad spots (up to 8 rounds)` and `Finish`, marking each as done, current or still to come.
- [x] **UI-243**: The checking panel's current step shall add `— track T, N left` in the second read and `— round R of up to 8, N spots left` in the rounds, with a bar showing the share of the second read's reads made or of the 8 rounds done.
- [x] **UI-244**: The checking panel shall list the tracks that match other rips and the tracks still being checked, with runs of track numbers joined as `1–6`.
- [x] **UI-245**: The checking panel shall state the repair outcome only when it is `repaired`, naming the tracks repaired, or `not available for this disc`, or as UI-250 words a try that fell short.
- [x] **UI-246**: While every track is placed and the checking panel is shown, it shall say `If you eject or put in another disc, the saved files stay as they are, and checking carries on when this disc is back.`
- [x] **UI-247**: While the checking panel is shown, the disc ring's middle shall read `N of M checked`, counting the tracks no longer being checked, and the line counting saved tracks shall not be shown.
- [x] **UI-250**: Where the last repair try fell short, the window shall say `The repair from other copies could not fix it yet. Nothing was changed, and it will try again.` before the finish, and `The repair from other copies could not fix it. Nothing was changed.` at the finish.
- [x] **UI-251**: While every unsettled spot of the disc being read is set aside, the checking panel's current step shall read `Trying the spots that stall the drive: N left`, with no round number and no bar.
- [x] **UI-252**: While neither a disc nor a last disc is shown and the disc last shown is a finished disc with an unsettled or rebuilt spot, the main view shall show its name and, for each such track, the block of UI-468; before any disc has been shown since the app started, it shall do so for the newest finished disc that has such spots.
- [x] **UI-253**: Where a track row shows both a list of its spots and their play buttons, the window shall put the play buttons above the list.
- [x] **UI-255**: The Problems list shall also show, and the Problems count include, each finished disc with a track the person has not said sounds fine whose verdict is differs, or that is flagged without a verdict of matches, other than one with every section rated 2 or better, giving the disc's name, those tracks' numbers and why, when it was inserted, and the block of UI-468 for each of those tracks.
- [x] **UI-268**: While a clip plays, the saved file it was taken from shall stay free to be replaced.
- [x] **UI-269**: While the person has said that a flagged or differing track whose verdict is not matches sounds fine, the window shall show the track's row as placed and checked with the words `verified`, shall not say its spots are to be checked, and shall offer none of its spots to be played without the row being selected.
- [x] **UI-270**: While an audio track's row is selected and its save failed, the window shall show a `Try again` button on the row, which asks Session to save that track again; on any other row that offers reading the track again, the button shall read `Try again` where the track is flagged, unreadable, or differs and has not been said to sound fine, and `Read this track again` otherwise.
- [x] **UI-271**: While Session offers trying flagged tracks again or trying failed items again for the disc in the drive, the main view shall offer one `Try all again` button, which asks for each that is offered, trying the failed items first; the Problems list's button for a disc's failed items shall read `Try all again`.
- [x] **UI-272**: The Problems list shall offer, for a listed track with no flagged region, a play button for the whole of it.
- [x] **UI-274**: After a rating settles a track (UI-316), the Problems list shall say which disc and track were last so settled, with an `Undo` button that asks Session to take that rating back; the line shall stay in sight however far the list is scrolled.
- [x] **UI-275**: While the person has said a track sounds fine, the window shall show an `Undo sounds fine` button on its row, which asks Session to take that back, while the row is selected in the Now view or on the last disc and while it is open in the finished list.

## Rating sections

- [x] **UI-530**: The window shall give each rating its own colour wherever it shows one: 1 the colour for both reads agreed, 2 lime (#A8D63A), 3 tan (#C9A57B), 4 brown (#9C5A2C) and 5 wine (#A8185F), the same fills in both appearances, with text and tints of each that read on its own surfaces.
- [x] **UI-531**: The window shall draw on the disc ring, the disc map and the small disc map each sector rated 2 to 5 in the rating's colour and each sector that sounds fine in the colour for both reads agreed; the disc map and its legend shall name a rating by its name (UI-311) and, under the pointer, a sector that sounds fine as `sounds fine to you`, listing `Sounds fine` in its legend only where that colour is not already listed.
- [x] **UI-532**: The window shall draw each spot mark on a section's bar, split or whole, over the sectors it covers in the colour of the rating of the stretch holding them, and in the attention colour where they have no rating.
- [x] **UI-533**: The window shall draw each spot mark on a clip's progress bar in the colours of UI-532.
- [x] **UI-534**: While a track's spot has a rating, the window shall list it (UI-157) as `M:SS.T · ` followed by `sounds fine to you` or the rating's name, in the rating's colour.
- [x] **UI-535**: While a region of a track of the Now view or the last disc is rated 1, or the track is said to sound fine, the window shall write `sounds fine to you` for it in place of its kind and leave it out of the count of spots to check; while one is rated 2 to 5, it shall write the rating's name after its kind.
- [x] **UI-537**: A track has something to rate while it is a saved track of a finished disc, not still being checked, that is flagged or placed, has a saved file and has a section (UI-310); the window shall offer no `Sounds fine` button for such a track anywhere.
- [x] **UI-538**: While the Problems list is wide enough for two columns of cards (UI-300), the help card of UI-469 shall stand open in a column of its own to the right of the list, the list's cards standing in the columns left of it.
- [x] **UI-539**: While the Problems list is narrower than two columns of cards, the help card of UI-469 shall be pinned above the list, folded at first to its title and the five ratings' numbers and names, and opening to its full text.
- [x] **UI-540**: Wherever the window shows how a finished disc stands (its Finished card, the last disc, the disc map's window and its Problems card), it shall show the worst standing (UI-541) among its audio tracks, from worst: `Failed` or `Unreadable` in the problem tone; `Ruined`, `Damaged` and `Flawed` in the colours of ratings 5, 4 and 3; `Scratched` in the attention tone; and `Barely there` in the colour of rating 2. It shall show `Verified` in the good tone where every audio track is verified, and no status otherwise.
- [x] **UI-541**: A saved track's standing shall be the first of these that applies: none while it is still being checked; verified where the person has said it sounds fine; `Ruined`, `Damaged` or `Flawed` where its worst rating is 5, 4 or 3; where it matches other rips or is rebuilt, `Barely there` if its worst rating is 2 and else verified; where it is flagged or differs, `Scratched` while a section of it is not rated, and once every section is rated `Barely there` if its worst rating is 2 and else verified; and otherwise none.
- [x] **UI-542**: A verified track (UI-541) that other rips do not show to be right shall read `verified` in the Now view and on the last disc, and `Verified` in the finished list.
- [x] **UI-543**: While the person has said that a track that differs from other rips sounds fine, or every section of it is rated with 2 the worst, the window shall show for it `checked by ear · differs from other rips` in the quiet colour of other details.
- [x] **UI-544**: While every section of a saved track that the person has not said sounds fine is rated and the worst rating is 2, the window shall say `barely there` of it on the Now view and the last disc, with its mark and words in the colour of rating 2 and none of them in a warning colour.
- [x] **UI-545**: While a track's files carry the note of slight defects, the window shall say in place of UI-331's words `A note of slight defects, nothing major, is on this song's files, and its name is unchanged. Rating every section 1 takes it off.`
- [x] **UI-546**: Wherever the window shows when a disc was inserted, it shall give the date and the time of day, as `Dec 23, 1:06 pm`, with the year after the day where it is not the current year, as `Dec 23, 2025, 1:06 pm`.
- [x] **UI-547**: While every section of a track is rated and the worst rating is 2, the tag of UI-468 shall be `Barely there` in the colour of rating 2.

- [x] **UI-310**: For each saved track of a finished disc, the window's model shall provide as sections its clusters of flagged spots (UI-177), each of its rebuilt places, and, where it differs from other rips and has neither, the whole track.
- [x] **UI-311**: Each section shall offer the ratings 1 `Sounds fine`, 2 `Barely there`, 3 `Noticeable`, 4 `Bad` and 5 `Ruined`, telling which is chosen, and choosing one shall ask Session to record it for the section.
- [x] **UI-312**: While something has been said of a section, it shall give the name of its rating, or `Not fine` where it was said to be not fine without a rating, and offer an Undo that asks Session to take it back.
- [x] **UI-313**: While a track's disc is being read, the track is still being checked, or none of its files is saved, its sections shall offer no rating and no splitting.
- [x] **UI-314**: The Problems list, the finished list and the offered spots of the last disc (UI-252) shall provide the sections of the tracks they show, the finished list while the track's row is open.
- [x] **UI-315**: When a spot of a finished disc is clicked on its disc map, the map shall provide the section the spot is in and play that section's clip.
- [x] **UI-316**: When a rating leaves every section of a track rated 2 or better, the window shall say `<album>, track N, <times> rated <rating> · <name>`, the name being that of the rating given, in the line of UI-274, whose Undo shall restore what was said of that section before.
- [x] **UI-317**: The window shall provide the help card `What to listen for`, with its introduction and the name and description of each of the five ratings, open at first and foldable.
- [x] **UI-318**: A section shall give its times with its count of spots, `rebuilt` for a rebuilt place, or `Whole track` before the times of a whole track.
- [x] **UI-319**: A section shall give the place last played in it, or chosen on its bar (UI-452), as a share of its bar (UI-637) and as `elapsed / length` of it, keeping it when playing stops.

## Splitting a section

- [x] **UI-320**: A section shall open its split editor on `Split…` and close it on `Done`, and the editor shall stay as it is while the lists are brought up to date.
- [x] **UI-321**: When asked to split a section at the playhead or at a place on its bar, the window shall ask Session to add a divider there, unless a piece would be shorter than one second.
- [x] **UI-322**: While a divider is dragged, it and the times of the pieces beside it shall follow, staying at least one second from the neighbouring divider or end; when it is let go, the window shall ask Session to record it.
- [x] **UI-323**: When asked to join a piece with the next, the window shall ask Session to remove the divider between them; the last piece shall not offer it.
- [x] **UI-324**: A split section shall provide each piece with its times, count of spots, own clip, rating and Undo, and shall offer no rating as a whole.
- [x] **UI-325**: A section shall provide the times to write under its bar: the start of the bar (UI-637), and round times within it.
- [x] **UI-637**: A section's bar shall cover all that the section's play button plays, with the part before and after the section itself drawn dimmer.
- [x] **UI-326**: Sections of one track shall not overlap: where the audio heard around two of them does, each shall end half way between their spots.

## The section player

- [x] **UI-683**: When a change to a disc alters only what a listed track or a Problems card says of itself, the Window shall change those words where they stand, on the Problems list, the offered spots and the last disc, and shall build neither the track's section players nor another disc's entry again.
- [x] **UI-450**: The Problems list shall show on a damaged disc's card, in track order with the tracks of UI-255, each rebuilt track of the disc that matches other rips, that the person has not said sounds fine and that does not have every section rated 2 or better, with a section for each of its rebuilt places; a disc with no track of UI-255 shall not be listed for its rebuilt tracks.
- [x] **UI-451**: While a damaged disc's card lists rebuilt tracks under UI-450, it shall show beside its tag a second tag in the good tone, `Track N repaired`, or `Tracks N and M repaired` for more than one.
- [x] **UI-452**: When the person presses or drags on a section's bar, the section's playhead shall follow; when it is let go while a clip of the section is playing, playing shall carry on from the playhead, in the same clip or, where a piece was playing and the playhead is in another, in that piece, and shall stop where less than half a second of it is left.
- [x] **UI-453**: When a section's or a piece's play button is pressed while nothing of the section is playing, the window shall play that section or piece from the playhead where the playhead is within it and at least half a second before its end, and otherwise from its start.
- [x] **UI-454**: When the play button of a section is pressed while a clip of that section is playing, or that of a piece while the piece is playing, the window shall stop playing and leave the playhead where it is.
- [x] **UI-455**: While a section's bar has the keyboard focus, the left and right arrow keys shall move the playhead by one second, and while a divider has it, they shall move the divider by one second; letting the key go shall do what letting the pointer go does (UI-452, UI-322).
- [x] **UI-456**: While a section is split and its editor is closed, the section shall say `In N pieces · M rated` in place of its rating buttons.
- [x] **UI-457**: The section player shall draw the playhead over the spot marks, the pieces and the dividers.
- [x] **UI-458**: While a clip of a section is playing, the section's play button shall show a pause mark and the section shall be shown raised.
- [x] **UI-459**: The section player shall show the rating chosen on its button and by its name in the colour of the rating (UI-530): the good colour for 1, the rating's own colour for 2, 3, 4 and 5, and the attention colour for `Not fine`.
- [x] **UI-460**: The section player shall show `Undo` beside a rating that can be taken back, for a section and for a piece.
- [x] **UI-461**: While a section's split editor is open, the section player shall show in place of the section its bar, with each piece in the colour of its rating and a neutral colour while it has none, its spot marks as under UI-532, its dividers, its times, `Split at playhead`, `Done`, and a row for each piece with its play button, times, count of spots, rating buttons and, except on the last, `Join with next`.
- [x] **UI-462**: When the bar of an open split editor is double-clicked, the window shall add a divider there (UI-321), and when a divider is dragged, it shall move as in UI-322.
- [x] **UI-463**: The section player of a rebuilt place whose audio as read is kept shall offer `As read` and `Rebuilt`, each played from its start.
- [x] **UI-589**: The section player of a section holding a place an attempt changes (SES-336) shall offer under `Attempts` the place's clip `As read` and, for each attempt changing a place in the section, its clip named `Attempt 1 · solved parts`, `Attempt 2 · solved and filled`, or `Attempt N` for any other number, each played from its start.
- [x] **UI-590**: While a section can be rated, the section player shall offer `Use this` beside each attempt clip of UI-589 whose attempt is not chosen, which has Session choose that attempt (SES-337).
- [x] **UI-591**: While an attempt of the track is chosen, the section player shall show `Chosen by ear` beside its clip, and while the section can be rated shall offer `Go back to as read`, which has Session go back (SES-337).
- [x] **UI-464**: While a section cannot be played, the section player shall disable its play buttons and give the reason (UI-181), and after a try that failed it shall show why (UI-183).
- [x] **UI-465**: Where the section player is too narrow for a row's parts, it shall wrap them onto a further line. While the row of rating parts fits one line only across the whole player, it shall start under the play button rather than under the bar.
- [x] **UI-466**: The card `What to listen for` shall show each rating's number and name in the rating's colour (UI-530), and while folded shall show its title and the five numbers with their names.
- [x] **UI-467**: The section player shall name its bar, its dividers and its play and rating buttons for assistive technology, giving the bar's position as a percentage and telling which rating is chosen.
- [x] **UI-468**: A listed track's block shall show the track's number and title, what it says of itself (UI-330), in a tag in the problem tone for guessed audio, the attention tone while a section is left to hear, and the colour of the worst rating (UI-459) once all are rated, and, while the block is open (UI-632), its section players (UI-633) and its damage note (UI-331).
- [x] **UI-632**: A listed track's block (UI-468) shall be folded at first, showing its number, title and what it says of itself; pressing that line shall open a folded block and fold an open one, and a folded block shall hold no section player.
- [x] **UI-633**: An open block (UI-632) and an open row (UI-513) shall show the section players of the first 10 of the track's sections in their order, and, while it has more, a `Show more` button saying how many are left, each press of which shows the next 10.
- [x] **UI-634**: Which blocks are open, and how many of a track's sections are shown, shall be kept from one view to the next while the app runs.
- [x] **UI-635**: The play buttons on the last disc's selected track (UI-375) shall be the first 20, with a `Show more` button saying how many are left, each press of which shows the next 20.
- [x] **UI-469**: While the Problems list shows a damaged disc, the window shall show the help card of UI-317 with it, outside the list's cards, staying in place while the list scrolls.
- [x] **UI-470**: A section or piece said to be not fine without a rating shall be shown as `Not fine` with no rating chosen, and shall count as not rated in UI-330 and UI-456.

## What a listed track says

- [x] **UI-330**: A listed track shall say `repaired: N places · matches M other rips` where it is rebuilt, `does not match other rips · no spot to point at` where it has no section but the whole track, the seconds of guessed audio where it has one section, with damaged audio and not rated 1, and otherwise how many sections are still to hear, being those with a part not rated, or that all are rated.
- [x] **UI-331**: While a listed track's files carry a damage mark, it shall say so and that rating every section 1 takes it off, and give the track's title with its label.

## Asking for a dirty disc to be cleaned

- [x] **UI-256**: While cleaning is offered, the window shall show above the tracks that the disc is struggling and how to wipe it, with `Eject to clean it` and `Carry on without cleaning`.
- [x] **UI-257**: While a disc waits to be cleaned, the window shall ask for it to be cleaned and put back, say how many tracks are saved, which would not read and which do not match, how to wipe it, and that putting it straight back carries on.

- [x] **UI-258**: While a saved track is flagged, or its verdict is differs and is not being read, it is not still being checked, its verdict is not matches, the person has not said it sounds fine, its row is selected and it has nothing to rate (UI-537), the window shall show the `Sounds fine` button on the row, in the Now view and in the finished list.

- [x] **UI-262**: While Session offers candidates for the disc being read, the main view shall ask "Which album is this?" above the tracks, with one button per candidate giving its artist, album and year, and a `None of these` button, hiding the Right now card meanwhile where the disc's area is less than 780 units tall.
- [x] **UI-263**: While a pick made in the main view is being fetched, the window shall not take another, and if it fails shall say so beside the choices, which can be pressed again.
- [x] **UI-264**: When the person presses `None of these`, the window shall ask Session to open the naming question for the disc's audio tracks, and a click on the notification of SES-241 shall bring the main view forward without opening it.

## Disc cards

- [x] **UI-280**: The main view shall show each entry of the Finishing, Needs a name, Problems, Unfinished and Finished lists as a card of its own, with a cover, the disc's name, a tag saying how the disc stands, and the entry's actions.
- [x] **UI-281**: Where a list entry's name holds ` – `, its card shall show what follows the first one as the title and what precedes it beneath; otherwise it shall show the whole name as the title.
- [x] **UI-282**: A Finishing card shall say how many of the disc's items are still to finish and show a bar of the share finished.
- [x] **UI-283**: A Needs a name card shall show the title `Unknown disc`, its count of tracks or files, their length and when the disc was inserted, and `Name it…` as a filled button.
- [x] **UI-284**: A card's tag shall be: `N still to finish` in the good tone for Finishing; `Waiting for a name` in the attention tone for Needs a name; the damaged disc's reason in the attention tone, or the problem's reason in the problem tone, for Problems; `Not finished` in the plain tone for Unfinished; and for Finished, the disc's status (UI-540) where it has one, and no tag otherwise.
- [x] **UI-285**: The Finished list shall open the card of the newest finished disc and fold every other card to its cover, title, artist, insertion time and tag.
- [x] **UI-286**: When the person presses a Finished card's chevron, the card shall open if folded and fold if open, and it shall stay so while the app runs, whether or not the list is filtered or closed meanwhile.
- [x] **UI-510**: When the person presses anywhere on an audio track's row in a Finished card, the row shall open if folded and fold if open; it shall show an arrow pointing right while folded and down while open, and be highlighted while the pointer is over it.
- [x] **UI-511**: A Finished card's audio track row shall be folded at first, and shall open and fold only when pressed (UI-510).
- [x] **UI-512**: A folded track row shall show the track's number, its title and one status in the colour of its tone or rating: its standing's word (UI-541) where that is a rating or `Scratched`; else `To confirm` in the attention tone where it has a section to confirm (UI-605) not yet rated; else `Repaired` where it is repaired; else `Verified` where it is verified or matches other rips.
- [x] **UI-605**: A track's block (UI-468) and open row (UI-513) shall hold a section player for each section of the stretches to confirm that Session provides (SES-343), with the rating and splitting of any section, whose words give `N spots to confirm` (`1 spot to confirm`) where a section of flagged spots gives `N spots`.
- [x] **UI-664**: No two sections of a track shall share a sector: a stretch to confirm that lies among the spots of another section shall be part of that section, and the other stretches to confirm shall be grouped (UI-177) only as far as the next other section.
- [x] **UI-606**: The section player of a section of flagged spots, a stretch to confirm or a marked part, of a track with no chosen attempt, shall offer while the section can be rated a `Use` row of `As read` and `Best guess`, showing `in use` beside the one in the track (SES-351); pressing `Best guess` shall have Session put it in (SES-349), and pressing `As read` while a guess is in shall have Session take it out (SES-350).
- [x] **UI-607**: While a guess is in for a section, the section player shall show under its `Use` row `Hear it` with a play button for the part's clip as read (SES-351).
- [x] **UI-608**: The `Use` row shall say `Putting in the guess…` while Session puts a guess in or takes one out for the section, and `Nothing here stands out to change` once Session says a guess changed nothing (SES-353), until the section's guess is next asked for.
- [x] **UI-610**: An open track row (UI-513) and a track block (UI-468) of a placed track of a finished disc whose verdict is not matches shall offer `Mark a part…`, which shows the mark editor in its place.
- [x] **UI-611**: The mark editor shall show the whole track as one bar with the sections already listed shaded, a stretch three seconds long from the playhead or up to the track's end whose two edges can be dragged, the stretch's start and end as `M:SS.T`, `Mark` and `Cancel`.
- [x] **UI-612**: `Mark` shall have Session mark the stretch (SES-346) and close the editor, and shall be disabled beside `Overlaps a part already listed` while the stretch overlaps a section already listed; `Cancel` shall close the editor.
- [x] **UI-630**: The `Use` row (UI-606) shall offer `AI guess` after `Best guess`, showing `in use` where the part's guess is an AI guess, and pressing it shall have Session put an AI guess in (SES-354); where its disc has no track to learn from (SES-357) it shall be disabled, saying on hover `Nothing to learn from: no song on this CD matched other rips`.
- [x] **UI-631**: While Session learns a disc's sound for a section's track (SES-355), the section's `Use` row shall say `Learning this CD's sound… N%` with `Stop`, which has Session stop learning.
- [x] **UI-613**: The section player of a marked part shall give in its words `marked by you` where a section of spots gives its count, and shall offer `Remove`, which has Session remove the part (SES-348).
- [x] **UI-513**: An open track row shall show what the block of UI-468 shows for a track with sections, and for any other saved track a player of the whole track with no rating and no splitting.
- [x] **UI-514**: An open track row shall show a `Details` link and no other words about the track until it is pressed; then its damage note, how it compares with other rips, its counts (UI-156), what repair changed, play buttons for the clips (UI-177) of those spots that lie outside every section of the row, and its spots (UI-157).
- [x] **UI-515**: An open track row's details (UI-514) shall hold `Read this track again`, which asks Session to read the track again, and which is disabled beside the reason unless the track's disc is in the drive and Session offers it.
- [x] **UI-596**: While an open track row of a Finished card has a track that can be read deeply (SES-341), the window shall show `Deep read the given-up parts` beside `Read this track again`, enabled and disabled as that button is.
- [x] **UI-516**: An open Finished card shall show `Rip again` at its foot, which asks Session to rip the disc again, and which is disabled beside the reason unless the disc is in the drive and Session offers it.
- [x] **UI-517**: `Tracks and files` shall be unfolded on a Finished card at first, and shall fold and unfold when pressed.
- [x] **UI-620**: An open Finished card shall fold its counts, figures and colour key under `Rip details`, folded at first, and keep it as the person leaves it while the app runs.
- [x] **UI-518**: A track row of the disc in the drive or of the last disc shall put its words about the track onto further lines where they would leave its title less than a third of the row.
- [x] **UI-287**: The window shall show each play button as a rounded chip with a round play mark, a stop mark while its clip plays, and the chips of a track shall wrap side by side.
- [x] **UI-288**: Each count button that opens a list shall show the list's count in a badge beside its name.
- [x] **UI-289**: A card's cover shall be the front picture embedded in a saved file of the disc, a FLAC file where there is one and an MP3 file otherwise.
- [x] **UI-290**: While a card has no cover to show, because no file is saved, the save drive is not connected, the file has no picture or it cannot be read, the card shall show a plain disc in its place, except where UI-553 or UI-554 gives it the cover.
- [x] **UI-291**: The window shall read covers off its own thread, at most one at a time, and only for cards that have been shown, showing the plain disc until the picture arrives.
- [x] **UI-292**: The window shall keep a cover once read for the rest of the run, and shall try again, when its card is next shown, a file that could not be read.
- [x] **UI-587**: The window shall decode the cover of a saved file off its own thread, showing the plain disc until it is decoded, and shall show it at once on a further card while it is still in use on another.
- [x] **UI-300**: The lists shall lay their cards in as many equal columns as fit at 560 units each, one where fewer fit, 20 units apart and none wider than 720 units, filling them from left to right in list order, each card directly under the previous card of its column.
- [x] **UI-301**: A list that scrolls on its own shall build only the cards in or near what is in view.
- [x] **UI-519**: When the size of a list that scrolls on its own changes, the list shall keep the cards it has built, dropping those neither in nor near view when it is next scrolled.
- [x] **UI-522**: When a list that scrolls on its own is first shown or its size changes, the list shall lay out only the cards in view, and shall lay out the cards near view once the size has stood still for 200 ms or the list has just been loaded.
- [x] **UI-588**: When a list that scrolls on its own lays out the cards near view after being first shown or after its size changed, it shall build or lay out one of them at a time, letting the window draw and answer the person between one and the next.

## The disc's cover

- [x] **UI-350**: While the cover of the disc in the drive is downloading, the window shall show its percentage in the cover's place and the line `Cover: downloading from MusicBrainz · 60%`, leaving the percentage out where it is not known.
- [x] **UI-351**: While the disc in the drive has a cover, the window shall show it in the disc header.
- [x] **UI-352**: While no cover was found for the disc in the drive, the window shall show `No cover found online` and offer `Search for a cover…`.
- [x] **UI-353**: When the person asks to search for a cover, the window shall open the search with the disc's album and artist as its text and search at once, unless it has already searched for this disc.
- [x] **UI-354**: The window shall show each picture as the search finds it, select the first until the person selects another, and say how many were found, that none was, or that the search got no answer.
- [x] **UI-355**: When the person chooses a picture file, the window shall add the picture to those shown and select it, and shall say so where the file cannot be read.
- [x] **UI-356**: When the person presses `Use this cover`, the window shall ask Session to use the selected picture for the disc, and shall say so where it could not be used.
- [x] **UI-357**: When the person presses `Later`, the window shall close the search and stop a search under way.
- [x] **UI-358**: When the disc in the drive changes or gets a cover, the window shall close the cover search, and on a change of disc shall forget its text and pictures.
- [x] **UI-550**: While a disc on a Finished card, a Problems card or the last disc has no cover found, the window shall offer `Search for a cover…` there.
- [x] **UI-551**: When the person asks there, the window shall open on that card the search of UI-353 to UI-357 for that disc, whether or not the disc is in the drive.
- [x] **UI-552**: While that search is open and the disc's save folder's volume is not attached, the window shall say that the files cannot be reached and that the cover chosen is kept and added when the save drive is back.
- [x] **UI-553**: While a disc's cover is still to be written into its files, the window shall show that cover on the disc's cards and say `The cover is not in the files yet`, adding `It will be added when the save drive is connected again` where the save folder's volume is not attached.
- [x] **UI-554**: When a cover the person chose is used for a disc, the window shall show it on that disc's cards without waiting for its files to be read again.
## The last disc

- [x] **UI-370**: While Session provides a last disc, the window shall keep its name, cover, tracks, ring, disc map, figures and dashboard available to show, until Session provides none.
- [x] **UI-371**: The window shall say of the last disc `Came out at H:MM am · K of N saved`, the time in local time and left out with its separator where there is none.
- [x] **UI-372**: The window shall show for the last disc the status of UI-540, and no tag where it has none.
- [x] **UI-373**: The window shall show for the last disc tiles for time on disc, trouble spots, extra reads, average read speed and drive drop-outs where there were any, trouble spots detailed as `N settled · M left`.
- [x] **UI-374**: The window shall offer the last disc's tracks that have an unsettled or rebuilt spot, each with its sections to hear and rate.
- [x] **UI-375**: The window shall offer on the last disc's selected track its counts, its spots, their play buttons, what repair changed, `Sounds fine` where UI-258 allows it, and `Undo sounds fine` under UI-275, keeping the selected row from one view to the next.
- [x] **UI-376**: While the last disc is out of the drive, the window shall show `Rip again` unavailable with `Put it back in to rip it again`.
- [x] **UI-377**: The read speed chart of the last disc shall be drawn as at the time of its history, not moving.
- [x] **UI-378**: The disc map opened from the last disc shall show it whether or not it is listed as finished.
## Disc details

- [x] **UI-340**: When the person opens a Needs a name card of an audio-track part, the main view shall give that disc's details, keeping them current as the disc's record changes, and shall close them when the card is closed or its disc no longer needs a name, holding the details of one disc at a time.
- [x] **UI-341**: The disc details shall give the MusicBrainz disc ID, the FreeDB / CDDB ID, the AccurateRip ID and the CUETools TOC ID, each able to be copied.
- [x] **UI-342**: The disc details shall give the on-disc text's album artist and title, or that the disc has none, or that it was not read; the barcode and the first audio track's ISRC, each able to be copied where one was read, and otherwise saying that the disc carries none, that the drive did not answer, or that it has not been read; and the layout: the count of audio tracks, their total length, the count of data tracks, and either `no hidden track` when track 1 starts within 2 seconds of the start of the disc or the time before track 1.
- [x] **UI-343**: The disc details shall give each audio track's two-digit number and its length in minutes and seconds.
- [x] **UI-344**: The disc details shall say what MusicBrainz answered for the disc ID, and for the track lengths where the disc ID matched no album, or that it has not answered, with the cause where the last lookup got no answer; and what the CUETools Database answered, with the number of rips of the disc where it is there, or that it has not been asked. They shall name no service the app does not ask.
- [x] **UI-345**: When asked to copy a value of the disc details, the Window shall place that value on the clipboard, and when asked to copy all details, a text holding every label and value shown.
- [x] **UI-346**: When asked to open the MusicBrainz search, the Window shall open in the person's browser the MusicBrainz table-of-contents page for the disc's disc ID and track positions.
- [x] **UI-347**: When asked to look again, the Window shall ask Session to, shall report that it is looking until that completes, and shall not ask a second time meanwhile.

## The areas of the window

- [x] **UI-400**: The main view shall show a bar along its top with the app's name, the status line of UI-020, the drive, save folder, free space and discs remaining of UI-021, and the settings button.
- [x] **UI-598**: While Naming reports discs being looked up for genres (NAME-178) and there is no current step, the Right now card shall show under its status, each on a row of its own, the title `Adding genres`, a progress bar filled to the share of all the songs that are done, `N of M CDs · N of M songs`, and `<album>: N of M songs` for the album being done; and nothing of them otherwise.
- [x] **UI-599**: While the save folder is not reachable, what UI-598 shows shall give `The songs are tagged when the music drive is back`; while it is reachable and the next pass is waiting, `MusicBrainz isn't answering, trying again at` and the time of that pass.
- [x] **UI-600**: While UI-599 gives a reason, the title shall be `Adding genres paused`, no album shall be shown and the progress bar shall take the colour of something needing attention; while Naming reports a longer wait between requests and nothing is paused, `Going slower, MusicBrainz is busy` shall be shown.
- [x] **UI-601**: While Naming reports discs being looked up for genres and there is a current step, the main view shall show under the Right now card, in place of what UI-598 shows, one muted line `Adding genres · N of M CDs`, with ` · going slower` while requests are spaced further apart, or `Adding genres paused · ` and the reason of UI-599, beside a small progress bar.
- [x] **UI-401**: The widths of the main view's areas shall not depend on whether a disc is in the drive or being read.
- [x] **UI-402**: While the main view is at least 1,000 and less than 1,900 units wide, it shall show the disc in an area 420 units wide on the left and, in the rest, either the open list or, while none is open, the figures.
- [x] **UI-403**: While the main view is less than 1,000 units wide, it shall show either the open list or, while none is open, the disc.
- [x] **UI-404**: While the main view is less than 1,900 units wide, it shall show before the lists' tabs a tab `This disc`, which closes the open list and is marked as open while no list is.
- [x] **UI-405**: While the main view is at least 1,900 units wide and no list is open, it shall open the Finished list.
- [x] **UI-406**: When the tab of the open list is pressed, the main view shall leave the list open.
- [x] **UI-407**: While the main view is less than 1,000 units wide, a list is open, and the disc is asking for a name (UI-262) or to be cleaned (UI-256, UI-257), the `This disc` tab shall be shown in the needs-attention colour.
- [x] **UI-520**: When the main view is given a new width, it shall choose what that width calls for (its areas, the sizes in the disc's heading and the last disc's, and how the figures stand) before anything is laid out, so that everything is laid out once for that width.
- [x] **UI-521**: When the width of a disc card or of a track row in the disc's area changes, a title, line or fact that fits on one line at both widths shall be neither laid out nor drawn again.

## The disc's area

- [x] **UI-408**: While Session provides a disc in the drive, the heading of the disc's area shall show the disc's cover, or while there is none yet a plain disc; and while the cover is downloading, its percentage and a bar over that place, with the cover's progress in words. A title too long for one line shall take a second before it is cut short.
- [x] **UI-409**: While no cover was found for the disc in the drive, the heading of the disc's area shall say so beside a `Search for a cover…` button, wherever the search is offered, which opens the panel of UI-410.
- [x] **UI-410**: While the cover search is open, the disc's area shall show a panel headed `Find a cover` with the search text, `Search`, the pictures found with the selected one marked, how the search stands, `Later`, `Choose a picture file…` and `Use this cover`, which can be pressed only while a picture is selected.
- [x] **UI-411**: The disc's area shall give each track row an equal height of 24 to 38 units, the most at which the area's contents fit without scrolling, a row growing where its own contents need more.
- [x] **UI-412**: The Right now card shall be headed `Right now`, and where there is no current step shall show the status line as its headline.
- [x] **UI-578**: While the current step has a track and a position in it, the line of UI-604 shall give `Track N, at M:SS.T`; a first or second read shall leave off the tenth (`Track N, at M:SS`); a step with no position shall have no place, the list of tracks showing which track it is.
- [x] **UI-579**: The Right now card shall give as what happens next, labelled `Next`: for a re-read, `Stops once reads agree. If they never do, the spot is marked for you to check.`; for the second read, `Anything that differs is read again later.`; for reading a spot one piece at a time, `A piece it still can't get is left silent and marked for you to check.`; for trying missing audio again, `Keeps the audio only if two reads agree; otherwise the silence stays.`; and nothing for a first read, a retry that is not hanging, or a repair.
- [x] **UI-580**: While waiting, the Right now card shall give as what happens next: for the drive, `Carries on when the drive answers again.`; for the save drive, `Goes ahead once there is room on it.`; for this computer's disk and for conversion, `Carries on by itself once there is room.`
- [x] **UI-581**: While a repair is being worked out, the Right now card shall say `The drive is not needed for this.`
- [x] **UI-582**: While the read speed's reason is that it was slowed after a read problem or that the drive has limited it for the disc, the line of UI-604 shall say so for a first or second read, as `Slowed down after a read problem on this disc` or `The drive has limited its speed for this disc`.
- [x] **UI-604**: While Session provides a current step, the Right now card shall show one line of headline and one line under it, the same height for every step: the place for a first or second read, or `Copying the audio from the disc` and `Reading it again to compare` while there is no position, the place and try of a step at a spot, and for a wait what ends it.
- [x] **UI-583**: The Right now card shall carry a button `Open log` that opens the log file being written, in the program Windows opens such files with.
- [x] **UI-584**: While Session provides a current step, the Right now card shall stand above the disc's scrolling part, edged in an accent colour with its headline in the largest type of the disc's area; otherwise it shall stand at the foot of the disc's area in the plain look of a card.
- [x] **UI-585**: While Session provides a read speed and the speedometer is not shown, the Right now card shall show, labelled `Speed`, the speed in bytes followed by ` · Nx`, or ` · stalled on a spot` at zero, above any reason under UI-582, the number written with no padding before it.
- [x] **UI-586**: While the Right now card states the current speed under UI-585 and Session provides audio read, the card shall show beside it the amount under the label and in the words the dashboard uses (`Read from this disc`, `412 of 702 MB`; `Read again to check`, `120 MB`), the numbers written with no padding before them.
- [x] **UI-413**: While Session provides a last disc, the disc's area shall show `Put the next CD in drive F:`, F being the selected drive, above the last disc's cover, album, artist, when it came out, how it stands, ring and figures. A title too long for one line shall take a second there before it is cut short.
- [x] **UI-414**: While Session provides a last disc, the disc's area shall offer for it `Wrong album?`, `Make report` and the disc map as its card in the Finished list does, and show `Rip again` disabled beside the reason of UI-376.
- [x] **UI-415**: While Session provides a last disc, the disc's area shall list its tracks, with `Sounds fine` and `Undo sounds fine` on the selected one under the conditions of UI-258 and UI-275.
- [x] **UI-416**: While Session provides a last disc with a spot to listen to (UI-374), the disc's area shall show the block of UI-468 for each such track, once, headed `Repaired spots` while every track listed was repaired and matches other rips, and `Spots to check` otherwise; the spots offered once a disc is out shall be headed the same way.

## The figures' area

- [x] **UI-417**: The figures' area shall show the figures of the disc in the drive under the title `This disc`, those of the last disc under the title `Last disc` while Session provides one, and otherwise say that a disc's figures appear there.
- [x] **UI-418**: Where a disc ring in the figures' area has no spot to name, its legend shall name `read` and, while some of the disc is not read, `still to read`.
- [x] **UI-419**: The small disc map's legend shall name each status it shows and `No audio`.
- [x] **UI-423**: While a repair is being tried, the disc map shall show a circle spreading from the middle of the disc to the edge of the audio as the share of the try done rises.

## Motion and colour

- [x] **UI-420**: Where Windows is set to show no animations, the lights and the beam of UI-293 and UI-294 shall be shown standing still.
- [x] **UI-421**: While a disc ring or small disc map is not visible, its lights or beam shall not be animated.
- [x] **UI-422**: Every text colour of the light and the dark appearance shall have a contrast of at least 4.5 to 1 with the window's background, the sides and the cards of that appearance.

## Settings, setup and the small windows

- [x] **UI-490**: The settings panel shall be headed `Settings` and show its choices in the groups `Reading` (Verify, eject when read), `Save as` (FLAC, MP3) and `Other people's rips` (compare, repair), followed by change drive and save folder, open reports folder and open log folder.
- [x] **UI-491**: The setup view shall show each drive as a row with its letter and model at the start and `Disc loaded` or `No disc` at the end.
- [x] **UI-492**: The naming question window shall show each match as a row with the album's title over its artist and year, and among search results its track count.
- [x] **UI-493**: While the naming question window shows matches, it shall offer `None of these`, which clears the picked match.
- [x] **UI-494**: The problem details view shall show the disc's name, where the problem has one, with the time beneath the reason.
- [x] **UI-495**: While the disc's area asks to confirm starting over or stopping the check, it shall show the button that goes ahead outlined in the problem colour.
- [x] **UI-496**: The window's own pop-up shall show `CD Ripper` and what its notification is about: `Finished`, `Needs a name`, `Problem` or `Not finished`.

## The disc map window

- [x] **UI-497**: While the disc map window is at least 860 units wide, it shall show what UI-471, UI-472, UI-473, UI-172 and UI-475 give in a panel 440 units wide to the right of the map, and otherwise in a panel under the map.

## The list cards

- [x] **UI-500**: A Needs a name card of audio tracks shall show a chevron that asks for its disc details and, while they are given, closes them; a card of files shall show none.
- [x] **UI-501**: While a Needs a name card's disc details are given, the card shall show them in the groups `Disc IDs`, `On the disc itself`, `Track lengths` and `Where it looked`, with `Copy` on each value that can be copied, `Look again`, `Open MusicBrainz search` and `Copy all details`.
- [x] **UI-502**: While the disc details say MusicBrainz is being asked again, the card shall disable `Look again` and word it `Looking…`.
- [x] **UI-503**: A Finishing card shall show `N of M saved` beside its bar, M being the disc's count of items.

## Speedometer and activity graph

- [x] **UI-560**: The dashboard shall show the speedometer of UI-212 and the graph of the read speed history each in a card of its own, the graph's card taking the whole width of the dashboard.
- [x] **UI-561**: The read speed chart shall state its speed at the top, half way up and zero, in bytes a second on the left and as a multiple of playback on the right, name its line, its dashed line with that line's speed, and its shading, and mark the time under the graph from `5 min ago` to `now` by whole minutes.
- [x] **UI-562**: While the app runs, the window shall take once a second, for the app's own process alone, its share of the whole processor, its share of the graphics card as that of its busiest kind of engine, what it has downloaded and what it has written into the music folder, and keep the last five minutes of them.
- [x] **UI-563**: Downloads shall be counted as the bytes of the bodies the app receives, and music folder writes as the bytes of the files the app copies there, each given as a rate over the time between two takings.
- [x] **UI-564**: Below the read speed, the activity graph shall show a line each for network, music folder writes, CPU and GPU on the same time axis, each on a scale of its own with its name, what it counts, its latest value and the values at the top and zero of its scale, and no GPU line where the graphics card's use cannot be measured.
- [x] **UI-565**: The dashboard of the last disc shall show the read speed alone, without the lines of UI-564.
- [x] **UI-621**: While a disc is being read or the app is running, the dashboard shall draw the right edge of the read speed chart 3 seconds behind the present and that of the lines of UI-564 1.5 seconds behind it, ending each line and its shading at either edge at the place between two entries that the edge stands at, so that they grow and leave evenly. The charts of the last disc's dashboard have no lag.

## Track statuses while a disc is read

- [x] **UI-570**: While the disc is being read in stages and a track still being checked has more of it to be read, the window shall show its status as `will read again`, or as `matched 1 rip, will read again` where it matches one rip.
- [x] **UI-571**: While a track still being checked is being read, the window shall show its status as `reading again`, with how far the second read of it has got in the second read.
- [x] **UI-572**: While the disc is being read in stages, the window shall show the status of a track still being checked as `trying a repair` while a repair is tried; else as `finishing up` at the finish and once stopping here has been confirmed; else as `read twice` where its second read is done and left no spot.
- [x] **UI-573**: In the first read, the window shall show the status of a track still being checked that has no verdict as `comparing` where the disc was found in the other rips and the track has no region that could not be read, and as `not checked yet` where there is no lookup outcome.
- [x] **UI-574**: While the disc a track still being checked belongs to is not being read in stages, the window shall show its status as `saved, not fully checked`.
- [x] **UI-575**: While a track has a status of UI-570 to UI-574 or UI-577, or its disc is being read in stages and it has a verdict or was rebuilt, the window shall say on hovering its status or mark how it compares with other rips, with the number compared with where a track that differs records it, and why it has that status.
- [x] **UI-576**: While the disc being read in stages has a lookup outcome, the window shall show in place of the line of UI-187 `N of M read`, followed by ` · K matched`, ` · L to read again` and, while a repair is tried or at the finish, ` · trying a repair` or ` · finishing up`, leaving out each part whose count is zero, and led by the words of UI-187 and ` · ` where the disc was not found.
- [x] **UI-577**: While the disc is being read in stages, the window shall show the status of a placed track that is no longer being checked, and is neither flagged nor rebuilt, as `matched` in the good colour where its verdict is matches, and as `not matched` where it is differs.

## Trying a repair again

- [x] **UI-592**: While Session offers trying a repair again for a finished disc, its open Finished card and the last disc shall show a `Try repair again` button, disabled while any try is under way.
- [x] **UI-593**: While a try is under way for a finished disc, the window shall write under the button `Reading back files… N%`, `Checking repair data… N%` or `Searching unsure spots… N%` for the step Session provides.
- [x] **UI-594**: When a try has ended, the window shall write under the button in its place, until the next try, one of: `Repaired.`; `Nothing to repair.`; `Couldn't repair. Attempts on track N.` (or `tracks N, M`) where it was too damaged and has attempts; `Couldn't repair: too damaged.` where it was too damaged and has none; `No repair data for this disc.`; `The database didn't answer. Try later.`; `Can't try: no FLAC files.`; `Can't try: track N's FLAC can't be read.`; `Can't try: track N wasn't read.`; `Can't try yet: files still saving.`; otherwise `Couldn't try. See the log.`
- [x] **UI-622**: While the line under the button shows, the window shall give its full detail on hover: while a try is under way, `Repairing on the graphics card: ` (`on the processor` where the settings do not allow the card) and the step written out (`reading back the saved files`, `checking against N rips' repair data`, `searching the unsure spots`); and when it has ended, the full result: `Repaired on the graphics card. The disc now matches N rips.` (`on the processor` where the card did not do the arithmetic); `Nothing to repair: the audio already matches.`; `Not proven: the damage is spread over the whole disc. 0 of C parts could be mended. Reading it again may help.` where no column was solved; `Not proven: M of C parts mended, L left.` followed by ` Attempts to listen to on track N.` (or `tracks N, M`) where it has attempts and ` Reading it again may help.` where it has none; `Not proven: too damaged for the repair data there is.` where no columns were counted; and for a try that could not be made, its reason in a full sentence; with C, M and L written with thousands separated by commas.

## Editing songs

- [x] **UI-660**: While a finished disc's songs can be edited, the Window shall offer `Edit songs` beside `Wrong album?` on its Finished card and on the last disc.
- [x] **UI-661**: When `Edit songs` is chosen, the Window shall list the disc's songs in track order, each with its number and a box for title, artist and genre holding what the song has, the artist being the album artist where the song has none of its own, without any damage label in the title.
- [x] **UI-662**: The genre box shall offer the genres in the list's other boxes and shall take any other text.
- [x] **UI-663**: When `Save` is chosen, the Window shall give Session every song at once and close the list; `Cancel` shall close it, change nothing and drop what was typed.
- [x] **UI-680**: When focus moves into a box of the song list other than by a mouse press, the Window shall select all the text in the box.
- [x] **UI-681**: When the song list is closed other than by `Save` or `Cancel`, the Window shall keep what was typed and put it back, saying so, when the list of that disc is next opened in the same run of the app, leaving out a box whose song has changed since.
- [x] **UI-682**: If saving the songs fails, then the Window shall keep what was typed as under UI-681.

## Jump and skip

- [x] **UI-638**: While Session offers jumping and skipping, the Right now card shall show `Jump 5 seconds` and `Skip this song`.
- [x] **UI-639**: While Session provides a jump or a skip as waiting, the Right now card shall show `Will jump when the drive answers` or `Will skip when the drive answers`; `Jump 5 seconds` shall stay usable while a jump waits, and both buttons shall be disabled while a skip waits.
- [x] **UI-640**: While Session provides a track as skipped, the window shall show `skipped` in its row, beside whatever else its status says.
