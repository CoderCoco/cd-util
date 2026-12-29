# Rip Pipeline — Specs

Design: `rip-pipeline-design.md`

## Working files

- [x] **RIP-001**: The rip pipeline shall store each audio track's raw audio in a working file on the computer's local disk under a folder named for the disc identity, as headerless 16-bit little-endian stereo 44.1 kHz samples exactly as read.
- [x] **RIP-002**: The rip pipeline shall not store audio-track working files on the optical drive or on the save drive.
- [x] **RIP-003**: When every file called for of an audio track has been placed in the library and the reading of its disc has ended, the rip pipeline shall delete that track's working files.
- [x] **RIP-004**: When a disc's working folder becomes empty, the rip pipeline shall delete the folder.

## Reading order

- [x] **RIP-010**: The rip pipeline shall work a disc in the stages first read, second read, rounds and finish, shall begin no stage before the one before it has ended, and within each stage shall take the audio tracks one at a time in track-number order.
- [x] **RIP-011**: The rip pipeline shall request audio from the drive in chunks of 26 sectors, with a shorter final chunk where a track's length requires it.
- [x] **RIP-012**: The rip pipeline shall produce library files for every audio track of a disc in which at least one sector was read successfully, however many regions of it are flagged.
- [x] **RIP-013**: If no sector of an audio track could be read successfully, then the rip pipeline shall mark that track unreadable, produce no library file for it, and delete its working files.
- [x] **RIP-014**: The rip pipeline shall use the Verify mode stored in the disc record for every track of that disc, regardless of later changes to the setting.
- [x] **RIP-147**: The rip pipeline shall use the output formats stored in the disc record for every track of that disc, regardless of later changes to the setting.
- [x] **RIP-148**: When a disc is ripped again with output formats that leave out a format it has files of in the library, the rip pipeline shall leave those files in the library unchanged.
- [x] **RIP-149**: When asked to start a disc over, the rip pipeline shall cancel the encoding and placing queued for that disc's tracks and delete the disc's working files and checkpoints.
- [x] **RIP-150**: When asked to start a disc over, the rip pipeline shall read every audio track of the disc from its first sector, as for a track never read.
- [x] **RIP-151**: When asked to start a disc over, the rip pipeline shall forget that speed was reduced for the disc and ask the drive to return to its own speed.
- [x] **RIP-015**: When processing starts for an audio CD whose record already exists, the rip pipeline shall not read tracks already recorded as read, placed or unreadable, and shall continue a track recorded as being read from its checkpoint.

## Reading with Verify on

