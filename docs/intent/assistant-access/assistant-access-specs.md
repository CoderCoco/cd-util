# Assistant Access — Specs

Design: `assistant-access-design.md`

## Read only

- [x] **ASK-001**: The channel between an assistant and the app shall offer only the questions `status`, `discs`, `disc`, `settings` and `log`, none of which changes the app, its files, its settings or the drive.
- [x] **ASK-002**: If the app is asked anything other than a question in ASK-001, then the app shall refuse it, naming the app's version.
- [x] **ASK-003**: The part of the app that answers shall be given only the latest view and a reader of the log: nothing through which the session, the settings, the files or the drive can be changed.

## Answering

- [x] **ASK-010**: The app shall answer from the latest view Session has handed over, without asking anything of Session's thread or the window's thread and without any drive operation.
- [x] **ASK-011**: Every answer taken from a view shall say when that view was taken.
- [x] **ASK-012**: While Session has handed over no view, the app shall answer `CD Util is starting. Ask again in a moment.`
- [x] **ASK-013**: The app shall answer on a background thread of below-normal priority.
- [x] **ASK-014**: If answering a question fails, then the app shall log the failure, tell the asker, and carry on running and answering.
- [x] **ASK-015**: An answer shall carry no audio, cover picture or microphone input.
- [x] **ASK-016**: A position or length within a track shall be given both in sectors and as minutes and seconds.
- [x] **ASK-017**: Where a list in an answer is longer than 500 entries, the app shall give the first 500 and say how many were left out.

## Questions

- [x] **ASK-020**: When asked `status`, the app shall answer with the app version, the status line and waiting reason, any save-drive message, the drive, the save folder and its space, how many discs are in each list, and the disc in the drive, if any, with each track's state and progress, the current step, the read speed, the time taken and left, the extra reads, whether cleaning is offered or awaited, and any stage under way.
- [x] **ASK-021**: When asked `discs`, the app shall list the finishing, needing-a-name, unfinished, problem and finished discs, each with its identity, name where it has one, date where it has one and, for finished discs, the number of tracks in trouble.
- [x] **ASK-022**: When `discs` is asked for one list, or for names containing some text, the app shall give only those; the text is matched without regard to case.
- [x] **ASK-023**: When asked `disc` for an identity in the drive, the last disc or a finished disc, the app shall answer with every track's state, flagged regions, spots with their ratings, repair, match against other rips, ratings and whether it was said to sound fine, and the disc map.
- [x] **ASK-024**: When asked `disc` for an identity on any list, the app shall include its list entries, with a problem's reason and report path.
- [x] **ASK-025**: When asked `disc` for the disc in the drive, the app shall include its recent read speeds.
- [x] **ASK-026**: If no view holds the identity asked about, then the app shall answer that there is no such disc.
- [x] **ASK-027**: When asked `settings`, the app shall answer with the drive, the save folder, Verify, eject when read, output formats, comparing with other rips, repair, labelling of damaged tracks and the drive retry limit.
- [x] **ASK-028**: When asked `log`, the app shall answer with the most recent log lines, oldest first: 100 unless another number is asked for, never more than 1000, only those containing the text and carrying the disc identity where either is given, looking through at most the last 2 MB of the log.

## The pipe

- [x] **ASK-030**: While it runs as the one instance, the app shall listen on a named pipe whose name holds the account's security identifier, whose access list grants that account and denies network logons.
- [x] **ASK-031**: An app started with a data folder of its own shall listen on a pipe name of its own.
- [x] **ASK-032**: The app shall serve one connection at a time, carrying one question and one answer as single lines of JSON.
- [x] **ASK-033**: If a connection sends no whole question within 5 seconds, or one longer than 64 KB, or does not take its answer within 5 seconds, then the app shall drop it and serve the next.
- [x] **ASK-034**: If the pipe cannot be made, then the app shall log why and run without it.
- [x] **ASK-035**: When the app closes, it shall stop listening.

## The helper

- [x] **ASK-040**: The helper shall handle `initialize`, `ping`, `tools/list` and `tools/call`, ignore notifications, answer any other request with `method not found`, and exit when its input closes.
- [x] **ASK-041**: The helper shall write to standard output only one JSON-RPC message per line.
- [x] **ASK-042**: When initialized, the helper shall answer with protocol version 2025-06-18 if asked for it and otherwise 2025-11-25.
- [x] **ASK-043**: The helper shall list the tools `get_status`, `list_discs`, `get_disc`, `get_settings` and `get_log`, each marked as read-only.
- [x] **ASK-044**: If the app is not running, then the helper shall answer a tool call with `CD Util is not running.` as an ordinary tool answer.
- [x] **ASK-045**: If the app is running but does not answer within 10 seconds, then the helper shall answer `CD Util is running but did not answer.`
- [x] **ASK-046**: The helper shall connect only to a pipe made by its own account.
