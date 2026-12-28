---
parent: high-level-design
prefix: REPAIR
---

# Disc Repair

## Context and Design Philosophy

The CUETools Database (CTDB) keeps, beside each disc's checksums, a small block
of Reed-Solomon repair data computed from a good rip. It can correct a limited
number of wrong samples in this rip without knowing where they are, and twice
as many where it is told where they are.

Repair changes audio using data derived from other people's rips, so it is held
to one rule: a repair counts only when the corrected audio's checksums equal the
database's. Anything less changes nothing by itself. The person can turn repair
off.

Drives often do not fail loudly. A drive that cannot read a sample fills it in,
usually with the value halfway between its neighbours, and gives the same filled
value on every read, so re-reading and voting cannot find it and two reads can
agree on it. The sound around such a sample is the evidence of where it is: a
repair that knows which samples look filled in reaches much further than one
that does not, and the checksums still decide whether it holds.

When no repair can be proven, the best attempts are still worth hearing. They
are kept, for the person to listen to and, if one sounds better than the audio
as read, to choose. A chosen attempt is the person's decision, not a repair: the
track stays unproven.

## Interface

- **Try** — given a disc's lookup entries, its table of contents, the whole
  disc's audio as it stands, and whether the graphics card may be used, answer
  one of:
  - **repaired**: the corrections, as a list of sample positions and new values,
    with the entry used and its number of rips;
  - **already matches**: nothing to change;
  - **too damaged**: no entry's repair data covers the differences; where an
    entry came close enough to be worth hearing, its attempts (below);
  - **not available**: the disc is not in the database, no entry with at least 2
    rips has repair data, the data could not be fetched, or repair is off.

Disc repair writes no audio. The rip pipeline applies the corrections to its
working files, and keeps and offers the attempts.

## The repair data

Each lookup entry may carry `npar` (how strong its repair data is, up to 16),
`syndrome` (the first column of that data) and `hasparity` (the address of the
whole block). The data is a set of syndromes, 23,520 bytes per level of
strength, fetched with an HTTP Range request in steps of 4, 8 and 16 levels,
each step asking only for what is new, and stopping at the first that repairs.
The whole block is at most 376,320 bytes. A download whose first column differs
from the entry's `syndrome` is discarded.

The address is requested only where it is a `cue.tools` or `cuetools.net` host,
with the same user agent as the lookup and nothing else that identifies the
person or machine. Downloaded data is kept beside the disc's working files and
deleted with them.

## The calculation

The disc's audio is treated as a stream of 16-bit words, left then right. Each
block of 11,760 words (10 sectors) is a row, so the words at the same place in
every row form a column, and each column is its own Reed-Solomon code over
GF(2^16): polynomial 0x1100B, generator 2, roots starting at 2^0.

Covered audio starts 10 sectors into the first audio track and ends 10 to 19
sectors before the end of the last: `10 + (audio sectors mod 10)`. On a disc
with a data track after the music, the audio ends 11,400 sectors before the data
track. The parts outside are neither proven nor repairable.

One pass over the audio gives each column's syndromes. Subtracting the
database's gives the syndromes of the errors alone; Berlekamp-Massey, a root
search and Forney's formula then give their places and values. A column can be
corrected this way when it holds no more than half as many wrong words as the
levels fetched: 8 at most.

The entry's offset for this disc is the one a matching track already showed.
Where no track matches, every offset from −5879 to +5879 samples is tried on the
first column, and the one needing the fewest corrections is taken.

Proof has two parts, both required: the CRC-32 of the corrected covered audio
equals the entry's `crc32`, computed from the corrections without reading the
audio again; and each corrected track's checksum equals the entry's track CRC.

## Suspect words

When some column is beyond the plain calculation at the strongest level the
entry has, Disc repair looks for the words a drive filled in, and solves those
columns again with that knowledge. Only words of tracks whose checksum differs
from the entry's are considered: a track that matches holds no wrong word.
Where more than half the columns are beyond the plain calculation, the entry is
not this rip's music, or is from another pressing or offset, and no suspect
search is made: such an entry leaves nearly every column beyond reach, while a
badly scratched rip of the entry's own music has been seen with over a third,
and the search would only spend its 4 minutes for nothing.

