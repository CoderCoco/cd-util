---
parent: high-level-design
prefix: DIAG
---

# Diagnostics

## Context and Design Philosophy

The discs being fed to the app are old, varied and partly unknown. When one
defeats it, the person's only recourse is to hand the problem to a developer.
Diagnostics exists to make that handover a single file that contains enough to
reproduce the disc in a test, with no need to ship the disc itself.

Two artefacts serve that: a running log of what the app did, and a problem
report for one disc.

## The log

A plain-text log in the app's local data folder under `logs\`. Each line has a
timestamp, a level, the component, the disc identity when there is one, and a
message. App start and stop are logged when Session asks, with the settings in
effect given at start; Diagnostics adds the app version itself.

Logged at minimum: app start and stop with version; settings in effect; every
drive and media event; each disc's description summary, identity, and each
handler's claim or refusal; record state changes; every read failure with its
Windows error code, probe result and classification; every retry, disagreement
and unreadable region; every drop and return; speed changes; each online request
(address, outcome, duration) and its result summary; naming decisions and why;
every file placed, renamed or retagged; every pause and its reason; every error
with full technical detail.

Not logged: audio data, cover image data, microphone audio or transcripts.

The log rolls over at 10 MB and keeps the five most recent files.

An error that nothing handles is logged with full detail before the app exits,
and a problem report is written for the disc in the drive, if any.

## Errors nothing handled

An error no component handled is always logged in full, with a problem report
for the disc in the drive. Whether the app then stops depends on where the
error came from. An error in background work that nothing was waiting for, or
in handling something the person did in the window or something Session was doing, does not stop the app: the
stack of discs matters more than one failed action, and the person is shown a
problem notification saying something went wrong and where the details are. Only
an error the runtime itself treats as fatal ends the app.

## Problem reports

A problem report is one UTF-8 text file in the app's local data folder under
`reports\`, named with the time and the disc identity (or `unknown`).

It is written automatically whenever a disc is listed as a problem, and on
request for any disc the app has a record of. The disc sections come from the
description stored in the disc's record, so a report is the same whether or not
the disc is still in the drive. A disc with no identity has no record; its
report is written from the description just gathered.

### Contents, in order

1. **Summary.** The one-line reason; app version; Windows version; time.
2. **Drive.** Vendor, product, firmware, letter.
3. **Volume.** File system, label, serial, size; or "no volume".
4. **Table of contents.** Decoded: sessions, and for every track its number,
   session, type, start, length. Then the raw bytes.
5. **On-disc text.** Decoded, then the raw packs; or "none".
6. **File listing.** Path, size, type for each entry, up to the description's
   cap, with the count omitted.
7. **Handlers.** Each handler's name, whether it claimed the disc, and its
   reason.
8. **Record.** The disc's record entry, when one exists.
9. **Error.** Message and full technical detail of what failed, when the report
   was triggered by an error.
10. **Recent log.** The last 300 log lines that carry this disc's identity or
    none; lines about other discs are left out.

When the description could not gather a part, that section says so and gives the
error.

### Raw data is loadable

Raw bytes are written as hexadecimal inside clearly delimited blocks with a
name and a length. A loader in the test support code reads a report back into a
disc description identical to the one that produced it. A failed disc thereby
becomes a test fixture.

### Privacy

The path to the user's profile folder is replaced with `%USERPROFILE%` wherever
it appears. A report contains no audio, cover image, microphone audio or speech
transcript. Of what came from outside the disc and the app, it contains only
what the app itself recorded about that disc's online lookups: the request
addresses, their outcomes and the names found, which are needed to diagnose a
wrong or missing name.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Report form | One text file | A zip of several files; a binary dump | A text file can be opened, read and pasted into a conversation as it is. |
| Raw bytes alongside decoded | Both | Decoded only | A decoding mistake is one of the things a report must be able to reveal. |
| When written | Automatically on every problem disc | Only on request | The person should not need to know a report is wanted before the disc has left the drive. |
| Loadable back into tests | Yes, by a shipped loader | Reports for reading only | Turns each failure into a permanent regression test without the physical disc. |
| Log retention | 10 MB × 5 files | Unbounded; per-day files | Bounded disk use; enough history to cover a long ripping session. |
| Disc file names in reports | Included | Redacted | File names are how an audio-file disc is understood; they come from the disc, not the computer. |

## Open Questions & Future Decisions

### Deferred
1. Capturing a short stretch of raw sector data from a problem disc for
   deeper analysis.

## References

- `docs/high-level-design.md`
- `docs/intent/disc-handlers/disc-handlers-design.md` (disc description)
