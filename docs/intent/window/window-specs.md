# Window — Specs

Design: `window-design.md`

## General

- [x] **UI-001**: The window shall make no decisions of its own: everything it shows shall come from Session, and every action it offers shall be a request to Session.
- [x] **UI-002**: The window's view models shall be drivable by tests without a screen.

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
- [x] **UI-089**: While Session provides a read speed, the main view shall show under the disc being read a read speed line beginning `Reading at Nx`, N being the measured speed rounded to a whole number.
- [x] **UI-090**: While the read speed has a known maximum for the loaded disc, the read speed line shall continue with ` · this disc up to Mx`.
- [x] **UI-091**: While the read speed has a reason, the read speed line shall end with ` — ` followed by `re-reading a damaged spot`, `slowed down after a read problem on this disc`, `the drive has limited its speed for this disc` or `the drive is choosing this speed` according to the reason.
- [x] **UI-109**: While the read speed has a known best read speed for the drive, the read speed line shall continue, after any part for the loaded disc, with ` · drive up to Bx`.
- [x] **UI-110**: While Session provides a read speed, the main view shall show the read speed line again as the first line of the activity strip, above the activity entries.
- [x] **UI-111**: While Session provides a disc ring, the main view shall draw it as a ring of arcs, one per segment, clockwise from the top in order, each arc's sweep its weight's share of the ring less a gap of 1.5 degrees or half the share, whichever is smaller, with no gap for a ring of one segment.
- [x] **UI-112**: The main view shall fill each arc of the disc ring from its start through its filled share, in the colour for reading going well, over a track of the neutral colour.
- [x] **UI-113**: The main view shall draw each mark of a ring segment whose item is not unreadable over the arc at its position, yellow for a recovered region and orange for one to check, no narrower than 3 degrees and never beyond its arc.
- [x] **UI-114**: The main view shall draw the whole arc of an unreadable item in the problem colour, with no marks on it.
- [x] **UI-115**: The main view shall show the disc's overall progress in the middle of the disc ring as `N%`.
- [x] **UI-116**: The main view shall show beside the disc ring `K of N tracks`, or `K of N files` for a disc with no audio tracks, K being the items placed.
- [x] **UI-117**: While Session provides no disc ring, the main view shall show no ring and no count.
- [x] **UI-118**: While the main view is at least 1,100 pixels wide and Session provides disc figures, the main view shall show the track list in a left column of 40% of the width and a dashboard in the remaining width; otherwise it shall show no dashboard and the track list at full width.
- [x] **UI-119**: The dashboard shall show the disc ring again as a disc map at least 160 pixels across, with the overall percentage and the count inside it.
- [x] **UI-120**: The dashboard shall chart the read speed history as a line over the last five minutes, with a dashed line at the maximum for the loaded disc where known, shading the stretches whose reason was re-reading a damaged spot, and shall state the latest speed as `now Nx`.
- [x] **UI-121**: The dashboard shall show the time spent on the disc as `h:mm:ss` and, where Session provides an estimate, `about N min left`, N rounded up to a whole minute.
- [x] **UI-122**: The dashboard shall show the number of trouble spots, being recovered plus flagged regions, with `R recovered, F to check`.
- [x] **UI-123**: The dashboard shall show the number of extra reads with `N min spent re-reading`, N rounded to a whole minute, or `under a minute spent re-reading`.
- [x] **UI-124**: While Session provides a read speed and a position being read, the dashboard shall show an estimate of the disc's spin as `~N rpm`, N rounded to the nearest 10, labelled as an estimate worked out from the speed: the speed times 1.3 metres per second, divided by the circumference at the position's radius, the radius being the square root of 25 mm squared plus the position in sectors times 0.00883 square millimetres.
- [x] **UI-125**: While Session provides no read speed or no position being read, the dashboard shall show no spin estimate.
- [x] **UI-126**: The dashboard shall show, for each output format chosen for the disc, the size of its saved files, and the numbers of tracks saved, converting and waiting.
- [x] **UI-127**: The dashboard shall show the run totals as `This run: N discs, D`, D being the time since the app started in hours and minutes.
- [x] **UI-128**: While an item has more than one flagged region, the track list shall show `N spots to check` on its row in place of the list of regions, and shall show the list of regions under the row while the row is selected.
- [x] **UI-129**: The main view shall describe a disagreement region built by vote as `pieced together from N reads` in place of `reads disagreed`, N being the number of reads voted on.
- [x] **UI-092**: While the measured read speed is under 0.5x, the main view shall write it as `under 1x` in the read speed line.
- [x] **UI-093**: While Session provides no read speed, the main view shall show no read speed line.
- [x] **UI-099**: The main view shall show at its bottom the entries of Session's activity list, newest first, each as its time of day in hours, minutes and seconds followed by its wording.
- [x] **UI-100**: The main view shall word a pass starting as `Track N: reading` for the first pass and `Track N: checking it against the first read` for the second.
- [x] **UI-101**: The main view shall word the passes differing as `Track N: the two reads didn't match at M:SS — reading that spot again`.
- [x] **UI-102**: The main view shall word a settled spot as `Track N: the spot at M:SS now matches (took K extra reads)`, with `1 extra read` when K is 1.
- [x] **UI-103**: The main view shall word a recorded disagreement as `Track N: couldn't get two matching reads at M:SS — marked for you to check`.
- [x] **UI-104**: The main view shall word an unreadable spot being retried as `Track N: couldn't read the spot at M:SS — trying again`, and a recorded unreadable or unchecked region as `Track N: couldn't read the spot at M:SS — skipped, marked for you to check`.
- [x] **UI-105**: The main view shall word the lowered speed as `Slowed the drive down after a read problem`.
- [x] **UI-106**: The main view shall word a track read as `Track N: read, converting to MP3 and FLAC`, naming only the disc's output formats, and a track saved as `Track N: saved`.
- [x] **UI-107**: The main view shall word the drive dropping away as `The CD drive stopped responding — waiting for it` and its return as `The CD drive is back — carrying on`.
- [x] **UI-108**: The main view shall write a position as whole minutes and two-digit seconds from the start of the track, at 75 sectors a second, rounded down.
- [x] **UI-024**: The main view shall show each flagged track with the kind and time position of each of its flagged regions.
- [x] **UI-025**: The main view shall show a placed track of a disc whose Verify mode was off with a mark different from both a checked track's and a flagged track's.
- [x] **UI-031**: The main view shall show a placed copied file as placed and checked, whatever the Verify setting.
- [x] **UI-076**: While Session offers Rip again, Try those again or Try again for the disc in the drive, the main view shall offer that action.
- [x] **UI-077**: The main view shall offer Forget this disc on each entry of the Unfinished list.
- [x] **UI-078**: The main view shall offer Wrong album? and Make report on each entry of the Finished list.
- [x] **UI-079**: While the person has typed filter text for the Finished list, the main view shall show only the entries whose artist or album matches that text, case-insensitively.
- [x] **UI-026**: The main view shall show the Finishing, Needs a name, Problems, Unfinished and Finished lists each as a count that opens the list in place.
- [x] **UI-027**: While the Needs a name count or the Problems count is greater than zero, the main view shall emphasise that count.
- [x] **UI-028**: The main view shall offer settings for changing the drive and save folder, Verify, the output formats, eject-when-read, opening the reports folder, and opening the log folder.
- [x] **UI-029**: While a disc is being read, the main view shall disable changing the drive and save folder and show the reason.
- [x] **UI-032**: While a disc is being read, the main view shall show beside the Verify setting that a change takes effect from the next disc.
- [x] **UI-094**: The main view shall offer the output formats as two checkboxes labelled `MP3` and `FLAC`.
- [x] **UI-095**: While only one output format is chosen, the main view shall not let that format's checkbox be cleared.
- [x] **UI-096**: While a disc is being read, the main view shall show beside the output format checkboxes that a change takes effect from the next disc.
- [x] **UI-097**: While Session offers Start over for the disc in the drive, the main view shall show a `Start over` button for it.
- [x] **UI-098**: When `Start over` is clicked, the main view shall ask `Start this disc over? Everything read so far will be read again.` with the choices `Start over` and `Cancel`, and shall tell Session to start the disc over only when `Start over` is chosen.

