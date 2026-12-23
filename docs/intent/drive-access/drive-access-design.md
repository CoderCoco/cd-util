---
parent: high-level-design
prefix: DRIVE
---

# Drive Access

## Context and Design Philosophy

Drive access is the only component that talks to the optical drive. Everything
above it sees a small interface that a test can replace with a fake, including a
fake that vanishes mid-read. Its two jobs are to expose what the drive can do in
plain operations, and to say truthfully *why* an operation failed, because the
rest of the app treats "the drive is gone", "the disc is gone" and "this spot is
unreadable" completely differently.

It interprets nothing about the music. It returns bytes and structures; deciding
what kind of disc this is belongs to Disc handlers.

## Drives and identity

`ListDrives()` returns every optical drive Windows reports, each with:

- current drive letter;
- vendor, product and firmware revision strings (from the storage device
  descriptor);
- a **drive key**: the device's serial number when it reports one, otherwise
  vendor + product. The drive key, not the letter, is what settings remember,
  because a USB drive can come back under a different letter;
- whether media is present.

When two attached drives share a drive key (identical models with no serial),
both keep that key and the letter the caller last knew breaks the tie. If
neither has that letter, or the caller knows none, the two cannot be told apart, and the selected drive is
reported as not attached rather than guessed at; the person picks again in
setup.

## Presence events

Drive access raises four events:

| Event | Meaning |
|---|---|
| `DriveArrived(driveKey, letter)` | An optical drive appeared. |
| `DriveLost(driveKey)` | An optical drive disappeared. Like the media events, it also carries the drive letter, so two drives sharing a key can be told apart. |
| `MediaArrived(driveKey)` | Media became readable in a present drive. |
| `MediaRemoved(driveKey)` | Media left a present drive (tray opened). |

Events come from Windows device-change messages (volume arrival/removal and
CD-ROM device interface arrival/removal). A poll every 2 seconds compares actual
state with the last reported state and raises any event the messages missed.
Events for the same transition are never raised twice. A drive whose letter
changes without being seen to leave raises no event.

A drive that disappears with media in it raises `DriveLost` only, not
`MediaRemoved`. When it returns with media, it raises `DriveArrived` then
`MediaArrived`.

`MediaArrived` means the drive reports that it holds a disc. It does not mean
the disc can be read: a disc whose table of contents never reads still raises
`MediaArrived`.

## Operations

All operations target a drive by drive key and open the device fresh if the
previous handle is stale.

| Operation | Returns |
|---|---|
| `ReadToc()` | Full table of contents: each session with its number, first and last track and lead-out; for each track its number, session, audio/data flag, start and length in sectors; lead-out position. Also the raw bytes returned by the drive. |
| `ReadCdText()` | Raw CD-Text packs, or "none". Decoding is not done here. |
| `ReadAudio(startSector, count)` | `count` × 2352 bytes of raw audio (16-bit little-endian stereo, 44.1 kHz), as stored on the disc. |
| `SetSpeed(kbPerSec)` | Requests a read speed; reports whether the drive accepted. |
| `Eject()` | Opens the tray. |
| `LimitReadRetries(count)` | Holds the drive's own retries of a bad sector down; reports whether the limit is in force. |
| `RestoreReadRetries()` | Gives the drive back the retry count it had. |
| `VolumeInfo()` | File system name, label, serial number, total size, as Windows reports them; absent when Windows mounts no volume. |
| `ListFiles()` | Every file and folder on the mounted volume: relative path and size (0 for a folder). |
| `ReadFile(path, offset, count)` | Bytes of a file on the mounted volume. |
| `CheckHealth()` | Whether the drive currently answers: reads the table of contents and reports success or failure. |

`ListFiles` and `ReadFile` use the ordinary file system underneath. They are
part of this component so that a failed file read is classified by the same
rules as a failed audio read.

`ReadAudio` requests at most 26 sectors per call (under 64 KB), the largest
transfer that every USB bridge handles reliably. Callers may ask for more; the
component splits the request.

Every device request has a timeout (30 seconds for reads, 10 for the rest). A
damaged disc can make a drive hang inside a request; when the timeout passes the
request is cancelled and treated as a failure of the operation, carrying Windows
error 121.

No drive-level read-offset correction or C2 error pointers are used, and audio
is never read by SCSI pass-through.

## Failure classification

A failed operation is never classified from its Windows error code alone,
because drives and USB bridges report the same situation with different codes.
After any failure the component probes the drive and classifies by what it
finds:

| Probe result | Classification |
|---|---|
| Drive no longer listed | `DriveGone` |
| Drive listed, no media | `MediaGone` |
| Drive listed, media present, `CheckHealth` fails | `Unresponsive` |
| Drive listed, media present, `CheckHealth` succeeds | `Unreadable` for reads (this spot could not be read, or the request timed out); `Failed` for other operations |

