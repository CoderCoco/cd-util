# Session — Specs

Design: `session-design.md`

## Setup

- [x] **SES-001**: Until the optical drive setting and the save folder setting have both been found valid, at app start or when Start is pressed in setup, Session shall be in setup and shall not read any disc in the drive.
- [x] **SES-002**: When the app runs for the first time, Session shall show setup.
- [x] **SES-003**: When the app starts and the remembered optical drive is not attached or the remembered save folder is not reachable, Session shall show setup.
- [x] **SES-004**: When the person asks for setup from the main window, Session shall show setup.
- [x] **SES-005**: When checking the optical drive setting at app start or when Start is pressed, Session shall treat it as valid only when that drive is in the current drive list.
- [x] **SES-006**: When checking the save folder setting at app start or when Start is pressed, Session shall treat it as valid only when the folder exists or can be created, a test file can be written to and deleted from it, and it is not on the selected optical drive.
- [x] **SES-007**: While in setup with exactly one optical drive attached, Session shall preselect that drive and still require the person to confirm with Start.
- [x] **SES-008**: While in setup with a save folder chosen, Session shall show that folder's free space and the estimated number of discs remaining.
- [x] **SES-009**: While setup is showing, Session shall let encoding, placing, renames and lookups left from earlier discs continue for every disc whose own save folder is reachable.
- [x] **SES-010**: Session shall allow the optical drive and the save folder to be changed only while no disc is being read.
- [x] **SES-011**: When the save folder setting is changed, Session shall use the new folder for discs started afterwards and leave discs already started with the save folder they were started with.
- [x] **SES-012**: Session shall remember the optical drive, the save folder, the Verify setting and the eject-when-read setting between runs, with Verify and eject-when-read defaulting to on.
- [x] **SES-013**: When the optical drive or the save folder that was valid stops being attached or reachable while the app is running, Session shall not show setup and shall show the matching waiting reason or save-drive message instead.
- [x] **SES-014**: While setup is showing at the person's request, Session shall not start a disc that arrives, shall continue reading a disc already being read, and shall offer Cancel, which closes setup leaving every setting as it was.
- [x] **SES-015**: When setup that was shown at the person's request is closed with Start or Cancel, Session shall treat a disc that is in the selected drive and not being read as arriving media.
- [x] **SES-016**: When the Verify setting is changed, Session shall apply the new value to discs started afterwards and not to a disc already started.
- [x] **SES-126**: When starting a disc, Session shall store the Verify setting in effect as that disc's Verify mode.
- [x] **SES-245**: Session shall remember between runs the limit on the drive's read retries named in the settings file, with none by default.
- [x] **SES-142**: Session shall remember between runs which of MP3 and FLAC are chosen as output formats, with both chosen by default.
- [x] **SES-143**: If a change to the output formats would leave neither MP3 nor FLAC chosen, then Session shall refuse the change and leave the setting as it was.
- [x] **SES-144**: When starting a disc, Session shall store the output formats in effect as that disc's output formats.
- [x] **SES-145**: When the output formats setting is changed, Session shall apply the new value to discs started afterwards and not to a disc already started.
- [x] **SES-146**: When a disc is ripped again in full, Session shall store the output formats in effect at that moment as that disc's output formats.
- [x] **SES-147**: When asking Library for room or for the estimate of discs remaining, Session shall give it the output formats that apply: the disc's own for a started disc, the setting's otherwise.

## One disc at a time

- [x] **SES-020**: Session shall have at most one disc being read at any time.
- [x] **SES-021**: While a disc is being read, Session shall let discs whose reading is complete continue to be encoded and placed.

## When media arrives

- [x] **SES-030**: When media arrives in the selected drive, a handler claims it, and no record exists for its disc identity, Session shall check that there is room for the disc and, if there is, have its record created and start the handlers that claim it.
- [x] **SES-031**: When media arrives whose record is in state `reading`, Session shall resume processing it, clear any problem reason and set-aside mark on it, and remove it from the Problems list.
- [x] **SES-032**: When media arrives whose record is in state `read`, Session shall show "Already read, finishing files", read nothing from it, and open the tray if eject-when-read is on.
- [x] **SES-033**: When media arrives whose record is `finished` and has no flagged track, unreadable item or failed item, Session shall show "Already ripped on <date>" with a Rip again action and shall not open the tray.
- [x] **SES-034**: When media arrives whose record is `finished` and has at least one flagged track or unreadable item, Session shall show "Already ripped on <date> — N need checking", where N counts flagged tracks and unreadable items, with Try those again and Rip again actions, and shall not open the tray.
- [x] **SES-212**: While a track has a flagged region and its verdict is matches, Session shall treat it as repaired: it shall leave the track out of every count of items needing checking, and shall treat it as not flagged in deciding what SES-033, SES-034, SES-060 and SES-061 show and which actions a disc is offered.
- [x] **SES-213**: When asked to take a repaired track as sounding fine, Session shall have that recorded in the disc record, whether or not the disc is in the drive.
- [x] **SES-214**: Session shall provide for each track whether the person has said it sounds fine.
- [x] **SES-043**: When media arrives whose record is `finished` and has at least one failed item, Session shall add "N could not be saved" to the message shown for it and offer the Try again action.
- [x] **SES-035**: When media arrives whose record is `read` or `finished` with a part's naming status `awaiting-answer`, Session shall have the lookup retried, show "Looking this disc up" for up to 10 seconds while it runs, and then choose what to show.
- [x] **SES-044**: If the lookup retried for arriving media has given no answer after 10 seconds, then Session shall leave that part's naming status `awaiting-answer` and open the naming question for it in the form used when a lookup got no answer.
- [x] **SES-036**: When media arrives whose record is `read` or `finished` with a part's naming status `needs-name`, Session shall open the naming question for that part in addition to the message and actions the record's state otherwise calls for.
- [x] **SES-037**: When media arrives that is listed as a problem and has no record, Session shall have the disc described again and, if a handler now claims it, treat it as a disc never seen and remove its problem entry.
- [x] **SES-038**: If media arrives whose record was written by a newer version of the app, then Session shall list it as a problem disc and not process it.
- [x] **SES-039**: If media arrives that no handler claims or that has no disc identity, then Session shall list it as a problem disc and create no record for it.
- [x] **SES-040**: When setup completes or the app starts with a disc already in the selected drive, Session shall treat that disc as arriving media.
- [x] **SES-041**: If there is not room on the save folder's volume for an arriving disc, then Session shall not start it, create no record for it, show "Not enough space on <drive>", naming the drive by its letter (as `I:`), with the space needed and the space free, play the problem sound once, and leave the disc in the tray.
- [x] **SES-042**: When free space changes or the save folder setting is changed while a disc is held for lack of space, Session shall check again whether there is room for it.
- [x] **SES-148**: When the output formats setting is changed while a disc is held for lack of space, Session shall check again whether there is room for it.
- [x] **SES-045**: When a check made for a disc held for lack of space finds room, Session shall start that disc without any action by the person.
- [x] **SES-046**: When a check made for a disc held for lack of space still finds too little room, Session shall update the figures in the message and play no sound.