- **Looks filled in.** A word is a suspect when it lies within 1 of the value
  halfway between the words either side of it in the same channel, or when it
  repeats the word before it and the next word is filled in or repeats it too.
  On ordinary music few words do either; on a damaged stretch nearly every wrong
  word does.
- **How likely.** Each suspect is weighed by how far it sits from what the
  sound around it calls for (a prediction from the 24 words either side in its
  channel, fitted to the surrounding 1,764 words), by how many suspects there
  are nearby, and by whether words at the distances a CD's interleaving spreads
  one scratch across (4, 12, 44, 48, 92 words and their like) are wrong too.
  The weights of that last part are learnt on each try from the columns already
  solved, since every drive and every scratch differs.
- **Solving a column.** Sets of suspects are tried from the likeliest down. For
  a set no larger than the levels fetched, the errors at those places follow
  exactly from the column's syndromes. For a set up to 3 words larger, the extra words are guessed from what the sound
  calls for, nearest first, and the rest follow. Every word a set would change
  must come out within the likely distance of what the sound calls for: 60
  times the middle distance between that stretch's words and what their own
  sound calls for, plus 20. A column's
  answer is taken only when it is clearly more likely than the next best.
- **Rounds.** Words taken as wrong are mended, the sound is predicted again
  from the mended audio, and the columns still open are tried again, up to 4
  rounds or 4 minutes, whichever comes first.

The result is held to the same proof as any other. Where every column is solved
and the checksums match, the answer is repaired.

## Attempts

Where the suspect search leaves columns open, or solves every column and the
checksums still differ, the answer is too damaged, with up to two attempts made
from the entry with the most columns solved:

1. **Solved parts**: the corrections of the columns solved, the rest as read.
2. **Solved parts and filled**: as the first, with every suspect of the columns
   left open replaced by what the sound calls for.

An attempt is offered only where it changes at least one word and every track it
changes is one whose checksum differs from the entry's. Each attempt lists its
corrections with each word's value as read, so that it can be taken back
exactly.

## What a try tells

A try reports, as it goes, the rips of the entry whose data it is checking and
whether it has moved on to the suspect words, so that a person sees what it is
doing and not only a share. A try that ends too damaged gives how close it came:
the most of the 11,760 columns it solved for any one entry and level. None
solved means the damage reaches every column, which more time or a deeper search
cannot change, since the search starts from solved columns. It also says
whether the graphics card did the arithmetic to the end, because the card can
give way to the processor during a try.

## The graphics card

Where the person allows it, the arithmetic that runs over the whole disc or
over many guesses runs on the graphics card: the syndromes, the root search, the
sound check of suspects and the guessing of extra words. It goes through
Direct3D 11 compute shaders, which come with Windows, so nothing is installed
and no package is added. The shaders are compiled when first needed.

The card gives exactly the answers the processor gives: the arithmetic is the
same integer arithmetic, and the comparisons are made on whole numbers. Where no
card can be had (none with Direct3D 11 compute, only Windows' software
renderer), or the card fails, is lost or takes longer than 2 seconds over one piece of work during a try, the try
carries on, from where it was, on the processor, and says so once in the log.
The card with the most memory of its own is used, so a separate card is chosen
over one built into the processor.

The card also draws the person's screen, so repair leaves it room: it asks for
low priority on the card, and after each piece of work it pauses for as long as
the piece took. The pause does not count towards the 2 seconds a piece may
take.

On an RTX 5080 the guessing runs about 3.5 times as fast as on all 32 threads of
a Ryzen 9 9950X. So within the time allowed a try with the card may solve
columns that one without it leaves open, as a faster processor may; for a column
both solve, the answer is the same.

## Speed