The probe runs immediately after the failure. The health check is what
separates a damaged spot from a drive that is still listed but is mid-reset or
hung: a healthy drive answers it at once from memory, and a drive in trouble
does not.

The original Windows error code and the probe result are attached to every
failure for the log. An operation on a drive that is not attached carries error
1167.

`DriveGone`, `MediaGone` and `Unresponsive` are the three forms of a drop.
`Unreadable` is the only classification that says something about the disc
surface.

## The drive's own read retries

A drive that meets a sector it cannot read retries it by itself before it answers, which can take a minute, and nothing sent to it meanwhile stops it. How often it tries is the read retry count in its read error recovery page (MMC mode page 01h). Drive access can lower that count and give it back.

Only the count changes, and only downwards. The page's other bits stay as the drive has them: some of them let a drive make audio up rather than spend time correcting it. The page is set without saving, so the drive's stored settings are never touched and a power cycle undoes it. The count the drive had is remembered until it has been given back, and after every write the page is read again, because a drive may accept a write and ignore it.

A drive that does not answer, says the count cannot be changed, refuses the write or ignores it is used exactly as it is. A run that ends without giving the count back leaves the drive low until it loses power; the next run that limits it finds the count at its own limit with a higher default, and gives the default back.

Like the capabilities question, this goes by SCSI pass-through, which some USB bridges and Windows accounts refuse; a refusal is logged and costs nothing.

## Maximum read speed

Drive access can ask a drive for the fastest speed at which it reads the disc now loaded, in kilobytes per second. The answer is the drive's own claim. A drive that does not answer the question, or answers zero, has no known maximum; that is an ordinary outcome and not a failure of the disc.

## The drive's best read speed

Separately from what a drive will do with the disc now loaded, Drive access can ask a drive what it is capable of at best: the maximum read speed in its capabilities record (MMC mode page 2Ah), which does not depend on the disc. Windows offers no CD-ROM control code for this, so this one question goes by SCSI pass-through, as a read-only MODE SENSE. Pass-through may be refused without administrator rights and some USB bridges mangle it; either way the answer is simply not known, the reason is logged, and nothing else is affected. Audio is never read by pass-through.

## Disc codes

A disc may carry a barcode (the media catalog number) and each track an ISRC,
read with READ SUB-CHANNEL through `IOCTL_CDROM_READ_Q_CHANNEL`. They are extra
information: a drive that refuses or does not answer leaves them unknown. Such a
request is not classified as a drive failure and starts no probe. It has the
timeout of any request that is not a read; after a barcode request that times
out, the ISRC is not asked for. A code counts only when the drive marks it valid
and it has the right form.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| How the drive's best read speed is asked | SCSI pass-through MODE SENSE of page 2Ah, for this question only | Leave it out; a table of known drive models | The capabilities record is the only place a drive states its best speed, and no CD-ROM control code returns it. A failure costs nothing: the figure is just absent. A model table would go stale and miss most drives. |
| How the drive is kept from retrying a bad spot at length | Lower the read retry count of mode page 01h | Cancel or time out the request; reset the drive; read with streaming or the read-continuous bit; read audio by pass-through with a short timeout | A drive mostly ignores a cancel until it has finished. A reset, which a pass-through timeout causes, can drop the disc. Streaming and read-continuous return made-up audio without saying so. The retry count is the one setting that asks the drive to give up sooner and still tell the truth. |
| How audio is read | Windows CD-ROM device control (`IOCTL_CDROM_RAW_READ`, `IOCTL_CDROM_READ_TOC_EX`) | SCSI pass-through with READ CD commands | The CD-ROM control codes need no administrator rights and work across USB bridges. Pass-through adds C2 error pointers, but support is inconsistent across drives and double-reading already covers hidden errors. |
| Classifying failures | Probe drive state after the failure | Map Windows error codes to causes | The same removal shows up as "not ready", "device not connected", "I/O device error" or a timeout depending on the bridge. Probing gives one answer regardless. |
| Remembering the drive | Drive key (serial, else vendor + product) | Drive letter | Letters change when a USB drive reconnects; resume must still find the drive. |
| Detecting inserts | Device-change messages plus a 2-second poll | Messages only; poll only | Messages are immediate but can be missed during USB resets; the poll guarantees eventual correctness. |
| Read-offset correction | Not applied | Per-drive offset table | Offsets matter only for matching rips against external checksum databases, which is out of scope. |
| Tray locking during a rip | Not locked | Lock the tray while reading | Pulling a disc mid-rip is a supported, resumable action; locking would make a hung drive harder to recover. |

## Open Questions & Future Decisions

### Deferred
1. Which speeds to request when slowing down, since drives accept only certain
   values and report acceptance unreliably.

## References

- `docs/high-level-design.md`
- Windows CD-ROM I/O control codes: https://learn.microsoft.com/windows-hardware/drivers/ddi/ntddcdrm/
