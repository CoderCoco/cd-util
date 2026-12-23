# Drive Access — Specs

Design: `drive-access-design.md`

## Drives and identity

- [x] **DRIVE-001**: Drive access shall list every optical drive Windows reports, giving for each its drive letter, vendor, product, firmware revision, drive key, and whether media is present.
- [x] **DRIVE-002**: Drive access shall set an optical drive's drive key to the device serial number when the device reports one, and otherwise to its vendor and product strings combined.
- [x] **DRIVE-003**: If two attached optical drives have the same drive key, then Drive access shall report both under that same key, and a caller selecting a drive by key shall be given the one whose drive letter matches the letter the caller last knew.
- [x] **DRIVE-004**: When an optical drive reappears under a different drive letter than before, Drive access shall report it with the same drive key as before.
- [x] **DRIVE-005**: If two attached optical drives have the same drive key and neither has the drive letter the caller last knew, or the caller knows no letter, then Drive access shall give the caller neither and report the selected drive as not attached.

## Presence events

- [x] **DRIVE-010**: When an optical drive becomes attached, Drive access shall raise `DriveArrived` with its drive key and letter.
- [x] **DRIVE-011**: When an optical drive stops being attached, Drive access shall raise `DriveLost` with its drive key and the drive letter it last had.
- [x] **DRIVE-047**: Drive access shall include the drive letter, together with the drive key, in every media arrival and media removal event.
- [x] **DRIVE-012**: When an attached optical drive begins reporting that it holds a disc, Drive access shall raise `MediaArrived`, whether or not the disc's table of contents can be read.
- [x] **DRIVE-013**: When an attached optical drive stops reporting that it holds a disc while remaining attached, Drive access shall raise `MediaRemoved`.
- [x] **DRIVE-014**: When an optical drive that holds a disc stops being attached, Drive access shall raise `DriveLost` and shall not raise `MediaRemoved`.
- [x] **DRIVE-015**: When an optical drive becomes attached already holding a disc, Drive access shall raise `DriveArrived` followed by `MediaArrived`.
- [x] **DRIVE-016**: Drive access shall compare actual drive and media state with the last reported state every 2 seconds and raise any presence event that Windows device-change messages did not deliver.
- [x] **DRIVE-017**: Drive access shall raise each presence event at most once per actual transition, whether the transition was detected by a device-change message, the 2-second poll, or both.
- [x] **DRIVE-050**: When an attached optical drive's letter changes without the drive having been seen to leave, Drive access shall raise no presence event.

## Operations

- [x] **DRIVE-020**: When asked for the table of contents, Drive access shall return, for every session, its number, first track, last track and lead-out position; for every track its number, session, audio-or-data type, start sector and length in sectors; and the raw bytes the drive returned.
- [x] **DRIVE-021**: When asked for on-disc text, Drive access shall return the raw CD-Text packs undecoded, or an explicit "none" when the disc has no CD-Text.
- [x] **DRIVE-022**: When asked to read audio sectors, Drive access shall return exactly 2352 bytes per requested sector in the order stored on the disc.
- [x] **DRIVE-023**: When asked to read more than 26 audio sectors in one call, Drive access shall issue device requests of at most 26 sectors each and return the concatenated result.
- [x] **DRIVE-024**: When asked to set the read speed, Drive access shall report whether the drive accepted the requested speed.
- [x] **DRIVE-051**: When asked for the maximum read speed, Drive access shall report the fastest read speed the drive states for the loaded disc, in kilobytes per second.
- [x] **DRIVE-052**: If the drive does not answer the maximum read speed question or states a speed of zero, then Drive access shall report that the maximum is not known, without reporting a failure.
- [x] **DRIVE-053**: When asked for a drive's best read speed, Drive access shall report the maximum read speed stated in the drive's capabilities record (MMC mode page 2Ah), in kilobytes per second, whether or not a disc is loaded.
- [x] **DRIVE-054**: If the capabilities question is refused by Windows or by the drive, is not answered, or states a speed of zero, then Drive access shall report that the drive's best read speed is not known, without reporting a failure, and shall log why.
- [x] **DRIVE-055**: Drive access shall use SCSI pass-through only for the capabilities question and for reading and setting the read error recovery page (MMC mode page 01h), and shall send no other command by that route.
- [x] **DRIVE-056**: When a request to the drive is cancelled or the drive's handle is closed, Drive access shall not hold the caller until the drive responds.
- [x] **DRIVE-025**: When asked to eject, Drive access shall request that the drive open its tray and report success or failure.
- [x] **DRIVE-026**: When asked for volume information, Drive access shall return the file system name, label, serial number and total size as Windows reports them, or an explicit "no volume" when Windows mounts none.
- [x] **DRIVE-027**: When asked to list files, Drive access shall return the relative path, written with backslashes, and the size of every file and folder on the mounted volume, a folder's size being 0.
- [x] **DRIVE-028**: When asked to read part of a file on the mounted volume, Drive access shall return the requested bytes.
- [x] **DRIVE-029**: When asked to check drive health, Drive access shall attempt to read the table of contents and report success or failure.
- [x] **DRIVE-030**: If a device request for an audio or file read has not completed within 30 seconds, then Drive access shall cancel it and treat it as a failed read.
- [x] **DRIVE-031**: If a device request for anything other than an audio or file read has not completed within 10 seconds, then Drive access shall cancel it and treat it as a failed operation.
- [x] **DRIVE-032**: If the device handle from a previous operation is no longer valid, then Drive access shall open the drive again before performing the requested operation.