The plain calculation reads each sector of the disc's audio once and works on
whole rows at a time, with the columns split among the processor's cores and
the arithmetic on vectors, so a try at 16 levels takes a few seconds on a
modern processor and well under the 60 seconds it may take on one core. The
working audio is read through files kept open for the whole try.

## What it can fix

Without suspects, up to 80 sectors (about a second) of continuous damage with
the strongest data, and about 40 with the data most discs have. Damage scattered
so that several wrong words land in one column uses the allowance much faster.
With suspects, a column can take up to as many wrong words as the levels
fetched, and 3 more where the sound pins them down, so scattered filled-in
words that defeat the plain calculation can often be mended. Silence stored for
unread audio counts as wrong audio, so long unread stretches must be read first.

## Decisions & Alternatives

| Decision | Chosen | Alternatives | Rationale |
|---|---|---|---|
| Its own component | Separate from Rip check | Part of Rip check | Rip check proves; repair changes audio, has its own maths and its own off switch. |
| When a repair counts | Only when the disc and track checksums then match | Accept whatever the maths gives | A wrong correction must never reach a file unasked. |
| Which entries repair | 2 or more rips | Any entry | One rip's mistake must not be copied into this one. The same bar proves a track. |
| Known-bad positions | Suspect words, found from how the sound looks | Not used; from reads that disagree | On real damaged discs drives give the same filled-in value on every read, so disagreement between reads misses most wrong words, and two agreeing reads can both be wrong. Filled-in words show in the sound. The checksums still decide. |
| Weights for the scratch pattern | Learnt on each try from columns already solved | Fixed weights | The spacing depends on the drive and the scratch; columns the plain calculation solves are a free, exact sample of this disc's own damage. |
| Unproven results | Kept as attempts for the person to hear and choose | Thrown away; applied automatically | Applied automatically breaks the rule that only proven audio is changed unasked. Thrown away, the person loses what may be the best version of the song. |
| Graphics card | Direct3D 11 compute, from Windows | ComputeSharp; ILGPU; CUDA; OpenCL | Comes with Windows and adds no package. CUDA works only on NVIDIA cards and needs the toolkit's runtime; OpenCL drivers are uneven on Windows; the two libraries are third-party packages. |
| Card answers | Identical to the processor's for the same work | Faster, approximate arithmetic | A repair is proven by checksum, but an attempt the person hears must not change because the card did a sum the processor would have done differently. |
| AI models to fill gaps | Not used | Generative music models (ACE-Step, Stable Audio) | They write plausible new music rather than what was on the disc, need gigabytes of separately installed models and runtime, and the damage seen so far is single filled-in words that the sound around them fills better. |
| Where repaired audio comes from | Only this disc's own reads and the repair data | Swapping in a bought lossless download that matches the track checksums | The app rips the disc in hand. A download is a different source, may come from a different master and seldom matches, and bringing one in turns a ripper into a store and library tool. Cleaning the disc and reading it again stays the way on for damage the repair data cannot mend. |
| Implementation | Written here from the algorithm | Copy or ship `CDRepair.cs` | It is LGPL, and the app takes no new third-party packages. |

## Open Questions & Future Decisions

- The suspect search was tried on copies of one damaged disc's audio, where it
  solved all but 13 of the 4,382 columns the plain calculation could not,
  agreeing with every column the plain calculation could check, but not enough
  for the checksums to match. How far it reaches on other discs and drives is
  not known.
- A generative model could fill gaps of a tenth of a second or more where a
  drive gave up entirely, as a further attempt. It would be an optional
  download, and only if such gaps turn up.

## References

- https://github.com/gchudov/cuetools.net (`CDRepair.cs`, `AccurateRip.cs`,
  `CUEToolsDB.cs`, `Galois.cs`)
- http://cue.tools/wiki/CUETools_Database
- Direct3D 11 compute shaders: https://learn.microsoft.com/windows/win32/direct3d11/direct3d-11-advanced-stages-compute-shader