- [x] **RIP-020**: Where a disc's Verify mode is on, the rip pipeline shall read every audio track from start to end once, storing it (the first read), and shall then read from start to end a second time each track that is not proven, comparing each chunk with the stored audio (the second read).
- [x] **RIP-021**: When a second-read chunk differs from the stored chunk, the rip pipeline shall record it as a spot without re-reading it, and shall then re-read each unsettled spot once in each round, in disc order, until any two of the reads of its chunk are byte-identical, where the reads are the stored copy, the second read and every re-read, and the two need not be consecutive; it shall then store the agreed bytes.
- [x] **RIP-022**: Between two re-reads of the same chunk, the rip pipeline shall read at least 2 MB of audio from other parts of the disc, counting re-reads of other spots.
- [x] **RIP-210**: Before a re-read, the rip pipeline shall read elsewhere for the cache only where less than 2 MB of audio has been delivered since the spot was last read, in the second read or in a re-read, or, for a spot carried over a restart, since reading began again.
- [x] **RIP-246**: When re-reading in the rounds a spot whose reads have differed, the rip pipeline shall read the sectors leading up to the spot just before reading it, and sectors from its end on after a read of it that returned audio, taking 8, 26, 45, 60 and 75 sectors before and 8, 14, 20 and 26 after in turn with the number of re-reads made, in requests of at most 26 sectors, and shall keep only the audio of the spot.
- [x] **RIP-247**: The reads before and after a spot shall stop short of the ends of its track and of any sector that is unreadable, skipped, left unread after slow failures, hard to read, in a 10-second stretch with a counted drop, or in the chunk of another spot that RIP-248 has read alone or that is set aside or was last answered unreadable.
- [x] **RIP-248**: When a spot is set aside, or was last answered unreadable, or lies on a sector RIP-247 stops at, or a read of it or of the sectors around it has failed or dropped the drive, the rip pipeline shall read the spot with nothing before or after it, and where a read around it fails after 10 seconds or more shall set the spot aside.
- [x] **RIP-249**: With each stage report, and in a track's record whenever the track is saved, the rip pipeline shall give how far the track's second read has got and the stretches among those sectors whose reads have not agreed yet.
- [x] **RIP-211**: When the read of a spot in the rounds drops the drive, or fails after 10 seconds or more, the rip pipeline shall record in the track's checkpoint that the spot is set aside and go on to the next spot.
- [x] **RIP-212**: While any unsettled spot of the disc has not been set aside, the rip pipeline shall re-read no set-aside spot in the rounds.
- [x] **RIP-023**: If no two reads of a chunk are byte-identical after 8 rounds, then the rip pipeline shall store a chunk built by vote from all the reads of that chunk that returned audio and record a disagreement region covering that chunk.
- [x] **RIP-163**: When building a chunk by vote, the rip pipeline shall take for each 16-bit sample of each channel the value that occurs in more of the reads than any other value, and the most recent read's value where no single value occurs most often.
- [x] **RIP-164**: When a chunk is built by vote, the rip pipeline shall record with its disagreement region the number of reads voted on.
- [x] **RIP-170**: When a first-pass chunk is read successfully after at least one attempt at it was reported `Unreadable`, the rip pipeline shall record in the disc record a hard-to-read region for that track covering the chunk.
- [x] **RIP-171**: When an audio track starts being read from its first sector, the rip pipeline shall clear that track's hard-to-read regions.
- [x] **RIP-172**: Where a disc's Verify mode is on, for a chunk that overlaps a hard-to-read region the rip pipeline shall require three byte-identical reads where RIP-021 requires two, re-reading it in the rounds even when the second read is identical to the stored chunk, and shall apply RIP-023 when no three reads are identical after 8 rounds.
- [x] **RIP-173**: When three byte-identical reads of a chunk overlapping a hard-to-read region are obtained and every read made of it was identical, the rip pipeline shall record no recovered region for it.
- [x] **RIP-174**: When asked to read one audio track of a disc again, the rip pipeline shall read that track from its first sector under the Verify mode and output formats recorded for the disc, encode it and place it, and shall read no other track.
- [x] **RIP-175**: While one audio track is being read again, the rip pipeline shall leave that track's files in the library as they are until the files of the new read are placed, and shall then replace them.
- [x] **RIP-176**: If no sector of a track being read again could be read successfully, then the rip pipeline shall leave the track's library files and its recorded state, regions included, as they were before the request.
- [x] **RIP-177**: When processing starts for a disc on which the reading again of one track was interrupted, the rip pipeline shall continue that track from its checkpoint, the track's earlier library files remaining until the new files are placed.
- [x] **RIP-178**: When reading of an audio disc starts, the rip pipeline shall return the read speed to the drive's own before asking the drive for its maximum read speed for the loaded disc, and shall afterwards request the read speed level recorded in the checkpoint where a track is continued from one.
- [x] **RIP-165**: When the rip pipeline starts a retry of a chunk the drive reported `Unreadable`, it shall report with the retrying activity the number of the attempt about to be made, counting the first attempt as 1, and the most attempts the chunk can be given under the rule then applying: 9, or after a slow failure the number of the attempt about to be made.
- [x] **RIP-166**: When the rip pipeline starts a re-read of a chunk whose passes differed, it shall report as an activity the track number, the chunk's position, the number of the re-read and the limit of 8, or 9 of 9 for the one further attempt after a slow failure.
- [x] **RIP-167**: When a chunk is read successfully after at least one attempt at it was reported `Unreadable`, the rip pipeline shall report as an activity the track number, the chunk's position and the number of attempts made.
- [x] **RIP-168**: When the rip pipeline starts reading a first-pass chunk one sector at a time, it shall report as an activity the track number and the chunk's position.
- [x] **RIP-169**: When the rip pipeline starts its attempts in the second read or a round at sectors stored as silence, it shall report as an activity the track number and their position.
- [x] **RIP-024**: If a chunk whose stored audio was read successfully is still `Unreadable` after 8 retries of the second read, none of them a slow failure, then the rip pipeline shall keep the stored audio unchanged, record an unchecked region covering that whole chunk, and shall not retry it one sector at a time.
- [x] **RIP-025**: Where a disc's Verify mode is on, when the reading of a disc ends, the rip pipeline shall mark checked every track that is proven or has been read a second time and has no disagreement, unchecked or unreadable region.
- [x] **RIP-026**: Where the second read or a round reaches sectors stored as silence in an unreadable region, the rip pipeline shall attempt to read them and, only if two byte-identical reads of them are obtained within 8 attempts, replace the silence with those bytes and remove those sectors from the unreadable region, ending the attempts early as for any chunk if one of them is a slow failure; otherwise it shall leave the silence and the region as they are.

## Reading with Verify off

- [x] **RIP-030**: Where a disc's Verify mode is off, the rip pipeline shall not perform a second read, and after the first read shall read again only the spots the first read could not read.
- [x] **RIP-031**: Where a disc's Verify mode is off, the rip pipeline shall mark every audio track it reads and does not prove as not checked.

## Unreadable audio

