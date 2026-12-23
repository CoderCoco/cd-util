# Rip Check — Specs

Design: `rip-check-design.md`

CHECK-002 and CHECK-003 are verified by inspection as well as by test.

- [x] **CHECK-001**: When asked to look up a disc, Rip check shall request `https://db.cue.tools/lookup2.php?version=3&ctdb=1&fuzzy=0&metadata=none&toc=T`, T being each track's start sector in order followed by the lead-out sector, joined by `:`, each counted from zero at the start of the program area, with `-` before the start sector of each data track.
- [x] **CHECK-002**: Rip check shall send with its request the user agent `CdUtil/<version> ( https://github.com/CoderCoco/cd-util )` and nothing else that identifies the person, the machine or the disc beyond the request's address.
- [x] **CHECK-003**: Rip check shall make no request other than that of CHECK-001, and shall never request an address given in a reply.
- [x] **CHECK-004**: When the reply is read, Rip check shall take from each `entry` element its `confidence`, `crc32`, `stride` and `trackcrcs`, and shall use only entries whose stride is 5880 and whose track CRCs number the disc's audio tracks.
- [x] **CHECK-005**: When the site answers with no usable entry or with HTTP 404, Rip check shall give the outcome as not in the database.
- [x] **CHECK-006**: If a request fails, gets an HTTP status of 500 or above, or gets no answer within 15 seconds, then Rip check shall try again after 2, 4 and 8 seconds, and after the fourth failure shall give the outcome as no answer with its cause: the HTTP status, no connection, or no answer in time.
- [x] **CHECK-007**: Rip check shall compute a track's checksum at a shift of o samples as the CRC-32 with reflected polynomial 0xEDB88320, initial value and final inversion 0xFFFFFFFF, of the bytes of the disc's samples from the track's start plus o to the track's end plus o, save as CHECK-008 states, each sample as 16-bit little-endian left then right.
- [x] **CHECK-008**: Rip check shall compute the first audio track's checksum at a shift of o samples from sample 5880 + o, and the last audio track's to sample S − 5880 − (S mod 5880) + o, S being the number of samples from the start of the first audio track to the end of the last and samples counted from that start.
- [x] **CHECK-009**: When asked to compare a track with entries none of whose offsets is known, Rip check shall look for a shift from −5879 to +5879 samples at which the track's checksum equals an entry's CRC for that track, and shall take the first found for an entry, nearest zero first, as that entry's offset for the disc.
- [x] **CHECK-010**: When asked to compare a track with an entry whose offset is known, Rip check shall compare at that offset only.
- [x] **CHECK-011**: Rip check shall give a track the verdict matches where its checksum equals the CRC of one or more entries at their offsets, with the sum of those entries' confidences.
- [x] **CHECK-012**: Rip check shall give a track the verdict differs where it matches no entry and the offset of at least one entry is known from another track of the disc, with the sum of all the entries' confidences as the number of rips compared with.
- [x] **CHECK-013**: Rip check shall give a track the verdict cannot be compared where the disc is not in the database, the lookup got no answer, or no entry's offset is known and none is found.
- [x] **CHECK-014**: Where a comparison needs samples of a neighbouring track that are not available, Rip check shall give no verdict and say which sectors it lacks.
- [x] **CHECK-015**: Rip check shall find the shift of CHECK-009 for a track of 80 minutes in under 30 seconds on one processor core.

## Repair details

- [x] **CHECK-016**: When the reply is read, Rip check shall pass on with each usable entry its `npar`, `syndrome` and `hasparity` where the entry has them.
