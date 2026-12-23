# Handoff

A Windows app that rips audio CDs as they are inserted, built for a large stack
of scratched discs. This note is for whoever continues the work. Everything
described here is committed on `main`; start a worktree from `main` and nothing
needs carrying over by hand.

Read `AGENTS.md` first. The project follows linked-intent development: the
design docs under `docs/` are the source of truth, and every change goes
HLD → LLD → EARS specs → tests first → code, with the person approving each
design before it is built.

## State at handoff

- Core tests: 2018 passed. App tests: 195 passed, 2 skipped (the two skips are
  long-standing).
- Every spec line is `[x]` except `UI-085` (open: clicking a notification after
  the app has closed) and `REC-006` (deferred).
- Nothing built in the last several batches has been run on the person's real
  drive, microphone, save drive or against the real online services. Tests use
  fakes throughout.

## Build and test

The person usually has the app running, which locks `src/CdUtil.App/bin`.
Build the app tests to a scratch folder instead, and never stop a process you
did not start.

```powershell
dotnet build tests\CdUtil.Tests -nologo -v q
dotnet test tests\CdUtil.Tests --no-build -nologo
dotnet build tests\CdUtil.App.Tests -nologo -v q -o <scratch>\appbuild
dotnet test <scratch>\appbuild\CdUtil.App.Tests.dll
```

The core suite takes about four minutes; it is slow, not hung.
`Naming.BusyAnswerTests` has failed once under load and passed on re-run.

Setting `CDUTIL_RENDER_DIR` to a folder makes the app tests write PNG pictures
of each view there (`tests/CdUtil.App.Tests/Views/ViewRenderTests.cs`). Look at
them after any view change; they are the only check on layout.

Run the app: `dotnet run --project src\CdUtil.App`. Its log is
`%LOCALAPPDATA%\CdUtil\logs\cdutil.log`; disc records are under
`%LOCALAPPDATA%\CdUtil\discs`.

## Working rules the person has set

- No new third-party packages; the app is self-contained.
- Commit and push only when asked. Work goes directly on `main` unless the
  person says otherwise.
- Never touch the real optical drive (F:) or the save drive (I:) in a trial
  unless the person is driving it.
- Requests to outside services carry only the user agent
  `CdUtil/<version> ( https://github.com/CoderCoco/cd-util )` and nothing about
  the person or machine. Make no real request to an outside service without
  the person asking for it.
- Tests wait only through the fake clock (`IClock`), never real time.
- A new interface member never gets a default body; implement it in
  `src/CdUtil.App/Composition/Forwarding.cs` and in every fake.
- Docs are written as current intent, with no narration of how they changed.
  Deleted spec IDs are not reused (so far: COPY-042, REC-018, SES-054, UI-105,
  UI-089 to UI-091, UI-093, UI-099 to UI-104, UI-106, UI-107, UI-109, UI-110, UI-137,
  UI-138, UI-139, UI-144, UI-145, UI-151, UI-188, UI-218, UI-219, UI-267,
  UI-273, UI-297, UI-298, UI-299, UI-498, UI-499).
- Explain things to the person in plain words; they follow the app, not the
  code.

## Next piece of work: repair from the CUETools Database

Approved by the person, not yet designed in the docs or built.

Stage one, built: `docs/intent/rip-check/` (prefix CHECK). One lookup per disc
by track layout; each track gets a verdict (matches N rips, differs, cannot be
compared); a track matching 2 or more rips after its first read skips its
second read. Verification only.

Stage two, to design and build:

1. When the check finds a trouble spot, do not start the slow re-reads; set
   the spot aside and carry on.
2. When every track has been read, fetch the disc's repair data (CTDB's
   Reed-Solomon parity, about 180 KB) and try to repair tracks that differ.
3. A repair counts only if the repaired audio's checksum then equals the
   database's; otherwise it is discarded.
4. If repair fails or the disc is not in the database, go back and do the
   local re-reads and voting on the spots set aside.