- [x] **RIP-040**: If the drive reports a chunk as `Unreadable` in the second read or a round, or for unread audio where Verify is off, and no attempt at that chunk has been a slow failure, then the rip pipeline shall retry the chunk up to 8 times, reading audio from another part of the disc between attempts.
- [x] **RIP-041**: If such a chunk that was not read in the first read is still `Unreadable` after 8 retries, none of them a slow failure, then the rip pipeline shall read it one sector at a time with 2 attempts per sector.
- [x] **RIP-042**: If a sector is still `Unreadable` after its single-sector attempts, then the rip pipeline shall leave silence of exactly one sector's length in its place and record an unreadable region covering it.
- [x] **RIP-043**: When choosing where to read between retries of a chunk, the rip pipeline shall use a part of the disc that has already been read successfully when one exists.
- [x] **RIP-044**: If the read from another part of the disc made between retries of a chunk is classified as a drop (`DriveGone`, `MediaGone` or `Unresponsive`), then the rip pipeline shall handle it as a drop and shall not record an unreadable region or count the attempt toward the retry limit.
- [x] **RIP-047**: If the read from another part of the disc made between retries of a chunk is classified `Unreadable`, then the rip pipeline shall try a different part of the disc, up to 3 parts in all, before the next retry of the chunk.
- [x] **RIP-048**: If reads from 3 different other parts of the disc made between retries of a chunk are all classified `Unreadable`, then the rip pipeline shall handle the situation as a drop at the position of the chunk being retried, counting it in that position's drop tally, and shall not record an unreadable region or count the attempt toward the retry limit.
- [x] **RIP-126**: If the drive takes 10 seconds or longer to report a chunk as `Unreadable` (a slow failure), then the rip pipeline shall make exactly one further attempt at that chunk, whatever number of quicker failed attempts came before and even when the slow failure was the 8th retry, after a read from another part of the disc, and shall not read that chunk one sector at a time.
- [x] **RIP-127**: If the one further attempt at a chunk of which no audio is stored, after a slow failure, is also `Unreadable`, however quickly that is reported, then the rip pipeline shall store silence of the whole chunk's length in its place and record an unreadable region covering the whole chunk.
- [x] **RIP-128**: If the one further attempt after a slow failure, at a chunk whose audio is stored, is also `Unreadable`, then the rip pipeline shall keep the stored audio unchanged and record an unchecked region covering the whole chunk.
- [x] **RIP-129**: When two consecutive chunks of the same audio track have been given up after slow failures, the rip pipeline shall skip the next 1 second of the track's audio without reading it and treat the skipped audio as a chunk given up after a slow failure in that pass.
- [x] **RIP-130**: When the first chunk read after a skip made for slow failures is itself given up after a slow failure, the rip pipeline shall at once skip twice the previously skipped length, up to 30 seconds in one skip and never past the end of the track.
- [x] **RIP-131**: When 10 seconds of an audio track's audio have been passed with no slow failure following a skip made for slow failures, counting audio the drive quickly reported `Unreadable` as passed, the rip pipeline shall reset the length of the next such skip to 1 second.
- [x] **RIP-132**: The rip pipeline shall not mark a region recorded for a chunk given up or audio skipped after slow failures as skipped because of repeated drops.
- [x] **RIP-133**: If the drive reports a chunk as `Unreadable` in under 10 seconds on every attempt, then the rip pipeline shall apply the full retry and single-sector rules to it unchanged.
- [x] **RIP-134**: If a single-sector attempt is a slow failure, then the rip pipeline shall make no further attempts in that chunk, leave silence for that sector and every later sector of the chunk, record an unreadable region covering them, and count the chunk as given up after a slow failure.
- [x] **RIP-135**: When a skip for slow failures is made under the two-consecutive-chunks rule before 10 seconds of the track's audio have been passed with no slow failure since the previous such skip in that track, the rip pipeline shall skip twice the previously skipped length, up to 30 seconds in one skip and never past the end of the track.
- [x] **RIP-136**: The rip pipeline shall record in the track's checkpoint the number of consecutive chunks given up after slow failures, the length of the last skip made for slow failures and the audio passed since it, and shall continue from those values when reading continues from the checkpoint.
- [x] **RIP-137**: The rip pipeline shall keep the length of skips made for slow failures separate from the length of skips made for repeated drops, neither affecting the other.
- [x] **RIP-138**: The rip pipeline shall start each audio track with no chunks counted as given up after slow failures and with the next skip for slow failures at 1 second.
- [x] **RIP-045**: The rip pipeline shall record every disagreement, unchecked and unreadable region with its kind, its start offset within the track, its length, and whether it is audio skipped because of repeated drops.
- [x] **RIP-046**: When an audio track has at least one disagreement, unchecked or unreadable region, the rip pipeline shall mark the track flagged.

## Slowing down

- [x] **RIP-050**: When a drop, a disagreement or an `Unreadable` chunk occurs while a track is being read, the rip pipeline shall step the read speed level down by one, the levels being the drive's own speed, 8x (1,411 kB/s) and 4x (706 kB/s), and request that level from the drive, stepping down no more than once for any one chunk and never below 4x.
- [x] **RIP-051**: If the drive does not accept a lower read speed, then the rip pipeline shall continue reading at the drive's own speed.
- [x] **RIP-179**: When a read of an audio track from its first sector starts, in any stage, the rip pipeline shall set the read speed level to the drive's own speed and request it from the drive.
- [x] **RIP-180**: When 30 seconds of a track's audio (2,250 sectors) have been read with no drop, disagreement or `Unreadable` chunk since the read speed level last changed, and the level is below the drive's own speed, the rip pipeline shall step the level up by one and request it from the drive.
- [x] **RIP-181**: Before re-reading a chunk whose passes differed or retrying a chunk reported `Unreadable`, the rip pipeline shall request 4x from the drive where the level is above it, and when that chunk is settled or given up shall request the level in force again.
- [x] **RIP-182**: When the read speed level changes other than at the start of a pass, the rip pipeline shall report as an activity the new level and whether it was a step down or a step up.
- [x] **RIP-183**: When a chunk is read sector by sector and at least one of its sectors is left as silence, the rip pipeline shall record each run of its sectors that were delivered as a hard-to-read region.
- [x] **RIP-184**: Where comparing with other rips is on, when reading of an audio disc starts, the rip pipeline shall have Rip check look the disc up without delaying reading.
- [x] **RIP-185**: Where comparing with other rips is on, when the first read of a track ends and the lookup has given entries, the rip pipeline shall have Rip check compare the track as soon as the sectors of its neighbours that the comparison needs have been read.
- [x] **RIP-186**: When a track's comparison gives matches with 2 or more rips, the rip pipeline shall take the track as proven, discard its spots, report as an activity the track number and the number of rips matched, and read no more of it apart from the parts RIP-202 names.
- [x] **RIP-187**: When the second read or a round changes a track's audio or settles its last spot, the rip pipeline shall have Rip check compare the track's audio as it then stands and shall record the verdict for the track.
- [x] **RIP-188**: While the lookup has given no outcome, the rip pipeline shall read and check tracks as it does where comparing with other rips is off, and shall compare the tracks already read when the outcome arrives.
- [x] **RIP-189**: The rip pipeline shall keep every audio track's working audio until the reading of the disc has ended and every comparison that needs it has been made or the disc's lookup has ended without entries.
- [x] **RIP-226**: When a track is compared with other rips, the rip pipeline shall look in its working files once for each run of sectors a file holds, however long the run.
- [x] **RIP-241**: When the first read of a track ends, the rip pipeline shall save the track and start the first read of the next without waiting for the track's comparison, except where an earlier read of the track is kept from before cleaning.
- [x] **RIP-242**: The rip pipeline shall make the comparisons of a disc's tracks one at a time.
- [x] **RIP-243**: When every track has had its first read, the rip pipeline shall wait for the comparisons under way or due before it asks for cleaning, tries a repair or starts the second read.
- [x] **RIP-244**: If a track's audio has changed since a comparison of it began, then the rip pipeline shall not record that comparison's verdict.
- [x] **RIP-245**: If reading stops while a track is being compared, then the rip pipeline shall stop without waiting for the comparison, and shall leave the track without a verdict until a comparison of it is completed.
- [x] **RIP-190**: When the app starts, the rip pipeline shall have Rip check look up each disc for which comparing with other rips was on, whose every audio track has been read, and which has a track without a verdict whose working audio is still kept, whether or not the disc is in the drive.
- [x] **RIP-191**: When the rip pipeline replaces a track's recorded regions and verdict with those of a fresh read, it shall clear whether the person said the track sounds fine.