## Failure classification

- [x] **DRIVE-040**: If any operation fails and the drive is no longer attached, then Drive access shall classify the failure as `DriveGone`.
- [x] **DRIVE-041**: If any operation fails and the drive is attached but reports no disc, then Drive access shall classify the failure as `MediaGone`.
- [x] **DRIVE-042**: If any operation fails, the drive is attached and reports a disc, and a drive health check then fails, then Drive access shall classify the failure as `Unresponsive`.
- [x] **DRIVE-043**: If an audio or file read fails, the drive is attached and reports a disc, and a drive health check then succeeds, then Drive access shall classify the failure as `Unreadable`.
- [x] **DRIVE-044**: If an operation other than an audio or file read fails, the drive is attached and reports a disc, and a drive health check then succeeds, then Drive access shall classify the failure as `Failed`.
- [x] **DRIVE-045**: Drive access shall classify a failed operation from the drive's state probed immediately after the failure, and shall not classify it from the Windows error code.
- [x] **DRIVE-046**: Drive access shall attach the original Windows error code and the probe result to every reported failure.
- [x] **DRIVE-048**: Drive access shall give a failure caused by a request timing out the Windows error code 121.
- [x] **DRIVE-049**: Drive access shall give the failure of an operation on a drive that is not attached the Windows error code 1167.

## Drive read retries

- [x] **DRIVE-057**: When asked to limit a drive's read retries to a count, and the drive holds a higher read retry count that it says can be changed, Drive access shall set the count in the drive's read error recovery page to that count.
- [x] **DRIVE-058**: If a drive's read retry count is already no higher than the count asked for, then Drive access shall not write the page, and shall report that the limit is not of its making, except as DRIVE-061 and DRIVE-062 say.
- [x] **DRIVE-059**: When writing the read error recovery page, Drive access shall change no value in it but the read retry count, and shall not have the drive save the page.
- [x] **DRIVE-060**: If the drive or Windows refuses to read or set the page, or the drive says the count cannot be changed, or it holds a higher count after being set, then Drive access shall report that the limit is not in force, without reporting a failure, and shall log why.
- [x] **DRIVE-061**: When a drive holds exactly the count asked for, Drive access has no earlier count for it, and the drive's default read retry count is higher, Drive access shall report the limit in force and take the default as the count to give back.
- [x] **DRIVE-062**: When asked to limit a drive it has already limited, Drive access shall keep the first count as the one to give back, and shall set the limit again if the drive no longer holds it.
- [x] **DRIVE-063**: When asked to restore a limited drive's read retries, Drive access shall give the drive the read error recovery page it had before the limit, and shall send a drive it has not limited nothing.
- [x] **DRIVE-064**: When the app closes, Drive access shall restore the read retries of every drive it still has limited.

## Disc codes

- [x] **DRIVE-070**: When asked for a disc's codes, Drive access shall read the media catalog number and the ISRC of the track named, giving for each the value, or that the disc carries none.
- [x] **DRIVE-071**: If a request for a code fails or the drive is not attached, then Drive access shall give that code as unanswered, report no drive failure and make no probe.
- [x] **DRIVE-072**: If a request for a code has not completed after 10 seconds, then Drive access shall cancel it and give the code as unanswered, and after a media catalog number that timed out shall not ask for the ISRC.
- [x] **DRIVE-073**: Drive access shall take a media catalog number only when the drive marks it valid and it is 13 digits not all zero, and an ISRC only when marked valid and it is two letters, three letters or digits and seven digits.