## Naming question

- [x] **UI-040**: The naming question shall state on its first line which disc it is for: "The disc that just came out" when opened by a disc's reading completing, and otherwise the time that disc was inserted.
- [x] **UI-041**: The naming question shall show the track count or file count, and the total length, of the part of the disc it is asking about, and shall say whether it is asking about the disc's audio tracks or its files when the disc has both.
- [x] **UI-054**: When a naming question is opened for a part that has suggested text from incomplete on-disc text, or text the person typed before the question was last closed, the naming question shall start with that text in its Album and Artist boxes, the typed text taking precedence.
- [x] **UI-042**: When the naming question was opened because a lookup got no answer, it shall add that the disc could not be looked up and that the name may be typed now or left for a later retry.
- [x] **UI-043**: The naming question shall list the candidates supplied by Naming and let the person choose one and confirm it.
- [x] **UI-044**: When the person runs a search from the naming question, it shall show the results in place of the candidates, each with artist, album, year and track count.
- [x] **UI-045**: While the naming question's Album box contains text other than whitespace, it shall show Use this name anyway.
- [x] **UI-046**: The naming question shall offer a speak button beside the Album box and beside the Artist box.
- [x] **UI-047**: While speech is listening for a box of the naming question, that box's speak button shall show a listening state and stop the listening when clicked.
- [x] **UI-048**: While speech is unavailable, the naming question's speak buttons shall be disabled and show the reason on hover.
- [x] **UI-049**: When speech returns text for a box of the naming question, that text shall replace the box's contents and be selected for editing, and no search or naming action shall be triggered.
- [x] **UI-050**: If speech returns `NothingHeard` for a box of the naming question, then "Didn't catch that" shall be shown beside that box's speak button.
- [x] **UI-051**: If speech returns `Failed` for a box of the naming question, then the failure reason shall be shown beside that box's speak button.
- [x] **UI-087**: If a pick made in the naming question did not succeed, then the naming question shall stay open and show `Couldn't get that album's details. Check the internet connection and pick it again.` until the person next confirms a pick, searches, chooses Use this name anyway or closes it.
- [x] **UI-088**: While a pick made in the naming question is being fetched, the naming question shall disable confirming a pick, searching and Use this name anyway, and shall keep Later available.
- [x] **UI-052**: When the naming question is opened by a disc's reading completing, it shall appear in front of other windows without taking keyboard focus from another application.
- [x] **UI-053**: The naming question shall offer Later, which closes it.

