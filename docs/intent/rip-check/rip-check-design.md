---
parent: high-level-design
prefix: CHECK
---

# Rip Check

## Context and Design Philosophy

Two reads of a damaged disc can agree on the same wrong audio, and reads that
never agree can still have been pieced together correctly. Neither can be told
from inside one drive. Other people's rips of the same disc can tell: the
CUETools Database (CTDB) holds, for each disc, checksums of the audio that many
independent rips produced. Rip check computes the same checksums from this
rip and says, track by track, whether they match.

A match is proof. A CRC-32 that equals one many strangers got, at one of a few
thousand possible alignments, does not happen by accident, so a matching track
needs no second read. A difference is only evidence once the comparison itself
is known to work on this disc, which is why "differs" is said only when another
track of the same disc has matched the same database entry.

Rip check sends the disc's track layout and nothing else, receives checksums,
and never receives or sends audio.

## Interface

- **Look up** — given a disc's table of contents, ask CTDB once for the disc's
  entries. The outcome is entries, not in the database, or no answer with its
  cause.
- **Compare** — given the lookup's entries, a track number, and access to the
  disc's audio as read so far, return that track's verdict: matches, with the
  number of rips it matches; differs; or cannot be compared.

Rip check holds no state between discs and writes no files. The rip pipeline
decides when to ask and what to do with a verdict.

## The lookup

`GET https://db.cue.tools/lookup2.php?version=3&ctdb=1&fuzzy=0&metadata=none&toc=…`
where `toc` is every track's start sector followed by the lead-out sector,
joined by `:`, sectors counted from zero at the start of the program area, a
data track's sector prefixed with `-`. The reply is XML; each `entry` carries
`confidence`, `crc32`, `stride`, `toc` and `trackcrcs` (one hexadecimal CRC per
audio track). An entry is usable when its stride is 5880 and it has as many
track CRCs as the disc has audio tracks. An entry's `npar`, `syndrome` and
`hasparity` are passed on to Disc repair.

The request carries the same user agent as the name lookup and no other
header that identifies the person or machine. Rip check itself fetches no
address a reply gives; see `docs/intent/disc-repair/disc-repair-design.md` for
repair data.

## Checksums and offset

Drives return audio shifted by a fixed number of samples, and pressings of one
disc differ the same way, so a rip is compared at every shift from −5879 to
+5879 samples. CTDB's checksums leave out 5880 samples at the start of the
disc's audio and a little more at its end so that every shift stays inside
audio that exists.

With `S` the number of samples from the first audio track's start to the last
audio track's end, the checksums cover sample 5880 to sample
`S − 5880 − (S mod 5880)` of the rip they were made from. That stretch moves with
the shift, as the tracks do: at shift `o` the first audio track runs from sample
`5880 + o`, the last to sample `S − 5880 − (S mod 5880) + o`, and every other
edge is the track's own start or end plus `o`. A track's checksum is the CRC-32
(the common reflected polynomial 0xEDB88320, as zlib computes it) of the bytes of
its samples, as 16-bit little-endian left then right.

A disc with a data track after its audio has a lead-out far beyond the audio, so
`S` is taken from the last audio track's end and not from the lead-out.

Trying each shift by recomputing a whole track's CRC would take hours. CRC-32
is linear, so the CRC of a window moved by one sample follows from the last by
removing the leading sample's contribution and appending the next; the search
costs one pass over the track.

The shift that makes any one track match an entry is that entry's offset for
the whole disc, and every other track is compared at that shift only.

## Verdicts

- **Matches N** — the track's checksum equals that of one or more usable
  entries at their offsets; N is the sum of their confidences.
- **Differs** — at least one entry's offset is known from another track, and
  the track matches no entry.
- **Cannot be compared** — the disc is not in the database, the lookup got no
  answer, or no track of the disc has matched any entry.

## Decisions & Alternatives

| Decision | Chosen | Alternatives | Rationale |
|---|---|---|---|
| Which database | CTDB | AccurateRip | AccurateRip's owner requires prior agreement for any program to query it. CTDB's contents are public domain, and its checksums are built to be compared without knowing the drive's read offset. |
| When "differs" may be said | Only after another track of the disc matched the same entry | Whenever checksums are unequal | An unequal checksum with no match anywhere cannot be told from a pressing the database lacks or a mistake in the comparison. |
| What a match allows | Skipping the track's second read | Always reading twice | The match is stronger evidence than a second read by the same drive, and halves the time a clean disc takes. |
| Repair | Left to Disc repair | Repair here | This component verifies only. |

## Open Questions & Future Decisions

- Where the first and last tracks are cut is taken from the CUETools source, not from a
  published description. The first disc on which every track matches settles
  it; until a track matches, nothing is claimed.

## References

- CUETools Database: http://cue.tools/wiki/CUETools_Database
- `CDRepair.cs` and `AccurateRip.cs` in https://github.com/gchudov/cuetools.net