## Rip again and Try those again

- [x] **SES-050**: Session shall offer Rip again and Try those again for a disc only while that disc is in the selected drive and no other disc is being read.
- [x] **SES-051**: When Rip again is chosen, Session shall check that there is room for the disc and then have every track or file of it read afresh.
- [x] **SES-052**: When Rip again is chosen, Session shall keep each existing library file of the disc in place until the newly read version of that same track or file has been placed.
- [x] **SES-053**: When Try those again is chosen, Session shall have only the disc's flagged tracks and unreadable items read again.
- [x] **SES-055**: When Rip again or Try those again is chosen, Session shall keep the disc's existing names and folders and shall not have the disc looked up again.
- [x] **SES-056**: While a disc is being read again, Session shall keep its record in state `finished` and count it as the one disc being read.
- [x] **SES-057**: When reading again completes for a disc, Session shall play the sound, show the notification and treat the tray as it does when a named disc's reading completes for the first time.
- [x] **SES-149**: While a disc whose record is in state `reading` is in the selected drive, Session shall offer Start over for it.
- [x] **SES-150**: When Start over is chosen, Session shall check that there is room for the disc with the output formats in effect, and if there is not, shall refuse and leave the disc and its reading as they were.
- [x] **SES-151**: When Start over is chosen and there is room, Session shall have the disc's reading stopped, its working files deleted and its queued encoding and placing cancelled, return every item of it to `pending`, and have every track or file of it read afresh.
- [x] **SES-152**: When Start over is chosen and there is room, Session shall store the Verify setting and the output formats in effect at that moment as the disc's.
- [x] **SES-153**: When Start over is chosen, Session shall keep each existing library file of the disc in place until the newly read version of that same track or file has been placed.
- [x] **SES-154**: When Start over is chosen, Session shall leave the disc's naming as it stands, with its names, folders, any lookup under way and any answer already given, and shall not have the disc looked up again.

## When reading completes

