---
parent: high-level-design
prefix: HEAVY
---

# Heavy work

## Context and Design Philosophy

A badly damaged disc makes the app repair, encode and learn all at once, on
top of whatever else the person is doing on the PC. The app takes a share of
the machine that leaves the rest of it usable, and leaves a trail in the log
that shows what the app was doing if the PC slows down anyway.

Heavy work is a try of Disc repair, an encode job of the rip pipeline, or
learning a disc's sound for the AI guess. Reading the drive and drawing the
window are not heavy work.

## Processor share

All heavy work shares one set of slots, numbering half the logical processors,
rounded down, and at least one. A thread computes for heavy work only while it
holds a slot. A slot is taken for one piece of computing and handed back, so
that a repair and the encoding of the next disc make progress side by side and
neither waits on the other to finish. A thread waiting on the graphics card or
on a file holds no slot.

Threads holding a slot run below normal priority. The process as a whole keeps
normal priority.

## Memory

Each job of heavy work holds audio in memory, so how many run at once sets how
much is held. While the PC has less than 4 GB of physical memory free, a job
starts only when no other job of heavy work is running. A job already running
carries on. A job that waits this way is not a failure and is not shown as a
pause of reading.

## Graphics card

Disc repair is the only heavy work on the card. How it paces itself is in
`../disc-repair/disc-repair-design.md`.

## Resource log

While heavy work runs, and for 5 minutes after the last job ends or the app
asks a tray to open, the app logs one line every 10 seconds with its share of
the whole processor, its share of the graphics card where that can be measured,
its memory in use, the PC's free physical memory, and how many jobs of heavy
work are running and waiting. Each job's start and end are logged, with what it
was and how long it took.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| How much of the processor | Half, shared by all heavy work | All but one core; a share for each kind of work | Shares for each kind add up to the whole processor when they overlap. |
| Where low priority applies | The threads doing heavy work | The whole process | The window and the reading stay as quick as they are. |
| Keeping memory in bounds | Start fewer jobs while the PC is short | A hard cap on the process | A hard cap makes a job fail partway. |
| What the log records | The app's own use and the PC's free memory | Every program's use | Listing other programs is not the app's business, and costs time while the PC is busy. |

## Open Questions & Future Decisions

### Deferred
1. A setting for how much of the PC heavy work may take.

## References

- `docs/high-level-design.md`
- `docs/intent/disc-repair/disc-repair-design.md`
- `docs/intent/rip-pipeline/rip-pipeline-design.md`
- `docs/intent/diagnostics/diagnostics-design.md`