## Checkpoints and resume

- [x] **RIP-060**: While reading an audio disc, the rip pipeline shall write a checkpoint at least every 5 seconds recording the stage, the round, the track, the next sector to read, the spots and regions so far, the drop count per position, and the read speed level.
- [x] **RIP-061**: When a disagreement, unchecked or unreadable region is recorded, the rip pipeline shall write a checkpoint.
- [x] **RIP-062**: Before writing a checkpoint, the rip pipeline shall flush the track's working audio file to the local disk.
- [x] **RIP-063**: The rip pipeline shall replace a track's checkpoint file atomically, so that the file on disk is always either the previous checkpoint or the new one in full.
- [x] **RIP-064**: When reading of a track resumes from a checkpoint taken in the first read, the rip pipeline shall truncate the working audio file to the checkpointed position and continue reading from that position.
- [x] **RIP-065**: When reading resumes from a checkpoint taken in the second read or a round, the rip pipeline shall keep the working audio files at their full length and continue from the checkpointed stage, round and position.
- [x] **RIP-066**: When reading resumes from a checkpoint taken in the second read or a round, the rip pipeline shall treat the stored copy of each unsettled chunk as no more than one of its reads, and shall keep the other reads of it made before the interruption.
- [x] **RIP-067**: When an audio rip that was interrupted at any point resumes and runs to the end, the rip pipeline shall produce working audio byte-identical to that of an uninterrupted rip of the same disc, apart from regions skipped because of repeated drops.

## Drops

- [x] **RIP-070**: When a read is classified as a drop (`DriveGone`, `MediaGone` or `Unresponsive`), the rip pipeline shall write a checkpoint, report what it is waiting for, and wait on the presence guard.
- [x] **RIP-071**: The rip pipeline shall not count a drop toward any retry limit and shall not flag a track because a drop occurred.
- [x] **RIP-072**: When the presence guard completes with Returned, the rip pipeline shall continue reading from the last checkpoint.
- [x] **RIP-073**: When the presence guard completes with Superseded, Cancelled or Gave up, the rip pipeline shall stop reading with its checkpoint and working files kept.
- [x] **RIP-074**: The rip pipeline shall count drops per fixed 10-second stretch of the disc's audio, with stretches measured from the first sector of the disc, and shall keep the counts in the track's checkpoint so that they survive the app restarting.
- [x] **RIP-075**: When 3 drops have occurred within one 10-second stretch of the disc's audio or across it and an adjacent stretch, the rip pipeline shall skip 1 second of audio at the position being read, record a region for the skipped audio, set the drop counts of those stretches back to zero, and continue reading after it.
- [x] **RIP-069**: When audio is skipped because of repeated drops, the rip pipeline shall not skip past the end of the track being read.
- [x] **RIP-076**: When audio is skipped because of repeated drops in audio of which nothing is stored, the rip pipeline shall store silence of the skipped length and record the region as unreadable.
- [x] **RIP-077**: When audio is skipped because of repeated drops in audio already stored, the rip pipeline shall keep the stored audio and record the region as unchecked.
- [x] **RIP-078**: When any single further drop occurs after audio was skipped for repeated drops and before 10 seconds of audio have since been read without a drop, the rip pipeline shall at once skip twice the previously skipped length, without waiting for 3 drops.
- [x] **RIP-079**: When 10 seconds of audio have been read without a drop following a skip for repeated drops, the rip pipeline shall reset the length of the next such skip to 1 second.

## Encoding

- [x] **RIP-080**: When the first read of an audio track is complete, the rip pipeline shall queue it for encoding without waiting for any other track to be read.
- [x] **RIP-081**: The rip pipeline shall run encoding on background workers numbering half the machine's logical processor count, rounded down, with a minimum of one.
- [x] **RIP-082**: The rip pipeline shall continue reading audio tracks while earlier tracks are being encoded.
- [x] **RIP-083**: When encoding an audio track, the rip pipeline shall produce from the track's working audio a FLAC file where FLAC is among the disc's output formats and an MP3 file at 320 kbps constant bitrate where MP3 is among them, and no file of a format that is not.
- [x] **RIP-084**: When a FLAC file has been encoded for an audio track, the rip pipeline shall decode it and compare the result with the track's working audio.
- [x] **RIP-085**: If the decoded FLAC of an audio track differs from the track's working audio, then the rip pipeline shall treat the encode attempt as failed.
- [x] **RIP-086**: When every file of an audio track called for by the disc's output formats has been encoded, and the FLAC confirmed where one is called for, the rip pipeline shall have their tags and cover written, have them placed in the library and mark the track placed in the disc record.
- [x] **RIP-092**: When an audio track's files are placed, the rip pipeline shall have them tagged and placed according to the naming result that is current for the disc at the moment of placement, taken within the same one-at-a-time sequence in which Library places and renames that disc's files, so that a file encoded before a naming result was applied and placed after it carries that result's tags and path.
- [x] **RIP-087**: When the app starts, the rip pipeline shall queue for encoding every audio track recorded as read, and shall not queue tracks recorded as failed.
- [x] **RIP-088**: If an audio track's files cannot be placed because the save folder is not reachable or its volume is full, then the rip pipeline shall hold the track and retry when the library reports the folder reachable or free space increased, without counting a failure.
- [x] **RIP-089**: If encoding or placing an audio track fails for a reason other than the save folder being unreachable or full, then the rip pipeline shall retry the step that failed twice, and if it still fails, mark the track failed and keep its working audio.
- [x] **RIP-093**: If one of an audio track's files has been placed in the library when the track is marked failed, then the rip pipeline shall leave the placed file in the library.
- [x] **RIP-094**: When asked to try a failed audio track again, the rip pipeline shall encode and place from the kept working audio every file called for by the disc's output formats, replacing any the track already has, and shall still do so after a restart that comes before they are placed.
- [x] **RIP-250**: When asked to try one failed audio track again, the rip pipeline shall do so as in RIP-094 for that track alone.
- [x] **RIP-251**: While trying flagged tracks again, the rip pipeline shall not read a track the person has said sounds fine, a track whose files are still to be made, or a failed track whose working audio is kept.
- [x] **RIP-095**: If writing an audio track's working files to the local disk fails for a reason other than low free space, then the rip pipeline shall stop reading the disc with its last checkpoint kept and report an error it cannot continue past.
- [x] **RIP-090**: When the reading of a disc has ended, every audio track of it being read or marked unreadable, the rip pipeline shall report its part read.
- [x] **RIP-091**: When every audio track of a disc is placed, unreadable or failed, the rip pipeline shall report its part complete.

