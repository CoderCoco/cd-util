# Giving up sooner on spots that stall the drive

**Status: decided.** The requirements are RIP-266..271, NAME-147, SES-341 and
UI-596. Skipping by angle is a later step and has none.

## Intent

A section that stalls the drive is tried only a few times, and given up where it
stalls for too long. This spares the drive and the person's time at the places
least likely to give anything back. A given-up part can be asked for again by
hand, by someone who wants it enough to spend the time.

A **stall** here is a read the drive does not answer within the 30 seconds the
app allows, or an unreadable answer that took 10 seconds or more. At 30 seconds
the app abandons the request and checks the drive's health: a healthy drive makes
it an unreadable answer, about 31 to 40 seconds after the read was asked for; an
unhealthy one makes it a drop, at about 43 seconds. Stopping the wait is all the
app can do. It has no way to end the drive's own work on the sectors.

## The limits

In the rounds, where spots are read again one by one:

| Limit | What is given up |
|---|---|
| A spot has stalled twice, whether or not reads succeeded in between | That spot |
| Three stalls lie within 3 seconds of audio | Every unsettled spot of the track from 1 second before the first of them to 1 second after the chunk of the last: 2 to 5 seconds of audio |

A given-up spot keeps the best audio already read of it: the vote where it has
three reads or more, the stored copy otherwise. A spot that has not stalled and
lies outside any given-up patch is read as usual. The first and second reads keep
their own rule, which skips ahead after two slow failures in a row.

## What the logs show

The figures rest on one disc (disc ID beginning `0I9wGH`), mainly track 10, on
one drive, from a reading the person ended early.

| Measure | Value |
|---|---|
| Stalls | 36, at 22 places |
| Time waiting on them | 22 minutes, of the 42 between the first and the end of the reading |
| Shortest and longest | 31 s and 43 s |
| Places that stalled once, twice, three times | 10, 10, 2 |
| Track 10 places given up, skipped after drops, voted | 9, 2, 10 |

The places lie close together, all but one within about 8 seconds of audio, so the
patch limit is what saves the time: few spots stall more than twice.

## What the person sees

- The track is flagged, and its given-up parts are sections that can be played and
  rated. The Problems list shows the track.
- Audio passed over after stalls or drops counts toward the damage label, whether
  it is silent or kept from an earlier read.
- An open track row on the Finished card offers `Deep read the given-up parts`
  while the track has such a part and is saved as FLAC. It needs the disc in the
  drive.

## The deep read

Only the given-up parts are read, starting from the saved audio. The patch limit
does not apply, and a spot is given up only after eight stalls of its own, so the
read goes past where the first one stopped. Repeated drops do not skip it. The new
audio is kept only where less of the track is left flagged; otherwise the files
stay as they were.

**Try again** and **Read this track again** read under the ordinary limits.

## What a repair can still do

A given-up spot is flagged, so the disc is one a repair can be tried on, both as
the reading goes and afterwards with **Try repair again**, which needs no disc.

- A repair mends wrong audio, not flagged audio. A given-up spot that kept an
  earlier read is usually wrong only here and there, which is what repair mends
  best.
- Repair mends at most about one second of continuous silence, so a longer
  given-up stretch that was never read cannot be repaired.

## Later: skipping by angle

A scratch can cross many turns of the disc at one angle, so a spot at the angle of
a known one, inside or outside it, is a likely stall. Telling the angle of a
sector needs the exact sectors that differ, since a turn is only 9 to 16 sectors.
The log records them, but no scratched disc has been read with that logging yet.
This waits until real data shows that the angles line up.

## Decisions

| Decision | Chosen | Instead of | Why |
|---|---|---|---|
| Stalls one spot gets | Two | One; three or more | One stall may be chance. |
| Size of a patch | 2 to 5 seconds of audio, after three stalls within 3 seconds | 10 seconds of reach | The person wants to give up no more than that. |
| The 30-second wait | Kept | Shortening it after a first stall | Nothing measured says what abandoning a read sooner does to the drive. A spot ends at its second stall rather than its first. |
| Reading again by hand | Under the same limits | Lifting them | The limits act only on stalls, so a cleaned disc that no longer stalls is read in full. |
| Getting past the limits | A deep read of the given-up parts alone | Reading the whole track without limits | The rest of the track is already saved, and the whole-track read would stall at every other place too. |