## Problem details

- [x] **UI-060**: The problem details view shall show the problem's reason and time and offer Open report and Copy report.
- [x] **UI-061**: When Copy report is chosen, the window shall place the full text of the problem report, obtained from Session, on the clipboard.
- [x] **UI-081**: While a problem has no report path, the problem details view shall disable Open report and Copy report.

## Notifications and sounds

- [x] **UI-070**: The window shall raise one Windows notification each time Session asks for one, and none of its own accord.
- [x] **UI-071**: When the person clicks a notification, the window shall come forward showing the view relevant to that notification.
- [x] **UI-073**: When the person clicks a needs-a-name notification, the window shall show that disc's naming question.
- [x] **UI-074**: When the person clicks a problem notification, the window shall show that problem's details.
- [x] **UI-075**: When the person clicks a notification that is neither a needs-a-name nor a problem notification, the window shall show the main view.
- [x] **UI-082**: The window shall raise each notification as a Windows app notification that Windows keeps in its notification centre.
- [x] **UI-083**: If Windows does not accept a notification because the app could not register for notifications or because sending it failed, then the window shall show that notification's text in a pop-up of its own that acts as that notification when clicked.
- [x] **UI-084**: While notifications for the app are switched off in Windows settings, the window shall not show a pop-up of its own in place of a notification.
- [ ] **UI-085**: When the person clicks a notification after the app has closed, the app shall start.
- [x] **UI-086**: When the app closes, the window shall leave notifications already raised in the notification centre.
- [x] **UI-072**: The window shall play a done, needs-a-name or problem sound once each time Session asks for it, and none of its own accord, whether or not the window is visible.