## Reading a disc again

- [x] **RIP-120**: When asked to read again tracks of a disc that already has library files, the rip pipeline shall read each into a separate candidate working file, leaving the track's existing library files and recorded regions unchanged until a replacement is decided.
- [x] **RIP-121**: When asked to read again only a disc's flagged tracks, the rip pipeline shall read those whose verdict is not matches, with a second read and rounds as when Verify mode is on, whatever the Verify setting or the disc's Verify mode.
- [x] **RIP-122**: When a flagged track has been read again on its own, the rip pipeline shall replace the track's library files and recorded regions with the candidate only if the total length of the candidate's flagged regions is less than the total length of the existing ones, and shall otherwise delete the candidate and keep the existing files.
- [x] **RIP-123**: When a whole disc is ripped again, the rip pipeline shall replace each track's library files and recorded regions with the candidate once the candidate has been encoded and placed.
- [x] **RIP-124**: If reading a disc again is stopped by the app closing, by another disc taking its place, or by the presence guard giving up or completing with Cancelled, then the rip pipeline shall delete the candidate working files of tracks not yet replaced and leave those tracks' existing library files and recorded regions unchanged.
- [x] **RIP-125**: When a disc's audio-track part becomes complete while no read of that disc is running, the rip pipeline shall report it through the pipeline events.

## Limiting the backlog

- [x] **RIP-100**: While working files that are waiting to be encoded and are able to proceed total more than 4 GB across all discs, the rip pipeline shall pause reading and report that it is waiting for encoding to catch up.
- [x] **RIP-101**: The rip pipeline shall exclude from the 4 GB backlog total the working audio kept for failed tracks, the working audio kept only for repair or comparison, and the working files held because the save folder is unreachable or full.
- [x] **RIP-102**: While free space on the computer's local disk is under 2 GB, the rip pipeline shall pause reading and report that the computer's disk is nearly full.
- [x] **RIP-103**: When the backlog total and local free space are both back within their limits, the rip pipeline shall resume reading without any action from the person.

## Progress

