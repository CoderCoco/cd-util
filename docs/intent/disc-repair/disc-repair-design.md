---
parent: high-level-design
prefix: REPAIR
---

# Disc Repair

## Context and Design Philosophy

The CUETools Database (CTDB) keeps, beside each disc's checksums, a small block
of Reed-Solomon repair data computed from a good rip. It can correct a limited
number of wrong samples in this rip without knowing where they are.

Repair changes audio using data derived from other people's rips, so it is held
to one rule: a repair counts only when the corrected audio's checksums equal the
database's. Anything less is thrown away and the audio stays as read. The person
can turn repair off.

## Interface

- **Try** — given a disc's lookup entries, its table of contents and the whole
  disc's audio as it stands, answer one of:
  - **repaired**: the corrections, as a list of sample positions and new values,
    with the entry used and its number of rips;
  - **already matches**: nothing to change;
  - **too damaged**: no entry's repair data covers the differences;
  - **not available**: the disc is not in the database, no entry with at least 2
    rips has repair data, the data could not be fetched, or repair is off.

Disc repair writes no audio. The rip pipeline applies the corrections to its
working files.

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
corrected when it holds no more than half as many wrong words as the levels
fetched: 8 at most. One column beyond that fails the whole repair.

The entry's offset for this disc is the one a matching track already showed.
Where no track matches, every offset from −5879 to +5879 samples is tried on the
first column, and the one needing the fewest corrections is taken.

Proof has two parts, both required: the CRC-32 of the corrected covered audio
equals the entry's `crc32`, computed from the corrections without reading the
audio again; and each corrected track's checksum equals the entry's track CRC.

## What it can fix

Up to 80 sectors (about a second) of continuous damage with the strongest data,
and about 40 with the data most discs have. Damage scattered so that several
wrong words land in one column uses the allowance much faster: in the worst case
a handful of bad sectors is too many. Silence stored for unread audio counts as
wrong audio, so long unread stretches must be read first.

## Decisions & Alternatives

| Decision | Chosen | Alternatives | Rationale |
|---|---|---|---|
| Its own component | Separate from Rip check | Part of Rip check | Rip check proves; repair changes audio, has its own maths and its own off switch. |
| When a repair counts | Only when the disc and track checksums then match | Accept whatever the maths gives | A wrong correction must never reach a file. |
| Which entries repair | 2 or more rips | Any entry | One rip's mistake must not be copied into this one. The same bar proves a track. |
| Known-bad positions | Not used | Erasure decoding, up to twice the reach where positions are known | CUETools does not use them, so nothing outside this app would check the maths, and the app cannot know where silently wrong audio is. |
| Implementation | Written here from the algorithm | Copy or ship `CDRepair.cs` | It is LGPL, and the app takes no new third-party packages. |

## Open Questions & Future Decisions

- The data format, the address form and the covered range come from reading the
  CUETools source, not from a published description. They are settled by the
  first real repair, and until then a wrong assumption shows as a repair that
  never succeeds, since the checksums refuse anything else.

## References

- https://github.com/gchudov/cuetools.net (`CDRepair.cs`, `AccurateRip.cs`,
  `CUEToolsDB.cs`, `Galois.cs`)
- http://cue.tools/wiki/CUETools_Database
