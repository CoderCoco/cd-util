# Diagnostics — Specs

Design: `diagnostics-design.md`

## Log

- [x] **DIAG-001**: Diagnostics shall write a plain-text log in the app's local data folder in which every line has a timestamp, a level, the component, the disc identity when there is one, and a message.
- [x] **DIAG-002**: Diagnostics shall log app start and stop with the app version, and the settings in effect.
- [x] **DIAG-003**: Diagnostics shall log every drive and media presence event.
- [x] **DIAG-004**: Diagnostics shall log, for each disc, a summary of its description, its identity, and each handler's claim or refusal with its reason.
- [x] **DIAG-005**: Diagnostics shall log every failed drive operation with its Windows error code, probe result and classification.
- [x] **DIAG-006**: Diagnostics shall log every read retry, disagreement region, unchecked region, unreadable region, drop, return from a drop, and read-speed change.
- [x] **DIAG-007**: Diagnostics shall log each online request's address, outcome and duration, and each naming decision with its reason.
- [x] **DIAG-008**: Diagnostics shall log every library file placed, renamed or retagged, every change of disc or item state, and every pause of reading with its reason.
- [x] **DIAG-009**: Diagnostics shall log every error with its full technical detail.
- [x] **DIAG-010**: Diagnostics shall never write audio data, cover image data, microphone audio, or speech transcripts to the log.
- [x] **DIAG-011**: When the log file reaches 10 MB, Diagnostics shall start a new log file and keep only the five most recent.
- [x] **DIAG-012**: If an error occurs that no component handles, then Diagnostics shall log it with full technical detail and write a problem report for the disc in the drive, if any.
- [x] **DIAG-031**: If an error that no component handles occurs in background work that nothing was waiting for, or while the window or Session is handling an action or event, then the app shall keep running.
- [x] **DIAG-032**: When the app keeps running after an error that no component handled, the app shall show a problem notification reading `Something went wrong. The app is still running; details are in the log.`, at most once a minute.
- [x] **DIAG-033**: If the runtime ends the app because of an error that no component handles, then Diagnostics shall have logged it and written its problem report before the app exits.
- [x] **DIAG-034**: If an error that no component handles occurs before the main window has been shown, then the app shall show a message that it has to close and exit.
- [x] **DIAG-035**: If logging an error that no component handled, or writing its problem report, itself fails, then the app shall keep running as in DIAG-031 and shall not show a message that it has to close.

## Problem reports

- [x] **DIAG-020**: When asked for a problem report, Diagnostics shall write one UTF-8 text file in the app's local data folder, named with the time and the disc identity, or `unknown` when the disc has none.
- [x] **DIAG-021**: A problem report shall contain, in this order: a summary (one-line reason, app version, Windows version, time); drive details; volume information; the table of contents decoded and then as raw bytes; on-disc text decoded and then as raw packs; the file listing; each handler's name, claim and reason; the disc's record entry when one exists; the error with full technical detail when an error triggered the report; and the last 300 log lines that carry that disc's identity or no disc identity, leaving out lines that carry another disc's identity.
- [x] **DIAG-022**: If a part of the disc description could not be gathered, then Diagnostics shall state in that section of the problem report that it could not be gathered and give the error.
- [x] **DIAG-023**: When writing a problem report for a disc that has a record, Diagnostics shall take the disc sections from the disc description stored in the record, so that the report is the same whether or not the disc is in the drive.
- [x] **DIAG-024**: When writing a problem report for a disc that has no identity, Diagnostics shall take the disc sections from the disc description just gathered.
- [x] **DIAG-025**: Diagnostics shall write raw bytes in a problem report as hexadecimal inside delimited blocks that each carry a name and a byte length.
- [x] **DIAG-026**: Diagnostics shall provide a loader that reads a problem report and returns a disc description identical to the one the report was written from.
- [x] **DIAG-027**: Diagnostics shall replace the path of the user's profile folder with `%USERPROFILE%` wherever it appears in a problem report.
- [x] **DIAG-028**: A problem report shall contain no audio data, cover image data, microphone audio or speech transcript.
- [x] **DIAG-030**: A problem report shall include what the app itself recorded about that disc's online lookups (request addresses, outcomes, and the names found), and nothing else obtained from outside the disc and the app.
- [x] **DIAG-029**: When asked to make a report for any disc that has a record, Diagnostics shall write a problem report for it in the same form as an automatically written one.