5. Show per track how many rips it now matches and how much was changed
   (samples changed, places, share identical to what was read), give repaired
   spots their own colour on the ring and disc map, and offer two clips for
   each: as read, and repaired.
6. A setting turns repair off. The person raised copyright as a concern:
   repaired samples are computed from data derived from other people's rips,
   not read from their own disc.

Before designing stage two:

- **Prove stage one on a real disc.** The checksum window's end
  (`CHECK-008`), the reply format and the sector numbering in the request were
  taken from the CUETools source and one sample reply, not from a
  specification. A clean, popular disc on which every track matches settles
  them. A wrong assumption shows as tracks never matching, not as false
  results. Do not build repair on unproven checksums.
- Stage one's design says repair data is never fetched (`CHECK-003`, and the
  Decisions table). Stage two changes that intent; update the docs, and the
  HLD non-goal "Recovering audio a drive cannot physically read, beyond
  retries and slower reading", as part of the design.
- The repair maths must match CUETools exactly (`CDRepair.cs` in
  https://github.com/gchudov/cuetools.net, LGPL: reimplement, do not copy).
- AccurateRip is deliberately not used: its owner requires prior agreement for
  any program to query it.

## Questions waiting for the person

- **Rip check at app start.** A disc that was fully read but has verdicts
  missing is looked up when the app starts, and records saved before the
  setting existed load with comparing on. So an old disc with leftover working
  audio would send a lookup without a disc being inserted. Is that wanted?
- **A flagged track that matches other rips** shows as verified on its row,
  but the ring colours, the "need checking" counts and "Try those again" still
  treat it as flagged. Should those follow?
- **Verify off:** a hard-to-read spot stays "check pending" for good, since no
  check runs.
- **"Read this track again" on a finished disc** uses the Verify setting and
  formats the disc was first ripped with, not the current ones. The person was
  told and has not objected.

## Not yet tried for real

Worth a pass with the person and a real disc, roughly in order of risk:

1. Rip check: the first real lookup, and whether a clean disc's tracks match.
2. Spot playback: whether the sound at a position is the sound from that
   position, especially in MP3. Only start and stop times were checked, with
   silent files.
3. Read speed levels (drive's own → 8x → 4x, stepping up after 30 clean
   seconds): whether the drive's speed changes cost more than they save.
4. "Read this track again" from start to finish, including replacing files.
5. Disc map: wheel zoom, drag, click-versus-drag, and the once-a-second
   refresh during a rip.
6. Naming question: microphone stages, search progress, and the wording once
   the lookup site answers again.
7. Start over while the drive is stuck on a bad spot. The fix (cancels moved
   off the window's thread, `DRIVE-056`) was confirmed once by the person.

## Known rough edges

- The Finished list re-checks any saved file that is missing on every refresh;
  with many discs and the save drive unplugged it may be slow. Unmeasured.
- Voted, not-checked and silence spots appear on the ring and map when their
  track finishes, not as they happen.
- Track numbers on the disc map can overlap for short tracks at the outer edge.
- If the app restarts during a track's check, spots already checked show as
  pending again until the track finishes.
- A text search for a name can take a long time while the lookup site is
  failing; each attempt is spaced out.
- Closing the disc map does not stop a clip that is playing.
- A damaged saved file gives Windows' own message when played
  ("Cannot find the media file").
- Message boxes are still the classic Windows style.

## Spec lines without a citing test or code annotation

Long-standing, plus a few from the last batches. None is a known defect.

- No test cites: DIAG-010, NAME-092, REC-006, SPEECH-016, SPEECH-025, UI-108,
  UI-174.
- No code cites: NAME-006, NAME-092, REC-006, REC-041, REC-042, REC-048,
  REC-049, REC-050, REC-051, RIP-138, SES-065, SES-071, SES-195, SPEECH-025,
  UI-108, UI-174.

SPEECH-025 and UI-174 are built and tested under `UI-163`'s annotation; the
record lines (REC-048..051) are built and tested, with the annotation missing
from the code side only.

## Ideas mentioned, not asked for

- A "listen before replacing" step for "Read this track again".
- Asking AccurateRip's owner for access.