- [x] **RIP-110**: While reading an audio disc, the rip pipeline shall report the stage, the round, the track number, the percentage of the current read completed, the number of tracks the stage has still to read and the number of unsettled spots.
- [x] **RIP-139**: While reading an audio track, the rip pipeline shall report with each progress report the read speed measured as the audio sectors the drive delivered during the last 5 seconds of reading, re-reads included, divided by that time, as a multiple of 75 sectors a second.
- [x] **RIP-213**: While reading audio again in the rounds, or trying silent audio again, the rip pipeline shall report the read speed after each read that delivers audio.
- [x] **RIP-214**: With each read speed, the rip pipeline shall report the bytes of the sectors the drive has delivered to this reading since its first read ended.
- [x] **RIP-215**: When reporting the stage in the rounds, the rip pipeline shall report whether every unsettled spot is set aside, and shall report no round above 8.
- [x] **RIP-140**: The rip pipeline shall report no read speed for a disc until one second of its reading has been measured.
- [x] **RIP-141**: The rip pipeline shall leave time during which reading is paused out of the read speed measurement.
- [x] **RIP-142**: When reading of an audio disc starts, the rip pipeline shall ask the drive once for its maximum read speed for the loaded disc and once for the drive's best read speed, and shall report each with every read speed as a multiple of 176.4 kilobytes per second, or as not known.
- [x] **RIP-143**: While the measured read speed is under 90% of the reference speed and the rip pipeline is re-reading a damaged spot, the rip pipeline shall report re-reading a damaged spot as the reason.
- [x] **RIP-144**: While the measured read speed is under 90% of the reference speed, the rip pipeline is not re-reading a damaged spot, and the read speed level was accepted by the drive and its speed is below the maximum read speed for the loaded disc or that maximum is not known, the rip pipeline shall report the lowered speed as the reason.
- [x] **RIP-145**: While the measured read speed is under 90% of the reference speed and none of RIP-143, RIP-144 and RIP-160 applies, the rip pipeline shall report that the drive is choosing the speed as the reason.
- [x] **RIP-146**: While the measured read speed is at least 90% of the reference speed, or no reference speed is known, the rip pipeline shall report no reason.
- [x] **RIP-159**: The rip pipeline shall take as the reference speed the drive's best read speed where known, and otherwise the maximum read speed for the loaded disc where known.
- [x] **RIP-160**: While the measured read speed is under 90% of the reference speed, neither RIP-143 nor RIP-144 applies, the maximum for the loaded disc is under 90% of the drive's best read speed, and the measured read speed is at least 90% of the maximum for the loaded disc, the rip pipeline shall report that the drive has limited its speed for this disc as the reason.
- [x] **RIP-152**: When a pass of an audio track starts or resumes, the rip pipeline shall report the track number and which pass it is as an activity.
- [x] **RIP-153**: When a second-pass chunk differs from the stored chunk, the rip pipeline shall report as an activity the track number and the chunk's position in sectors from the start of the track.
- [x] **RIP-154**: When re-reads of a chunk whose passes differed produce two byte-identical reads, the rip pipeline shall report as an activity the track number, the chunk's position and the number of re-reads made.
- [x] **RIP-253**: When a chunk's read in the second pass differs from the stored audio, the rip pipeline shall log the track number and which sectors of the chunk differ, counted from the start of the track.
- [x] **RIP-155**: When a disagreement region is recorded for a chunk, the rip pipeline shall report as an activity the track number, the chunk's position and the number of reads voted on.
- [x] **RIP-156**: When a chunk found `Unreadable` is about to be retried, the rip pipeline shall report as an activity the track number and the chunk's position, marking every retry after the chunk's first as a further retry.
- [x] **RIP-157**: When an unreadable or unchecked region is recorded for a track, the rip pipeline shall report as an activity the track number and the region's position.
- [x] **RIP-158**: When the drive accepts the lower read speed requested for a disc, the rip pipeline shall report it as an activity.
- [x] **RIP-161**: When re-reads of a chunk whose passes differed produce two byte-identical reads, the rip pipeline shall record in the disc record a recovered region for that track covering the chunk.
- [x] **RIP-192**: When the rip pipeline records or removes a disagreement, unchecked or unreadable region of a track in its first read, it shall keep in the disc record, as the regions that read has so far and apart from the track's flagged regions, every such region that read holds, and shall not mark the track flagged by doing so.
- [x] **RIP-193**: When the rip pipeline resumes a read of a track from its checkpoint, it shall make the regions so far in the disc record those the checkpoint holds.
- [x] **RIP-194**: When the rip pipeline starts a read of a track from its first sector, it shall keep in the disc record that the read has no regions so far.
- [x] **RIP-195**: When the regions of a read become the track's flagged regions, or that read's result is not kept, the rip pipeline shall remove the track's regions so far from the disc record.
- [x] **RIP-162**: When an audio track starts being read from its first sector, whether for the first time, when the disc is ripped again, when its flagged tracks are tried again or when the disc is started over, the rip pipeline shall clear that track's recovered regions.

## First read, stages and saving early

- [x] **RIP-196**: If the drive reports a chunk as `Unreadable` in the first read and no attempt at it has been a slow failure, then, where the disc's Verify mode is on or off alike, the rip pipeline shall make one further attempt after a read from another part of the disc and shall not read it one sector at a time.
- [x] **RIP-197**: If that further attempt is also `Unreadable`, then the rip pipeline shall store silence of the chunk's length and record it as a spot and an unreadable region.
- [x] **RIP-198**: The rip pipeline shall try Disc repair after the second read, after each round and at the finish, where repair is on for the disc, a track is not proven and RIP-217 does not hold.
- [x] **RIP-216**: When the first read leaves a track that is not proven with an unreadable or skipped region, the rip pipeline shall also try Disc repair after the first read, where repair is on for the disc.
- [x] **RIP-217**: While every track that is not proven was read twice with Verify on and has no unsettled spot and no region, the rip pipeline shall not try Disc repair, whether or not the disc's tracks match another rip.
- [x] **RIP-199**: When Disc repair answers repaired, the rip pipeline shall save as read each place to be changed with 5 seconds either side, apply the corrections to the working audio, take every track as proven, remove their spots and regions, and read no more of the disc apart from the parts RIP-202 names.
- [x] **RIP-200**: When the audio of a track already placed has changed by the end of a stage, the rip pipeline shall encode and place it again once, replacing its earlier files.
- [x] **RIP-201**: While the reading of a disc has not ended, the rip pipeline shall mark in the disc record each placed track that is not proven and still has reads to come as still being checked.
- [x] **RIP-202**: Where a disc's Verify mode is on, the rip pipeline shall give a second read to the first 10 sectors of the first audio track's audio and the last 10 plus (audio sectors modulo 10) sectors of the last, whether or not those tracks are proven, unless Disc repair or the comparison cannot run for the disc, in which case RIP-020 alone applies.
- [x] **RIP-203**: When asked to end a disc's reading early after its first read, the rip pipeline shall make no further reads, vote each unsettled spot from the reads made so far, record the regions, try Disc repair, bring the library files up to date and end the reading.
- [x] **RIP-204**: When asked to forget a disc whose reading has not ended, the rip pipeline shall mark flagged each placed track that is still being checked, with its spots as its regions, before deleting the working files.
- [ ] **RIP-208**: When asked to read again tracks of a disc that already has library files, and Disc repair has data for the disc and a re-read track is not proven, the rip pipeline shall read the disc's other tracks once into working audio and try repair.
- [x] **RIP-254**: When Disc repair answers too damaged with attempts, the rip pipeline shall save, for each track that is not proven and that an attempt changes, each place it changes, taking changed sectors less than 10 seconds apart as one place, with 5 seconds either side as read and as each attempt makes it, keep each attempt's words, and record the track's attempts in the disc record.
- [x] **RIP-255**: When Disc repair answers repaired or too damaged, the rip pipeline shall first delete the attempts kept from earlier tries of the disc and clear them from the disc record.
- [x] **RIP-256**: When asked to use an attempt for a track of a disc whose reading has ended, the rip pipeline shall write the attempt's words into the track's audio, restored from its FLAC where the working audio is gone, record the attempt as chosen, keep the track's regions and verdict, and make the track's files again.
- [x] **RIP-257**: When asked to go back to as read for a track with a chosen attempt, the rip pipeline shall write the attempt's words back to their values as read, record no attempt as chosen, and make the track's files again.
- [x] **RIP-209**: The rip pipeline shall keep the as-read clips and the attempts of a disc until the disc is ripped again or started over, and shall then delete them.