- [x] **SES-060**: When reading completes for a disc that is named and has no flagged or unreadable item, Session shall play the done sound, show a notification naming the artist and album, and open the tray if eject-when-read is on.
- [x] **SES-061**: When reading completes for a disc that is named and has flagged or unreadable items, Session shall play the done sound, show a notification naming the artist and album and stating how many items need checking, and open the tray if eject-when-read is on.
- [x] **SES-062**: When reading completes for a disc that needs a name, Session shall play the needs-a-name sound, show the notification "Needs a name — check the label", and open the tray regardless of the eject-when-read setting.
- [x] **SES-063**: When reading completes for a disc whose lookup got no answer, Session shall play the needs-a-name sound, show the notification "Couldn't look this one up — check the label", open the tray regardless of the eject-when-read setting, and open the naming question for it.
- [x] **SES-064**: If reading completes for a disc every item of which is unreadable, then Session shall list it as a problem disc with the reason that nothing on it could be read, and shall play no done or needs-a-name sound for it.
- [x] **SES-065**: Session shall use three sounds, for done, needs-a-name, and problem, each distinguishable from the other two.
- [x] **SES-066**: If a disc's name lookup is still in progress when its reading completes, then Session shall wait up to 10 seconds for the lookup to finish before choosing the sound, notification and tray behaviour.
- [x] **SES-058**: If a disc's name lookup is still in progress 10 seconds after its reading completed, then Session shall treat the disc as one whose lookup got no answer.
- [x] **SES-059**: Session shall not wait at the end of reading for the year-and-cover lookup of a disc already named from its on-disc text, and shall treat that disc as named.
- [x] **SES-067**: When reading completes for a disc that needs a name, Session shall open the naming question for it in front of other windows.
- [x] **SES-068**: Session shall show at most one naming question at a time.
- [x] **SES-069**: When a naming question is to open while another is open, for whatever reason it is opening, Session shall close the earlier question, keep whatever the person had typed in it for when it is opened again, and leave its disc in the needs-a-name list.
- [x] **SES-070**: When the person chooses Later on a naming question, Session shall close the question and leave the disc in the needs-a-name list.
- [x] **SES-071**: While a naming question is open, Session shall accept and start the next disc inserted.
- [x] **SES-072**: When a retried lookup identifies a disc confidently while that disc's naming question is unanswered, Session shall have the name applied, withdraw the question, and remove the disc from the needs-a-name list.
- [x] **SES-230**: When the person opens the naming question for an audio-track part that is awaiting an answer, Session shall ask Naming to retry that disc's lookup.
- [x] **SES-231**: When a retried lookup finds that the disc of an open question saying no answer was received needs a name, Session shall show the candidates found in that question and stop saying no answer was received.
- [x] **SES-073**: While a disc that is known to need a name is still being read and SES-240 offers it no choices, Session shall show "This disc will need a name when it finishes".
- [x] **SES-240**: While a disc whose audio-track part needs a name and has candidates is being read for the first time, Session shall offer those candidates in the main view, giving those with the same artist, album and year once.
- [x] **SES-241**: When a disc first has candidates to offer under SES-240, Session shall play the needs-a-name sound and show a notification asking which album it is, once per disc per run.
- [x] **SES-242**: When the person picks an offered candidate, Session shall have Naming apply it as their choice for the audio-track part while reading carries on.
- [x] **SES-243**: While the naming question for a disc's audio tracks is open, Session shall offer no candidates for it in the main view.
- [x] **SES-244**: When a pick from the main view succeeds while the naming question for that disc is open, Session shall close the question.
- [x] **SES-074**: If the tray does not open when Session asks, then Session shall ask once more after 2 seconds, and if it still does not open, show "Open the tray and take the disc out" in the notification and the main view, and continue.
- [x] **SES-359**: When Session asks a tray to open, it shall log that it asked, whether the tray opened, and how long the drive took to answer.
- [x] **SES-075**: While eject-when-read is off and a disc whose reading is complete remains in the drive, Session shall show it as "Read — can be removed".
- [x] **SES-076**: When Library reports that a numeric suffix was added to a disc's album folder because the folder name was already taken, Session shall state the folder actually used in that disc's entry in the main view, and in the disc's read notification when the suffix was added before that notification is shown.
- [x] **SES-134**: Session shall keep the folder actually used for a disc whose album folder was given a numeric suffix in the disc record, and shall state it in that disc's entry in the main view after the app restarts.
- [x] **SES-077**: When choosing what to do as a disc's reading completes or as it arrives, Session shall treat the disc as needing a name if any part's naming status is `needs-name`; otherwise as one whose lookup got no answer if any part's status is `awaiting-answer`; and otherwise as named.
- [x] **SES-078**: Session shall ask a separate naming question for each part of a disc that needs one, the audio-track part first and the audio-file part after the first is answered or put off with Later.
- [x] **SES-079**: When naming a disc in a notification or message, Session shall use the artist and album of its audio-track part, or of its audio-file part when it has no audio-track part or that part has no name, followed by ` – Disc N of M` where that name has a disc count M greater than 1, or by ` – Disc N` where it has a disc number and no disc count.
- [x] **SES-083**: When reading completes for a disc whose file listing was capped, Session shall state in its notification and in its entry in the main view how many items on the disc were not examined.
- [x] **SES-128**: Session shall write dates in its messages in the system short date format.
- [x] **SES-129**: If Naming reports that a pick did not succeed, then Session shall keep the naming question open with its candidates, search results and typed text unchanged and shall report to the window that the pick did not succeed.
- [x] **SES-130**: When the person chooses Later while a pick is being fetched, Session shall close the naming question and shall let that pick be applied if it succeeds.
- [x] **SES-131**: When a pick is reported as not succeeded or not applied after the naming question it was made from has been closed, Session shall not report it to the window and shall not change any naming question then open.
- [x] **SES-133**: When a pick is reported as not succeeded after the naming question it was made from has been closed, and no later answer has been given for that part, Session shall show a needs-a-name notification for the disc reading `Couldn't get the album details for this disc. It still needs a name.`
- [x] **SES-139**: When Session shows the notification of SES-133, Session shall play the needs-a-name sound.
- [x] **SES-137**: If the disc has been given a name by any route, an automatic lookup included, by the time a pick of SES-133 is reported as not succeeded, then Session shall show no notification for that pick.
- [x] **SES-138**: While a disc already shown the notification of SES-133 still needs a name, Session shall not show that notification for it again.

## When a disc completes

- [x] **SES-080**: When a disc completes with every item placed, Session shall mark it finished in the main view and play no sound.
- [x] **SES-081**: If a disc completes with at least one item failed, then Session shall list it as a problem disc with a reason naming the album and the number of failed items, and its problem entry shall offer a Try again action.
- [x] **SES-082**: When Try again is chosen for a disc with failed items, Session shall have encoding and placement run again from the kept working files without requiring the disc.
- [x] **SES-084**: When Try again leaves a disc with no failed item, Session shall clear its problem reason and remove it from the Problems list.

## Problem discs

- [x] **SES-090**: When a disc is to be listed as a problem, for whatever cause, Session shall do each of these exactly once for that listing: obtain a problem report from Diagnostics, record the reason and report path, play the problem sound, show a notification with the one-line reason, open the tray if the disc is in the drive, and add the disc to the Problems list.
- [x] **SES-091**: When the presence guard gives up on a disc, Session shall list it as a problem and keep its record in state `reading` with everything read so far.
- [x] **SES-092**: When Disc handlers reports a disc as a problem because a handler stopped with an error it could not continue past, Session shall list that disc as a problem.
- [x] **SES-093**: When a disc that has a disc identity and is already in the Problems list is listed as a problem again, Session shall replace its existing problem entry with the new one instead of adding a second.

## Lists

