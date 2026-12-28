# Giving up sooner on spots that stall the drive

**Status: being designed.** Nothing here is a requirement yet: there are no
specs, tests or code for it, and the questions at the end are open.

## Intent

A section that stalls the drive is tried only a few times, and given up where it
stalls for too long. This spares the drive and the person's time at the places
least likely to give anything back.

A **stall** here is a read the drive does not answer within the 30 seconds the
app allows. The app then abandons the request and checks the drive's health. A
healthy drive makes it an unreadable answer, about 31 to 40 seconds after the
read was asked for; an unhealthy one makes it a drop, at about 43 seconds.

## How it works today

- A spot whose read in the rounds drops the drive, or fails after 10 seconds or
  more, is set aside. It waits until every other spot is finished, then has its
  turns with the other set-aside spots, within the same 8 rounds as any spot.
- A slow unreadable answer leaves the spot one more attempt. If that fails too,
  the spot is given up. A successful read in between clears this, so the spot
  goes on being read.
- A drop does not count as that failure. Repeated drops in one 10-second stretch
  of the disc skip the spot, and any further drop soon after skips twice as far.
- In the first and second reads, two chunks in a row given up after slow
  failures skip the next second of audio, doubling up to 30 seconds. The rounds
  have no such skip: each spot of a damaged stretch is tried, and stalls, by
  itself.

## What the logs show

The logs record how long a failed read took only for the most recent reading, so
this rests on one disc (disc ID beginning `0I9wGH`), mainly track 10, on one
drive, from a reading the person ended early.

| Measure | Value |
|---|---|
| Stalls | 36, at 22 places |
| Time waiting on them | 22 minutes, of the 42 between the first and the end of the reading |
| Shortest and longest | 31 s and 43 s |
| Places that stalled once, twice, three times | 10, 10, 2 |
| Track 10 places given up, skipped after drops, voted | 9, 2, 10 |

- The places lie close together: all but one within about 8 seconds of audio.
- No failed read came back between 1 and 30 seconds. A stall is the app's own
  time limit running out, so the log cannot say how long the drive would have
  gone on, or whether it would have delivered.
- A place that stalled could still give audio on another read: the voted places
  had 3 or 4 reads each, several after one or two stalls.

## What would change

Two limits on top of today's rules, in the rounds:

1. **A few reads.** A spot is given up once it has stalled a set number of times,
   counting drops as stalls, whether or not reads succeeded in between.
2. **Too long.** A damaged stretch is given up once its stalls have taken a set
   time, or number, together: the spots left in it are not asked for again.

A spot given up keeps the best audio already read of it: the vote of its reads
where it has several, the stored copy otherwise, and silence where it was never
read. A spot that has not stalled and lies outside any given-up stretch is read
as usual.

Possible starting figures, from the table above:

| Limit | Effect on that reading |
|---|---|
| Give a spot up at its first stall | 14 fewer stalls, about 8 minutes saved |
| Give a spot up at its second stall | 2 fewer stalls, about 1 minute saved |
| Give a stretch up at its third stall | About 2 minutes of stalls instead of 22 |

These are estimates from the order of one reading, not a replay of it. The limit
on the stretch is what saves the time; the limit on a spot alone saves little,
because few spots stall more than twice.

Shortening the 30-second wait itself is a separate choice. It saves time on
every stall, but abandons reads the drive may still be working on, and nothing
measured says what that does to the drive or how many reads would be lost.

## What the person sees

As for any spot given up today:

- The window reports `Track N: couldn't read the spot at M:SS.T — skipped,
  marked for you to check`.
- The track is flagged, its unchecked spots are sections that can be played and
  rated, and the Problems list shows it.
- Its files are labelled by the ratings, or else by the audio voted on or silent.
  Audio kept from an earlier read and left unchecked does not count, so a track
  whose stalling spots were all given up can carry no damage label.

## Trying again by hand

- **Try again** on the track reads the whole track afresh and keeps the new audio
  only where less of it is flagged. It meets the same places.
- There is no way to read one spot again.

## What a repair can still do

A given-up spot is flagged, so the disc is one a repair can be tried on, both as
the reading goes and afterwards with **Try repair again**, which needs no disc:
only the saved FLAC files. It works where other copies of the disc are in the
database with repair data, and counts only when the result matches them.

- A repair mends wrong audio, not flagged audio. A given-up spot that kept an
  earlier read is usually wrong only here and there, which is what repair mends
  best.
- A given-up spot stored as silence is wrong everywhere. Repair mends at most
  about one second of continuous silence, so a longer given-up stretch that was
  never read cannot be repaired.
- A repair that falls short may still offer attempts to listen to and choose.

## Questions to answer before building

| Question | Recommendation | Why |
|---|---|---|
| How many stalls does one spot get? | Two | One stall may be chance. Giving up at the first saves about 7 minutes more on the reading above only where no stretch limit applies. |
| Is a whole damaged stretch given up, and when? | Yes: after three stalls within 10 seconds of audio of each other, every unsettled spot within that reach is left | This is what saves the time. 10 seconds is the stretch already used for drops. |
| Is the 30-second wait shortened after a first stall? | No | Nothing measured says what abandoning a read sooner does to the drive. |
| Does **Try again** obey the limits? | Yes | The limits act only on stalls, so a cleaned disc that no longer stalls is read in full. |
| Does audio given up after a stall count toward the damage label? | Yes | The drive could not read it properly, and without this a track can carry no label. |