## Asking for a dirty disc to be cleaned

- [x] **RIP-218**: The rip pipeline shall treat a disc as damaged when a track of it has audio that is unreadable or skipped, or when two or more tracks differ from other rips while another track matches one.
- [x] **RIP-219**: While the first read is under way, when the disc has three or more places that are unreadable or skipped, or 750 or more such sectors, or three or more drive drop-outs, the rip pipeline shall offer cleaning, once per disc.
- [x] **RIP-220**: When the first read has read every track of a damaged disc, the rip pipeline shall set the disc aside to be cleaned before any repair or second read.
- [x] **RIP-221**: While the request to clean a disc has been answered, the rip pipeline shall not ask for it again.
- [x] **RIP-222**: When a disc is set aside to be cleaned, the rip pipeline shall keep what was read of each damaged track, record the request as answered, and read those tracks afresh when the disc is back, carrying the other tracks on from where they were.
- [x] **RIP-223**: When a track read afresh after cleaning does not match other rips and has more unreadable or skipped audio than before, the rip pipeline shall take up the earlier read of it in its place.
- [x] **RIP-252**: Before reading a track afresh after cleaning, the rip pipeline shall wait until the save of its earlier read has finished, and shall let go of a save that is waiting for the save folder.
- [x] **RIP-224**: When a track read afresh after cleaning is kept, the rip pipeline shall discard the earlier reads of its unsettled spots.
- [x] **RIP-225**: When a disc is started over, the rip pipeline shall forget that cleaning was asked for.
- [x] **RIP-227**: While a repair is being tried, the rip pipeline shall report with the stage progress how far the try has got.
- [x] **RIP-258**: The rip pipeline shall allow each repair try the graphics card where the settings allow it when the try starts.

## The drive's own retries

- [x] **RIP-228**: While the settings name no drive retry limit, the rip pipeline shall not ask Drive access to limit or restore a drive's read retries.
- [x] **RIP-229**: Where the settings name a drive retry limit, the rip pipeline shall ask Drive access for it before the first read of each reading of a disc.
- [x] **RIP-230**: When a reading for which a limit was asked ends, whether it finishes, stops, is cancelled or fails, the rip pipeline shall ask Drive access to restore the drive's read retries.
- [x] **RIP-231**: When reading continues after a drop, the rip pipeline shall ask for the limit again.
- [x] **RIP-232**: While a limit is in force, the rip pipeline shall treat an `Unreadable` result that took 3 seconds or longer as a slow failure, in place of the 10 seconds of RIP-126.

## Trying a repair again

