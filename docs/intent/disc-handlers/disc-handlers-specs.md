# Disc Handlers — Specs

Design: `disc-handlers-design.md`

## Disc description

- [x] **DISC-001**: When media arrives in the selected drive and no handler is waiting for a disc to return, Disc handlers shall build one disc description containing the drive details, volume information, table of contents (decoded and raw), on-disc text (decoded and raw), and file listing.
- [x] **DISC-016**: When decoding on-disc text for a disc description, Disc handlers shall treat text in character sets other than ASCII and ISO 8859-1 as absent.
- [x] **DISC-017**: Disc handlers shall write relative paths in a disc description's file listing with backslashes, as Windows gives them.
- [x] **DISC-002**: If one part of the disc description cannot be gathered, then Disc handlers shall record that part as failed with its error and still gather the other parts.
- [x] **DISC-003**: Disc handlers shall list the disc description's files in ordinal order of the lower-cased relative path, each with relative path, size and extension.
- [x] **DISC-004**: If a disc has more than 5,000 files and folders, then Disc handlers shall include the first 5,000 in sorted path order in the disc description and record how many were omitted.
- [x] **DISC-005**: Disc handlers shall mark `.cda` entries in the disc description's file listing as stubs.
- [x] **DISC-061**: Disc handlers shall give each file's extension in a disc description's file listing in lower case, including the dot.
- [x] **DISC-006**: While building a disc description, Disc handlers shall keep attempting to read the table of contents for up to 60 seconds after media arrived before recording that part as failed.
- [x] **DISC-007**: Disc handlers shall serialise a disc description to text such that loading the text reproduces an identical disc description.
- [x] **DISC-008**: Disc handlers shall supply the gathered disc description with the arrived disc so that it can be stored in the record created for that disc.
- [x] **DISC-009**: While building a disc description for a disc whose table of contents has a data track or could not be read, Disc handlers shall keep attempting to gather the volume information and file listing until Windows has mounted the volume or 60 seconds have passed since media arrived, before recording those parts as failed or as "no volume".
- [x] **DISC-014**: When a disc's file listing was capped at 5,000 entries, Disc handlers shall report the number of omitted entries with the disc so that the person can be told that some of the disc was not examined.

## Disc identity

- [x] **DISC-010**: When a disc's table of contents has at least one audio track, Disc handlers shall set the disc identity to the MusicBrainz disc ID computed from that table of contents.
- [x] **DISC-011**: When a disc's table of contents was read and has no audio track, and its volume information and file listing were gathered, Disc handlers shall set the disc identity to the SHA-256 of the volume serial number, the volume label, and the sorted list of audio-file relative paths with their sizes.
- [x] **DISC-012**: Disc handlers shall compute a file disc's identity over the file listing as gathered, including when the listing was capped at 5,000 entries.
- [x] **DISC-013**: If a disc's table of contents could not be read, or it has no audio track and its volume information or file listing could not be gathered, then Disc handlers shall report the disc as having no identity, create no record for it, and report it as a problem disc.
- [x] **DISC-063**: If a disc that a handler claims has no identity, then Disc handlers shall give the reason "Could not read this disc".
- [x] **DISC-015**: When computing a file disc's identity, Disc handlers shall hash the UTF-8 bytes of: the volume serial number as eight uppercase hexadecimal digits and a line feed; the volume label and a line feed; then, for each file in the listing whose extension is an audio extension (the list the Audio-file disc handler claims on), in ordinal order of the lower-cased relative path written with forward slashes, that path, a tab, the size in bytes as decimal digits, and a line feed.
- [x] **DISC-062**: Disc handlers shall write a file disc's identity as lower-case hexadecimal.

## Handlers

- [x] **DISC-020**: Disc handlers shall ask every registered handler to inspect every disc description, in registry order.
- [x] **DISC-021**: Disc handlers shall require each handler's inspection to return whether it claims the disc together with a one-line reason in both cases.
- [x] **DISC-022**: Disc handlers shall give a handler's inspection only the disc description and no access to the drive.
- [x] **DISC-023**: When more than one handler claims a disc, Disc handlers shall run the claiming handlers one after another in registry order.
- [x] **DISC-024**: The Audio CD handler shall claim a disc when its table of contents has at least one audio track.
- [x] **DISC-025**: The Audio CD handler shall process only the audio tracks of a disc and ignore its data tracks.
- [x] **DISC-026**: The Audio-file disc handler shall claim a disc when its file listing has at least one file whose extension, compared case-insensitively, is one of `mp3 flac wav m4a aac ogg opus wma aiff aif ape wv`.
- [x] **DISC-027**: The Audio-file disc handler shall not count `.cda` stub entries as audio files.
- [x] **DISC-028**: Disc handlers shall register the Audio CD handler before the Audio-file disc handler.