- [x] **SES-100**: Session shall provide a Now view of the disc being read with each track's or file's state and progress and the current waiting reason, if any.
- [x] **SES-140**: While an audio track is being read, Session shall provide in the Now view the read speed, maximum and reason last reported by the rip pipeline for that disc, the maximum as SES-286 gives it.
- [x] **SES-286**: Where the rip pipeline has reported a maximum read speed for a disc, Session shall give as that maximum, in the Now view and the speed history, the greater of it and the highest speed measured on the disc in this run of the app, counting no measurement above the drive's best read speed where that is known.
- [x] **SES-141**: While reading is paused for a waiting reason, or no audio track is being read, Session shall provide no read speed in the Now view.
- [x] **SES-155**: Session shall provide an activity list holding the three most recent activity entries, newest first, each with the time it happened.
- [x] **SES-156**: When the rip pipeline reports an activity, Session shall add it to the activity list, except a re-read starting, a retry marked as a further retry, a chunk starting to be read one sector at a time, and attempts starting at sectors stored as silence.
- [x] **SES-157**: When an audio track is queued for encoding, Session shall add to the activity list an entry that the track was read and is being converted, with the disc's output formats.
- [x] **SES-158**: When an audio track is placed, Session shall add to the activity list an entry that the track was saved.
- [x] **SES-159**: When reading pauses because the drive is disconnected or not responding, Session shall add to the activity list an entry that the drive stopped responding, and when that reading resumes, an entry that the drive is back.
- [x] **SES-160**: When the app starts, Session shall provide an empty activity list.
- [x] **SES-161**: While a disc is shown in the Now view, Session shall provide a disc ring holding one segment for each item of the disc, in the order the items are listed, each with a weight in bytes: an audio track's length in sectors times 2,352, or a copied file's size.
- [x] **SES-162**: Session shall give each ring segment a filled share, an item being read taking the share for being read whatever its recorded state: 1 for an item that is placed or unreadable, and for an audio track that is read; 0.9 for a copied file that is read, and for an item that is failed; for an audio track in its first read, the share of that pass completed; for a copied file being read, 0.9 times the share completed; and 0 otherwise. A track read again on request shall take 0.45 times the share of its first pass, or 0.45 plus 0.45 times that of its second, with Verify on, and 0.9 times the share completed otherwise.
- [x] **SES-234**: While the disc being read is past its first read, Session shall provide for each segment of a track still being checked how far it has got with being read again, with a filled share of 1: in the second read, the share of its second pass completed; in the rounds, as SES-235; and 1 at the finish.
- [x] **SES-235**: In the rounds, Session shall give as how far a track being checked has got the number of rounds completed as a share of 8, never less than it gave before.
- [x] **SES-236**: While a repair is being tried, Session shall provide as the current step that a repair is being worked out, with the time it began.
- [x] **SES-237**: While the disc is in its rounds, Session shall say with the current step that a spot the drive cannot get through is left to be tried again later.
- [x] **SES-163**: Session shall give each ring segment the item's spots as marks, each with its start and length as shares of the item's length and its kind, and shall say whether the item is unreadable.
- [x] **SES-164**: Session shall provide with the disc ring the disc's overall progress as the weighted mean of the segments' filled shares, as a whole percentage rounded down.
- [x] **SES-165**: Session shall provide with the disc ring how many of the disc's items are placed and how many items it has.
- [x] **SES-166**: While a disc is shown in the Now view, Session shall provide disc figures holding the time spent reading the disc since its reading last started in this run of the app, not counting time when reading is stopped: waiting for the drive, for the disc, for room on the local disk, or for encoding to catch up.
- [x] **SES-167**: While the disc is being read, Session shall provide in the disc figures the time left for the current stage from the average time its reads have taken so far, marked as at most in the rounds, however long it is, and shall provide none until 15 seconds of the stage have been measured.
- [x] **SES-168**: Session shall provide in the disc figures the number of the disc's recovered regions and the number of its flagged regions, from the disc record.
- [x] **SES-169**: Session shall provide in the disc figures the number of extra reads the rip pipeline has reported for spots of the disc that settled in this run of the app, and the time spent between each report that two passes differed and the report that ended it.
- [x] **SES-170**: Session shall provide in the disc figures, for each output format, the total size in bytes of the disc's audio track files of that format placed in the library, and the numbers of the disc's audio tracks that are placed, being encoded, and read but waiting to be encoded.
- [x] **SES-171**: While a disc is shown in the Now view, Session shall provide a read speed history: one entry for each whole second of the clock in the last five minutes in which a read speed was reported for the disc, with that second, the mean of the speeds reported in it, and whether the reason of any of them was re-reading a damaged spot, together with the maximum for the loaded disc where known.
- [x] **SES-172**: While an audio track is being read, Session shall provide in the disc figures the position being read as a sector counted from the start of the disc.
- [x] **SES-173**: Session shall provide run totals: the number of discs whose reading finished in this run of the app, and the time since the app started.
- [x] **SES-174**: While an audio track is being read and the rip pipeline has reported no read speed for the disc in the last 5 seconds, or none since reading started 5 or more seconds ago, Session shall provide a read speed of zero with the maxima last reported for the disc, giving as its reason re-reading a damaged spot when the latest activity for the track is the passes differing or a re-read starting, and otherwise that the drive is struggling to read a spot.
- [x] **SES-175**: While SES-174 applies, Session shall include in the read speed history an entry of zero speed for every 2 seconds since the last reported speed, or since reading started, each marked re-reading where SES-174 gives that reason.
- [x] **SES-176**: While a disc is shown in the Now view and is being processed, Session shall provide the current step: whether it is waiting for the drive, waiting for the save drive, waiting for room on the local disk, retrying a spot the drive could not read, re-reading a spot whose passes differed, reading a track for the first time or checking a track; the track number; for a retry or re-read the position, the attempt number and the limit; for a first or second read the position reached in the track, once progress has been reported for that pass; and the time of the latest progress or activity report for the disc, or of the wait beginning.
- [x] **SES-177**: While nothing is being processed for the disc in the Now view, Session shall provide no current step.
- [x] **SES-178**: Session shall give as the current step waiting for conversion to catch up while reading is held for encoding, reading a spot one sector at a time while the rip pipeline has reported doing so for a chunk and nothing later for the track, and trying again for audio the first pass stored as silence while the rip pipeline has reported that and nothing later for the track.
- [x] **SES-179**: Session shall provide in the disc figures the number of the disc's spots of each kind.
- [x] **SES-180**: While a recognised audio disc is in the drive, no disc is being read, and an audio track of it is read, placed, flagged or unreadable, Session shall offer reading that track again.
- [x] **SES-181**: When asked to read a track again while that is offered, Session shall have the rip pipeline read that one track again and shall show the disc in the Now view as being read.
- [x] **SES-182**: If asked to read a track again while that is not offered, then Session shall do nothing.
- [x] **SES-341**: When asked to read a track deeply, Session shall have the rip pipeline read that one track again as a deep read where reading it again is offered, it is read or placed, not said to sound fine, has a stalled region, and is either not yet saved or saved as FLAC, and shall otherwise do nothing.
- [x] **SES-183**: When the reading again of one track ends, Session shall neither eject the disc nor announce the disc as read, and shall show for the disc `Track N has been read again.`, or `Track N could not be read; the earlier copy is kept.` where the earlier files were kept.
- [x] **SES-184**: When a disc arrives on which the reading again of one track was interrupted, Session shall have the rip pipeline continue it, whatever the disc's state.
- [x] **SES-185**: While Session is starting a disc over and waiting for the read in progress to end, Session shall give starting over as the current step.
- [x] **SES-186**: While a disc is being processed, Session shall add to the disc's rip figures the time spent, the time spent re-reading, the extra reads, the drive drop-outs and each second's read speed, and shall save them to the disc record at least once a minute and when processing of the disc ends or is interrupted.
- [x] **SES-187**: When a disc is started over or ripped again, Session shall clear the disc's rip figures.
- [x] **SES-188**: Session shall mark each spot of a track in the disc ring as one of five kinds: matched on re-reading (a recovered region outside every hard-to-read region), confirmed by three reads (a hard-to-read region holding no flagged region), voted (a flagged disagreement region), not checked (a flagged region kept unchecked), and silence (a flagged region of silence), a spot of a later kind covering an earlier one where they overlap.
- [x] **SES-215**: While the disc record holds regions so far for a track, none so far included, Session shall take the track's voted, not checked and silence spots, in the disc ring, the disc map, the counts of spots and the number of flagged regions in the disc figures, from them in place of the track's flagged regions, and shall not take them as making the track flagged or needing checking.
- [x] **SES-189**: Session shall provide, for each disc listed as finished, its disc ring built from the disc record, its rip figures where the record has them with the average read speed as the sum of the per-second speeds divided by their count, its saved sizes per format, and for each track the count of spots of each kind and the count of all spots that needed extra checking.
- [x] **SES-190**: Session shall provide, for the disc being processed and for each disc listed as finished, a disc map: the start sector of each track, and an ordered list of runs covering the disc's audio from its first sector to its last, each run a start sector and a status, no two adjacent runs having the same status, the statuses being not read, read once, both reads agreed, not agreed yet, and the five spot kinds of SES-188.
- [x] **SES-191**: While the check has not yet passed over a hard-to-read region, Session shall mark it in the disc ring and the disc map as hard to read and awaiting its check, a kind earlier in the order of SES-188 than every other, and not as confirmed by three reads.
- [x] **SES-192**: Where a disc's Verify mode is off, Session shall give audio that has been read the disc map status read and not verified, in place of read once and both reads agreed.
- [x] **SES-246**: While a track has had some or all of its second read and is not yet known to have passed a check, Session shall give the sectors of it that the second read has been over the disc map status both reads agreed, or not agreed yet where their reads do not agree, and the sectors after them read once, as the reading under way last reported or else as the record holds.
- [x] **SES-193**: Session shall keep in settings whether comparing with other rips is on, on by default, and shall apply a change to discs inserted after it.
- [x] **SES-194**: Session shall provide, for the disc being processed and each finished disc, the outcome of its rip-database lookup and each track's verdict.
- [x] **SES-195**: Session shall provide, for each track it shows, the track's length in sectors, its files in the library, and the save folder they are under, giving no folder while that folder's volume is not attached, and shall not examine the files themselves to do so.
- [x] **SES-101**: Session shall provide a Finishing list of discs whose reading is complete and which are not yet complete, each with its number of items remaining.
- [x] **SES-102**: Session shall provide a Needs a name list of disc parts waiting for the person, each with its track or file count, total length, time inserted, and any partial on-disc text.
- [x] **SES-103**: Session shall provide an Unfinished list of discs in state `reading` that are not in the drive and have not been set aside, each with a Forget this disc action.
- [x] **SES-104**: Session shall provide a Problems list giving each problem's time and reason, with Open report and Copy report actions, that holds the same entries after the app is restarted.
- [x] **SES-105**: Session shall provide a Finished list of every finished disc that has at least one placed item, from this and earlier runs, newest first, searchable by name, marking flagged and not-checked tracks, with Wrong album? and Make report actions.
- [x] **SES-106**: When Forget this disc is chosen, Session shall have that disc's working files deleted, its queued encoding and placing cancelled, and its space reservation released; shall mark its record as set aside with every item in `read` or `reading` returned to `pending` and every `unreadable` or `failed` item left as it is; and shall leave its record, its folder ownership and its files already in the library in place.
- [x] **SES-107**: When Wrong album? is chosen for a named disc, Session shall open the naming question for it without requiring the disc.