- [x] **RIP-259**: When asked to try repair again on a finished disc, the rip pipeline shall look the disc up, decode every audio track's FLAC into a copy in the disc's working folder, write the words of any chosen attempt back as read in that copy, try Disc repair on the copies with the graphics card allowed as RIP-258 says, and delete the copies afterwards.
- [x] **RIP-260**: If the disc is being read, a file of the disc is still to be saved, the disc was saved without FLAC, a track has no audio or a track's FLAC cannot be read back, then the rip pipeline shall make no try and shall answer which of these it was, naming the track where one is at fault.
- [x] **RIP-261**: When a try again answers repaired, the rip pipeline shall, for each track that has corrections or had a chosen attempt, save each corrected place as read as RIP-199 does, make the corrected copy the track's working audio and have its files made again, and shall record every audio track as matching the repair's rips, with no regions, "sounds fine", ratings, splits, attempts or chosen attempt, and as rebuilt where it was corrected.
- [x] **RIP-274**: When asked to put a best guess into a part of a placed track of a disc whose reading has ended, the rip pipeline shall find, in the part as read, each sample whose forward and backward predictions by a 32nd-order model both miss it by more than 8 times the root mean square of the quieter nine tenths of the misses in its stretch of 2048 samples (5 times for a part the person marked), and shall refill it and its neighbour on either side by least-squares interpolation from a 32nd-order model fitted on 1024 samples either side, in runs of at most 64 samples, each channel on its own.
- [x] **RIP-275**: When a best guess changes any sample, the rip pipeline shall write it into the track's audio, restored from its FLAC where the working audio is gone, keep each changed word with its value as read and a clip of the part as read with 5 seconds either side in the disc's working folder, record the part's guess on the track, keep the track's regions and verdict, and make the track's files again.
- [x] **RIP-276**: When a best guess changes no sample, the rip pipeline shall change nothing and record nothing.
- [x] **RIP-277**: When asked to go back to as read for a part with a guess, the rip pipeline shall write the guess's words back to their values as read, delete its kept words and clip, record no guess for the part, and make the track's files again.
- [x] **RIP-278**: The rip pipeline shall refuse a best guess for a track with a chosen attempt, and the choice of an attempt for a track with a guess.
- [x] **RIP-279**: When trying repair again, the rip pipeline shall write the words of each guess back as read in the track's copy as it does a chosen attempt's (RIP-259), and when the try proves the track it shall delete its guesses' kept words and clear them.
- [x] **RIP-280**: When asked for an AI guess for a part of a disc whose sound has been learnt (RIP-281), the rip pipeline shall find the samples of RIP-274 and their neighbours, fill each unbroken run of at most 8 of them by the disc's network from the 32 samples either side, fill the rest as RIP-274 does, and put the guess in, keep it and take it out as RIP-275 to RIP-279 say, recording it as an AI guess.
- [x] **RIP-281**: When asked to learn a finished disc's sound, the rip pipeline shall train a network of two hidden layers of 256 to give a run of 1 to 8 samples from the 32 either side, for 20,000 steps of 64 examples, on up to a minute from the middle of each of up to four placed tracks whose verdict is matches, decoded from their FLAC, reporting the share of steps done, and keep it in the disc's guess folder.
- [x] **RIP-282**: When learning is stopped, or no placed track of the disc matches other rips, the rip pipeline shall keep no network for the disc.
- [x] **RIP-283**: The rip pipeline shall say how many tracks of a disc it can learn from, and whether it has learnt the disc's sound.
- [x] **RIP-262**: When a try again answers too damaged with attempts and no track of the disc has a chosen attempt, the rip pipeline shall keep them as RIP-254 and RIP-255 say; otherwise it shall leave the kept attempts as they are.
- [x] **RIP-272**: While a try again is under way, the rip pipeline shall report how far it has got and its step: reading back the saved files, by the tracks decoded out of all of them, and then repairing, with Disc repair's report (REPAIR-054).
- [x] **RIP-273**: When a try again ends with an answer of Disc repair, the rip pipeline shall answer with whether the graphics card did the arithmetic (REPAIR-056) and, for too damaged, the columns solved out of all of them (REPAIR-055).
- [x] **RIP-263**: When a try again answers already matches, the rip pipeline shall compare each track that is not proven and record the verdict of each that matches.
- [x] **RIP-264**: When a reading of a disc starts while a try again for it is under way, the rip pipeline shall stop the try before reading, and shall finish applying corrections it has begun to apply.
- [x] **RIP-265**: When the app starts, the rip pipeline shall make again the files of each placed track whose files are recorded as outdated and whose working audio is still there.
- [x] **RIP-266**: When a spot in the rounds that was not asked for by hand has stalled the drive twice, by a read of it or around it that dropped the drive as unresponsive or failed after 10 seconds or more, the rip pipeline shall re-read it no more, settle it by vote where it has three reads or more and otherwise keep its stored audio and record it as unchecked, and record the region as stalled.
- [x] **RIP-267**: When three stalls of one track in the rounds start within 225 sectors of one another, the rip pipeline shall give up, as in RIP-266, every unsettled spot of the track, not asked for by hand, that overlaps the span from 75 sectors before the first of the three to 75 sectors after the 26 sectors from the last.
- [x] **RIP-268**: The rip pipeline shall keep in the track checkpoint where each stall of a spot was and how often each spot has stalled, and shall record as stalled every region it passes over after a slow failure or for repeated drops, and every voted region whose spot stalled.
- [x] **RIP-269**: When a track is read again as a deep read, the rip pipeline shall start from its audio not yet saved, or else its FLAC decoded, and shall re-read in the rounds only the parts of its stalled regions, in pieces of at most 26 sectors.
- [x] **RIP-270**: When a deep read ends with no fewer flagged sectors than the track had, or has no audio to start from, the rip pipeline shall keep the track, its files and its regions as they were.
- [x] **RIP-271**: While reading a spot of a deep read, the rip pipeline shall not give it up for a patch or skip it for repeated drops, and shall give it up only after 8 stalls of its own.

## Jumping ahead and skipping a song

- [ ] **RIP-284**: While a track is being read, when asked to jump ahead in it or to skip it, the rip pipeline shall let the read in hand finish and act on the request before making any further request of the drive.
- [ ] **RIP-285**: While the drive is being waited for, the rip pipeline shall hold a request to jump or skip and act on it once the drive answers, and shall add together jumps asked for before one is acted on.
- [ ] **RIP-286**: If a request to jump or skip names a track that is no longer the one being read, then the rip pipeline shall ignore it.
- [ ] **RIP-287**: When a jump is made in the first read, the rip pipeline shall store silence for the next 5 seconds of the track, never past its end, record them as an unreadable region marked as stalled, and continue after them.
- [ ] **RIP-288**: When a jump is made in the second read, the rip pipeline shall keep the stored audio of the next 5 seconds of the track, record as unchecked and stalled what of them is not already unreadable, and continue after them.
- [ ] **RIP-289**: When a jump is made in a round, the rip pipeline shall give up every unsettled spot of the track that starts within the 5 seconds from the start of the spot being read, voting those with 3 reads or more and otherwise keeping the stored audio and recording it as unchecked, each region marked as stalled.
- [ ] **RIP-290**: The rip pipeline shall keep in the track checkpoint the audio jumped over, and shall not ask the drive for it again in that reading of the disc, the reading after cleaning included.
- [ ] **RIP-291**: When a track is skipped in the first read, the rip pipeline shall store silence for all of it not yet read, record that as an unreadable region marked as stalled, save the track, and read it no more.
- [ ] **RIP-292**: When a track is skipped before any sector of it has been read, the rip pipeline shall mark it unreadable and make no file for it.
- [ ] **RIP-293**: When a track is skipped in the second read or a round, the rip pipeline shall pass over the position it is at as a jump does, give up every unsettled spot of the track as in RIP-289, read it no more, and flag no audio only for want of a second read.
- [ ] **RIP-294**: When a track has been skipped, the rip pipeline shall record it as skipped in the disc record until it is read again from its start.
- [ ] **RIP-295**: When a track read afresh after cleaning is skipped, the rip pipeline shall take up the earlier read of it where that lost less audio than the new one.
- [ ] **RIP-296**: When a track of a disc being read again is skipped, the rip pipeline shall end the reading of that track with its files and record as they were, and continue with the next.
- [ ] **RIP-297**: When a reading of a track again, in which a jump was made, ends with more flagged sectors than the track had, the rip pipeline shall keep the track, its files and its regions as they were.
- [ ] **RIP-298**: The rip pipeline shall not count a skipped or jumped-within track toward offering cleaning or setting a disc aside to be cleaned, nor read it afresh when the disc is back.