## Parts of a disc

- [x] **DISC-030**: When every handler that claimed a disc has reported its part read, Disc handlers shall report the disc as reading complete.
- [x] **DISC-031**: When every handler that claimed a disc has reported its part complete, Disc handlers shall report the disc as disc complete.
- [x] **DISC-032**: When a claiming handler reports its part read, Disc handlers shall start the next claiming handler for that disc.
- [x] **DISC-033**: If a claiming handler stops before its part is read because of an error it cannot continue past (not a flagged track, an unreadable file, or a failed item, which do not stop a handler), then Disc handlers shall still run the remaining claiming handlers for that disc, and shall report the disc as a problem only once those handlers have finished reading or stopped.
- [x] **DISC-034**: If a claiming handler ends because its disc was superseded, the app is closing, or the presence guard gave up, then Disc handlers shall not run the remaining claiming handlers for that disc and shall leave the disc unfinished.
- [x] **DISC-065**: If one claiming handler stops because of an error and another ends because its disc was superseded, the app is closing, or the presence guard gave up, then Disc handlers shall give the disc the latter outcome and still report the error as the problem reason.

## No handler claims

- [x] **DISC-040**: If no handler claims a disc, then Disc handlers shall report it as a problem disc and keep each handler's refusal reason for the problem report.
- [x] **DISC-041**: If no handler claims a disc and its file listing contains a `VIDEO_TS` or `BDMV` folder at the root of the volume, in any letter case, then Disc handlers shall give the reason "No music found: this looks like a video disc".
- [x] **DISC-042**: If no handler claims a disc, its volume has files, and no `VIDEO_TS` or `BDMV` folder is at the root of the volume, then Disc handlers shall give the reason "No music found on this disc".
- [x] **DISC-064**: Disc handlers shall treat a volume that contains only folders as having no files.
- [x] **DISC-043**: If no handler claims a disc and neither a table of contents nor a volume could be gathered, then Disc handlers shall give the reason "The drive could not read this disc at all".
- [x] **DISC-044**: If no handler claims a disc and none of the video-disc, no-music, or unreadable-disc reasons applies, then Disc handlers shall give the reason "Unrecognised disc layout".

## Presence guard

- [x] **DISC-050**: While a handler is waiting on the presence guard, when the selected drive holds media, answers its health check, and yields a disc identity equal to the waiting handler's disc, the presence guard shall complete with Returned.
- [x] **DISC-051**: While a handler is waiting on the presence guard, when the selected drive holds media whose disc identity differs from the waiting handler's disc on two readings taken 5 seconds apart that agree with each other, the presence guard shall complete with Superseded.
- [x] **DISC-052**: When the presence guard completes with Superseded, Disc handlers shall treat the media now in the drive as a newly arrived disc.
- [x] **DISC-053**: While a handler is waiting on the presence guard, when the app begins closing, the presence guard shall complete with Cancelled.
- [x] **DISC-054**: While a handler is waiting on the presence guard and the selected drive is absent or holds no media, the presence guard shall keep waiting with no time limit.
- [x] **DISC-055**: While a handler is waiting on the presence guard and the selected drive is attached and holds media but no disc identity can be read from it, the presence guard shall retry reading the identity every 5 seconds.
- [x] **DISC-056**: If the selected drive has been attached and holding media for 3 continuous minutes without a disc identity being readable while a handler waits on the presence guard, then the presence guard shall complete with Gave up.
- [x] **DISC-057**: While a handler is waiting on the presence guard, Disc handlers shall offer media arriving in the selected drive to the presence guard before treating it as a newly arrived disc.
- [x] **DISC-058**: When the presence guard completes with Gave up while media is in the selected drive, Disc handlers shall then treat that media as a newly arrived disc.
- [x] **DISC-059**: When the selected drive is lost or its media is removed while a handler is processing a disc, including while that handler's reading is paused, Disc handlers shall deliver the event to the handler as a drop so that it waits on the presence guard without first attempting a read.
- [x] **DISC-060**: When a handler resumes reading after any pause, Disc handlers shall confirm that the disc identity read from the selected drive equals the handler's disc before the handler reads, and shall treat a different or unreadable identity as a drop.

## Other identifiers

- [x] **DISC-070**: Disc handlers shall work out the FreeDB / CDDB ID of an audio disc's table of contents, over every track and the last lead-out, as eight lower-case hex digits.
- [x] **DISC-071**: Disc handlers shall work out the AccurateRip ID of a table of contents from its audio tracks, the last lead-out and the FreeDB / CDDB ID, without any request to AccurateRip.
- [x] **DISC-072**: Disc handlers shall work out the CUETools TOC ID from the audio tracks' positions relative to the first, leaving out any data track.