- [x] **SES-210**: While a disc with audio tracks is shown in the Now view, Session shall provide in the disc figures the audio total in bytes, being the sum of the lengths in sectors of the disc's audio tracks times 2,352.
- [x] **SES-211**: While a disc with audio tracks is shown in the Now view, Session shall provide in the disc figures the audio read in bytes, being the sum over the disc's audio tracks of each track's length in sectors times 2,352 times its share read: for a track being read, the share of the first pass completed, or 1 during the second pass, whatever its recorded state; otherwise 1 for a track that is read, placed or failed, and 0 for any other.
- [x] **SES-222**: While a repair is being worked out from audio already read, Session shall provide no read speed, and after it none until the next one is reported.
- [x] **SES-223**: While a reading is past its first read, Session shall provide in the disc figures the audio read again in bytes, being that reported with the latest read speed, or zero before one.
- [x] **SES-224**: While every unsettled spot of the disc being read is set aside, Session shall provide no time left for the stage.

## Waiting states

- [x] **SES-110**: While reading is not progressing, Session shall show exactly one waiting reason.
- [x] **SES-111**: When more than one waiting reason applies, Session shall show the first that applies in this order: not enough space on the save drive; CD drive disconnected; CD drive not responding; disc removed; this computer's disk nearly full; waiting for encoding to catch up; waiting for a disc.
- [x] **SES-115**: Session shall use the waiting reason "not enough space on the save drive" only for an arriving disc held because there is not room for it, and never to pause a disc already being read.
- [x] **SES-112**: While a started disc's save folder is not reachable, Session shall continue reading discs and show "Save drive disconnected — files will be written when it returns" as a second message, separate from and in addition to the single state or waiting reason.
- [x] **SES-113**: While Library reports that a started disc's save folder volume lacks room for that disc's files waiting to be placed, Session shall continue reading discs and show "Save drive is full — files will be written when there is room" as a second message, separate from and in addition to the single state or waiting reason.
- [x] **SES-132**: While any disc is unfinished, Session shall ask Library every 10 seconds whether each unfinished disc's save folder is reachable and whether its volume has room for that disc's files waiting to be placed, and shall show or remove the messages of SES-112 and SES-113 according to the answers.
- [x] **SES-135**: While a disc has no file waiting to be placed, Session shall not show the message of SES-113 for it, however little space its save folder volume has.
- [x] **SES-136**: Session shall leave discs that have been set aside out of the check of SES-132.
- [x] **SES-114**: When a save folder becomes unreachable or full while discs are waiting to be placed, Session shall play the problem sound once per save folder for that occurrence, however many discs wait on it.

