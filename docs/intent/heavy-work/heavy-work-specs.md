# Heavy work — Specs

Design: `heavy-work-design.md`

Heavy work is a try of Disc repair, an encode job of the rip pipeline, or learning a disc's sound.

## Processor

- [x] **HEAVY-001**: While heavy work runs, the app shall have no more threads computing for it at once, across all jobs, than half the machine's logical processor count, rounded down, with a minimum of one.
- [x] **HEAVY-002**: The app shall run every thread that computes for heavy work at below-normal priority, and shall keep the process at normal priority.
- [x] **HEAVY-003**: While more than one job of heavy work is running on a PC with at least four logical processors, the app shall not hold a job back until a long job beside it ends.

## Memory

- [x] **HEAVY-010**: While the PC has less than 4 GB of physical memory free, the app shall start a job of heavy work only when no other job of heavy work is running.
- [x] **HEAVY-011**: When a job of heavy work waits under HEAVY-010, the app shall start it once the memory is free or the running jobs have ended, and shall neither fail it nor show reading as paused because of the wait.

## Log

- [x] **HEAVY-020**: When a job of heavy work starts and when it ends, the app shall log what the job is and its disc, and on ending how long it took.
- [x] **HEAVY-021**: While heavy work runs, and for 5 minutes after the last job ends or the app asks a tray to open, the app shall log every 10 seconds its share of the whole processor, its share of the graphics card where that can be measured, its memory in use, the PC's free physical memory, and the numbers of heavy-work jobs running and waiting.
