# Disc Repair — Specs

Design: `disc-repair-design.md`

## Fetching repair data

- [x] **REPAIR-001**: Disc repair shall try only entries that have repair data and a confidence of 2 or more, in order of confidence, highest first.
- [x] **REPAIR-002**: Disc repair shall request an entry's repair data only where its address is on a `cue.tools` or `cuetools.net` host, and shall send with the request the user agent `CdUtil/<version> ( https://github.com/CoderCoco/cd-util )` and nothing else that identifies the person or machine.
- [x] **REPAIR-003**: Disc repair shall fetch the data with HTTP Range requests of 23,520 bytes per level, to 4, then 8, then 16 levels and no further than the entry's `npar`, asking only for bytes it does not hold, and shall stop at the first level that repairs.
- [x] **REPAIR-004**: If downloaded data's first column differs from the entry's `syndrome`, then Disc repair shall discard it and go on to the next entry.
- [x] **REPAIR-005**: Disc repair shall keep downloaded data beside the disc's working files and use it without requesting it again.

## Calculating

- [x] **REPAIR-010**: Disc repair shall take the audio as 16-bit words in rows of 11,760, each column a Reed-Solomon code over GF(2^16) with polynomial 0x1100B, generator 2 and roots starting at 2^0, covering from 10 sectors into the first audio track to 10 plus (audio sectors modulo 10) sectors before the end of the last.
- [x] **REPAIR-011**: Where the disc has a data track after its audio tracks, Disc repair shall take the audio as ending 11,400 sectors before the data track.
- [x] **REPAIR-012**: Disc repair shall use the offset a matching track has shown for an entry, and where none has shall try every offset from −5879 to +5879 samples on the first column and take the one needing the fewest corrections.
- [x] **REPAIR-013**: If any column holds more wrong words than half the levels fetched, then Disc repair shall correct nothing at that level.
- [x] **REPAIR-014**: Disc repair shall answer repaired only where the CRC-32 of the corrected covered audio equals the entry's `crc32` and every corrected track's checksum equals the entry's track CRC.
- [x] **REPAIR-015**: Disc repair shall answer already matches, too damaged or not available as its design defines them, and shall write no audio.
- [x] **REPAIR-016**: Where repair is off for a disc, Disc repair shall make no request and answer not available.
- [ ] **REPAIR-017**: Disc repair shall try an 80-minute disc at 16 levels, with data already held, in under 60 seconds on one processor core.
- [x] **REPAIR-018**: While a try is under way, the disc repair shall report which candidate entry it is on, out of how many, and the share of the try done, which shall never fall.