## Running and closing

- [x] **SES-120**: If the app is started while another instance is running, then Session shall bring the existing instance's window forward and exit the new instance.
- [x] **SES-121**: While any disc is in state `reading` or `read` and able to progress, Session shall ask Windows not to put the computer to sleep.
- [x] **SES-122**: When the person closes the app, Session shall close without asking for confirmation.
- [x] **SES-123**: When the app closes with unfinished work, Session shall show a notification stating the number of discs that will continue next time.
- [x] **SES-124**: When the app starts, Session shall, before accepting any disc, have stale temporary files removed, pending renames and retags completed for every disc whose own save folder is reachable, unplaced items queued, and lookups due for retry scheduled.
- [x] **SES-125**: When the app starts, Session shall leave the pending renames and retags of a disc whose own save folder is not reachable to be completed when that folder becomes reachable, and shall not delay accepting discs for them.
- [x] **SES-127**: Session shall have app start, with the settings in effect, and app stop logged.

## Threading

- [x] **SES-204**: Session shall do its work, and start the work of every component it calls, on a thread other than the window's.
- [x] **SES-196**: Session shall begin the requests the person makes in the order made, without the window's thread waiting for them to be carried out.
- [x] **SES-197**: When what the window shows changes, Session shall hand the window a view including the change within 100 ms.
- [x] **SES-198**: Session shall not hand the window a view sooner than 100 ms after the one before it, except as SES-199 and SES-200 state.
- [x] **SES-199**: When a request the person made has been carried out, Session shall hand the window a view showing its effect before reporting the request done, without waiting out the 100 ms of SES-198.
- [x] **SES-200**: Before asking the window to raise a notification, play a sound, open or close the naming question or come forward, Session shall hand the window a view including every change made before the asking.
- [x] **SES-201**: While the app runs, Session shall hand the window a view at least once a second, whether or not anything has changed.
- [x] **SES-202**: When Windows is ending the person's session, the app shall wait up to 2 seconds for Session to record the app stop.
- [x] **SES-203**: If a request made from a naming question reaches Session after that question has been closed or replaced, then Session shall leave the question now open, and what is typed in it, as they are.

## Stages and repair

- [x] **SES-216**: Session shall remember the repair setting between runs, on by default, and shall store the setting in effect when it starts a disc as that disc's.
- [x] **SES-335**: Session shall remember between runs whether repairs may use the graphics card, on by default, and shall have each repair tried with the setting in effect when the try starts.
- [x] **SES-217**: While a disc is being read, Session shall provide its stage and what is left of it: tracks read of the total in the first read, tracks left in the second read, unsettled spots and the round of 8 in the rounds, and repairing or saving in the finish.
- [x] **SES-218**: Session shall provide the outcome of the last repair try for the disc: not needed, rebuilt, not yet possible, or not available.
- [x] **SES-219**: While a disc's first read has ended and its reading has not, Session shall offer Stop here and keep what I have.
- [x] **SES-220**: When the reading of a disc is ended early, Session shall treat it as reading completing under SES-060 and SES-061.
- [x] **SES-221**: Session shall treat a rebuilt track as not needing checking.

## Asking for a dirty disc to be cleaned

- [x] **SES-225**: When the rip pipeline offers cleaning, Session shall ask for the Problem sound and a notification saying that the disc is struggling and cleaning it may help.
- [x] **SES-226**: While a disc being read has an offer to clean it that is not answered, Session shall provide that cleaning is offered.
- [x] **SES-227**: When the person takes up the offer, Session shall stop the reading, have the rip pipeline set the disc aside, and go on as SES-228.
- [x] **SES-228**: When a disc is set aside to be cleaned, Session shall provide its name, the tracks saved and what was wrong until a disc is put in, ask for the NeedsName sound and a notification asking for the disc to be cleaned and put back, and eject it whether or not ejecting when read is on.
- [x] **SES-229**: When the person turns the offer down, Session shall record the request as answered and go on reading.

## Marking damaged tracks

- [x] **SES-232**: Session shall have a finished disc's tracks marked when the disc completes, when the person says one of its tracks sounds fine and when a name is applied to it, and at start and when a save folder becomes reachable shall have marked only the discs that have a track whose marking is pending.
- [x] **SES-233**: Session shall let the person say that a track with damaged audio sounds fine, as it does for a repaired track.
- [x] **SES-265**: Session shall let the person say that a track sounds fine where it is placed, is not still being checked, and has a flagged region or a verdict of differs.
- [x] **SES-266**: When asked to save a failed audio track again, Session shall have the rip pipeline try that one track again, whether or not the disc is in the drive, and shall do nothing for a track that is not failed.
- [x] **SES-267**: Session shall leave a track the person has said sounds fine, and a failed item, out of every count of items needing checking.
- [x] **SES-268**: While the person has said a track sounds fine, Session shall take every sector of its voted, not checked, silence and rebuilt spots as rated 1 (SES-327).
- [x] **SES-336**: With each audio track that has attempts kept (RIP-254), Session shall provide each attempt's number, the number of words it changes, and for each place it changes the place, its clip as read and its clip as the attempt makes it, and which attempt is chosen.
- [x] **SES-337**: When asked to choose an attempt for a track, or to go back to as read, Session shall have the rip pipeline put it in (RIP-256, RIP-257), where the track is placed, is not still being checked, its disc is not being read, and the attempt is one kept for it or, for going back, an attempt is chosen.
- [x] **SES-269**: When asked to take back that a track sounds fine, Session shall have that recorded in the disc record, whether or not the disc is in the drive, and have the track's files marked again as their audio calls for (SES-232).
- [x] **SES-283**: When told how a stretch of a saved track with flagged regions sounds, or that nothing is to be said of it, Session shall have that recorded in the disc record in place of what was said of any stretch it overlaps, and have the track's files marked again (SES-232).
- [x] **SES-284**: When every flagged region of a track lies within a stretch said to sound fine, Session shall take the track as sounding fine (SES-267, SES-268); when a stretch of it is said not to be fine or is taken back, Session shall no longer do so.

## Rating sections

- [x] **SES-290**: When told a rating from 1 to 5 for a stretch of a placed track of a finished disc that holds part of a flagged region, a rebuilt place or a stretch to confirm (SES-343), or that is the whole of a track that differs from other rips and has neither, Session shall have it recorded in the disc record in place of what was said of its sectors, keeping what was said of the sectors either side where they still hold a spot, stretch to confirm or marked part, whether or not the disc is in the drive, and have the track's files marked again (SES-232).
- [x] **SES-291**: When told to take a stretch's rating back, Session shall have what was said of it removed from the disc record and the track's files marked again (SES-232).
- [x] **SES-292**: When a rating of 1 leaves every flagged region and rebuilt place of a track within a section rated 1, or the whole of a track with neither is rated 1, Session shall take the track as sounding fine (SES-267, SES-268); when a stretch of the track is rated 2 to 5 or its rating is taken back, Session shall no longer do so. While every such section of a track is rated and the worst rating is 2, Session shall leave the track out of every count of items needing checking without taking it as sounding fine.
- [x] **SES-293**: Session shall take a section split into pieces as rated 1 only while every piece of it is rated 1.
- [x] **SES-294**: When told the dividers of a section that may be rated (SES-290), Session shall have the section's start, length and dividers recorded in the disc record, leaving out dividers outside the section, or the split removed where no divider is left.
- [x] **SES-295**: When a section's dividers change and their number does not, Session shall leave each piece its rating; when their number changes, each new piece shall have the rating shared by all the pieces it is made from, and none where they differ.
- [x] **SES-296**: Session shall refuse a rating or a split for a disc that is being read, and for a track that is still being checked or is being read again.
- [x] **SES-297**: When a split section is rated as a whole, Session shall have the split removed.
- [x] **SES-298**: Session shall provide for each track its rated stretches, its splits and what its files are marked with.
- [x] **SES-299**: When a track's recorded regions are replaced by those of a fresh read or cleared for one, its ratings and splits shall be dropped with them.
- [x] **SES-327**: While a sector of a voted, not checked, silence or rebuilt spot lies in a stretch with a rating, Session shall show it in the disc ring and the disc map by that rating in place of the spot's kind: where rated 1, with no mark on the ring and as `sounds fine` on the map; where rated 2 to 5, as that rating. A sector in no rated stretch, or in one said to be not fine without a rating, keeps its spot's kind.
- [x] **SES-328**: While a track with no voted, not checked, silence or rebuilt spot has a rated stretch, Session shall show that stretch in the disc ring and the disc map by its rating, as under SES-327.
- [x] **SES-329**: Session shall provide with each voted, not checked, silence and rebuilt spot its rating: the highest of 2 to 5 on any of its sectors; else 1 where every one of its sectors is rated 1; else none.
- [x] **SES-330**: Session shall leave a spot whose rating (SES-329) is 1 out of every count of spots by kind and of spots that needed extra checking.
- [x] **SES-331**: Session shall derive what SES-327 to SES-330 give from the ratings each time it provides them, changing no recorded region or spot, and shall apply no rating to the regions of a read not yet taken into the flagged regions.

## Covers of list entries

- [x] **SES-280**: With each entry of the Finishing, Unfinished and Problems lists, Session shall provide the full path of a saved audio file of that disc, a FLAC file where there is one, and none while nothing is saved or the save folder's volume is not attached.
- [x] **SES-281**: With each Finishing entry, Session shall provide the disc's count of items as well as the count still to finish.
- [x] **SES-282**: With each entry of the Problems list that has a disc record, Session shall provide the disc's name as the other lists give it.

## The disc's cover

- [x] **SES-310**: With the Now view, Session shall provide the cover standing Naming gives for its disc.
- [x] **SES-311**: When a cover standing changes, Session shall tell the Window the view has changed.
- [x] **SES-312**: When asked to search for a cover or to use a picture for a disc, Session shall pass that to Naming and shall leave the reading as it is.
- [x] **SES-332**: With each Finished entry, the last disc and each Problems entry that has a disc record, Session shall provide the cover standing Naming gives for the disc, whether its save folder's volume is not attached, and whether a found cover is still waiting to be written into its files.
- [x] **SES-333**: While a naming result is waiting to be written into a disc's files, Session shall ask Library every 10 seconds whether that disc's save folder is reachable.
- [x] **SES-334**: When the pending renames and retags are completed after a save folder has become reachable, Session shall tell the Window the view has changed.
## The last disc

- [x] **SES-320**: While no disc is in the selected drive and none is being read, Session shall provide the last disc that left the drive, where it has a record and is not set aside: its identity, name, items, ring, rip figures, format sizes, disc map and lookup outcome.
- [x] **SES-321**: With the last disc, Session shall provide the time its media was removed from the drive, and none where the drive stopped being attached or the app has seen no disc leave.
- [x] **SES-322**: While no disc has left the drive since the app started, Session shall provide as the last disc the finished disc with a placed item that was first inserted most recently.
- [x] **SES-323**: If the disc that left the drive last has no record, then Session shall provide no last disc.
- [x] **SES-324**: With the last disc, Session shall provide the figures of SES-166 to SES-170, with the time spent, re-reading time and extra reads of the disc's rip figures where the record has them, and no time left.
- [x] **SES-325**: With the last disc, Session shall provide the read speeds of the five minutes up to the disc's last speed report in this run, dated at that report, and none where the run has had no report for it.
## Disc details

- [x] **SES-300**: When asked for a disc's record, Session shall give it as it stands, or none.
- [x] **SES-301**: When asked to look again at a disc, Session shall ask Naming to and, when that completes, tell the Window the view has changed.
- [x] **SES-302**: When reading completes for a disc whose audio-track part needs a name or awaits an answer, Session shall read the disc's codes and keep them in its record before opening the tray, and shall not read them while the disc is being read.
- [x] **SES-303**: When a disc that is read or finished arrives whose audio-track part needs a name or awaits an answer and whose codes are not both answered, Session shall read and keep them before any eject.
- [x] **SES-304**: If reading or keeping the codes fails, then Session shall finish the disc as it would have without them.
- [x] **SES-326**: If a reading of the disc in the drive is asked for while its codes are being read, then Session shall abandon the request for the codes, start the reading without waiting for it and not open the tray.
- [x] **SES-338**: Session shall offer trying a repair again for a finished disc where repair and comparing are on for it, its lookup has not answered not in database, it is not being read, and a placed audio track that is not proven and not said to sound fine is flagged, differs from other rips or has attempts.
- [x] **SES-339**: When asked to try a repair again where it is offered and no other try is under way, Session shall have the rip pipeline try it, provide how far it has got and then what came of it, and take no choice of attempt for that disc while it runs.
- [x] **SES-342**: While a try again is under way, Session shall provide its step and the rips of the entry being worked with, as the rip pipeline last reported them (RIP-272), and whether the settings let repairs use the graphics card, and shall keep what came of a try until the next try of that disc or the app closes.
- [x] **SES-343**: Session shall provide with each placed audio track of a finished disc whose verdict is not matches, as stretches to confirm, its recovered regions that overlap no flagged region and no rebuilt place.
- [x] **SES-344**: Where a track that differs from other rips has no flagged region and no rebuilt place, Session shall take its stretches to confirm as its sections in place of the whole track (SES-290, SES-292).
- [x] **SES-345**: Where a track has a flagged region or a rebuilt place, or does not differ from other rips, Session shall leave its stretches to confirm out of whether it sounds fine, whether its disc is listed with problems and how many damaged sectors its files are marked with; only the ratings given them count, as any rating does (NAME-140).
- [x] **SES-346**: When told a stretch of a placed audio track of a finished disc that is not being read, whose verdict is not matches, that lies within the track and overlaps no section offered for it (flagged regions, rebuilt places, stretches to confirm and parts already marked), Session shall have it recorded on the track in the disc record as a part marked by the person.
- [x] **SES-347**: Session shall take a part marked by the person as a section of its track: rated and split as SES-290 to SES-297 say, its ratings counting toward the track's label as any rating does (NAME-140), and its being unrated keeping no track from sounding fine.
- [x] **SES-348**: When told to remove a marked part, Session shall have its guess taken out first where one is in (SES-350), then the part, its ratings and its split removed from the disc record and the track's files marked again (SES-232).
- [x] **SES-349**: When asked to put a best guess into a part of a placed track of a finished disc, Session shall have the rip pipeline put it in (RIP-274, RIP-275), where the part is a section of flagged spots, a stretch to confirm or a marked part, the track is not still being checked and has no chosen attempt, and its disc is not being read.
- [x] **SES-350**: When asked to go back to as read for a part with a guess, Session shall have the rip pipeline take it out (RIP-277), where the track is not still being checked and its disc is not being read.
- [x] **SES-351**: With each audio track of a finished disc, Session shall provide the parts the person marked, the parts with a guess in each with its clip as read, and whether a guess is being put in or taken out.
- [x] **SES-352**: When a track's recorded regions are replaced by those of a fresh read or cleared for one, its marked parts and guesses shall be dropped with them, and the guesses' kept words deleted.
- [x] **SES-353**: When a best guess asked for changes nothing (RIP-276), Session shall say so to the one who asked.
- [x] **SES-354**: When asked for an AI guess for a part where SES-349 allows a best guess, no disc is being read and the disc has a track to learn from (RIP-283), Session shall have the disc's sound learnt first where it has not been (RIP-281), then the AI guess put in (RIP-280); it shall refuse it otherwise.
- [x] **SES-355**: While a disc's sound is being learnt, Session shall provide on the track that asked how far learning has got, and when told to stop shall have learning stopped and put in no guess.
- [x] **SES-356**: When a disc starts to be read while a sound is being learnt, Session shall have learning stopped and put in no guess.
- [x] **SES-357**: With each audio track of a finished disc, Session shall provide how many tracks of its disc can be learnt from, and with each guess which kind it is.
- [x] **SES-358**: When asked for a guess of one kind for a part whose guess is of the other kind, Session shall have the guess in taken out (SES-350) before the one asked for is put in.
- [x] **SES-340**: When a track whose damage mark is pending is saved, Session shall have the disc's tracks marked.

## Editing songs

- [x] **SES-380**: When asked to change a disc's songs, Session shall have Naming change them (NAME-181), without requiring the disc.
- [x] **SES-381**: Session shall mark a finished disc's entry as one whose songs can be edited while its audio tracks have an applied naming result.

## Jump and skip

- [x] **SES-360**: While a track of the disc being read is being read, and the disc's reading is not being started over, Session shall offer to jump ahead in the track and to skip it.
- [x] **SES-361**: When a jump or a skip is chosen, Session shall have the rip pipeline do it for the track being read, without asking for confirmation.
- [x] **SES-362**: From a choice of jump or skip until the rip pipeline has acted on it, Session shall provide which is waiting.
- [x] **SES-363**: With each audio track, Session shall provide whether it was skipped.
