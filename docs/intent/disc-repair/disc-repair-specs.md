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
- [x] **REPAIR-013**: If any column holds more wrong words than half the levels fetched, then Disc repair shall correct nothing at that level without suspect words.
- [x] **REPAIR-014**: Disc repair shall answer repaired only where the CRC-32 of the corrected covered audio equals the entry's `crc32` and every corrected track's checksum equals the entry's track CRC.
- [x] **REPAIR-015**: Disc repair shall answer already matches, too damaged or not available as its design defines them, and shall write no audio.
- [x] **REPAIR-016**: Where repair is off for a disc, Disc repair shall make no request and answer not available.
- [ ] **REPAIR-017**: Disc repair shall try an 80-minute disc at 16 levels, with data already held, in under 60 seconds on one processor core.
- [x] **REPAIR-018**: While a try is under way, the disc repair shall report which candidate entry it is on, out of how many, and the share of the try done, which shall never fall.

## Suspect words

- [x] **REPAIR-030**: When some column holds more wrong words than half the strongest levels an entry has, Disc repair shall try that entry again with suspect words before going on to the next entry.
- [x] **REPAIR-037**: If more than half the columns hold more wrong words than half the strongest levels an entry has, then Disc repair shall go on to the next entry without trying suspect words.
- [x] **REPAIR-031**: Disc repair shall take as a suspect only a word of a track whose checksum differs from the entry's, that lies within 1 of the value halfway between the words either side of it in its channel, or that repeats the word before it in its channel where the next word in its channel is such a suspect or repeats it too.
- [x] **REPAIR-032**: When solving a column with suspects, Disc repair shall change only suspects, and shall take an answer only where every word it changes lands within the likely distance of what the 24 words either side of it in its channel call for, and the answer is clearly more likely than the next best.
- [x] **REPAIR-033**: When solving a column with suspects, Disc repair shall change at most as many words as the levels fetched plus 3.
- [x] **REPAIR-034**: Disc repair shall weigh suspects by how far each lies from what the sound around it calls for, by how many suspects lie near it, and by whether the words at the distances a scratch spreads across are wrong too, as learnt on the same try from the columns already solved.
- [x] **REPAIR-035**: After each round of solving columns with suspects, Disc repair shall mend the words taken as wrong, predict the sound again from the mended audio and try again the columns still open, for at most 4 rounds and 4 minutes in all.
- [x] **REPAIR-036**: Disc repair shall answer repaired from a try with suspects only as REPAIR-014 says.

## Attempts

- [x] **REPAIR-040**: When a try with suspects ends without a repair and has solved at least one column, Disc repair shall answer too damaged with up to two attempts from the entry with the most columns solved: the corrections of its solved columns, and those with every suspect of its open columns that lies within one second of a solved correction set to what the sound around it calls for.
- [x] **REPAIR-041**: Disc repair shall offer an attempt only where it changes at least one word and changes only tracks whose checksum differs from the entry's.
- [x] **REPAIR-042**: Disc repair shall give each correction of an attempt with the word's value as read.

## What a try tells

- [x] **REPAIR-054**: While trying, Disc repair shall report, with how far it has got, the rips of the entry it is working with and whether it is looking for suspect words.
- [x] **REPAIR-055**: When a try answers too damaged after checking repair data, Disc repair shall give the most columns of the 11,760 that the calculation, with or without suspect words, solved for any one entry and level.
- [x] **REPAIR-056**: Disc repair shall give, with each answer of a try that worked anything out, whether the graphics card did the arithmetic to the end of the try.

## The graphics card

- [x] **REPAIR-050**: Where the graphics card is allowed, Disc repair shall work out syndromes, root searches, suspects and guesses on the Direct3D 11 hardware adapter with the most memory of its own, other than Windows' software renderer.
- [x] **REPAIR-051**: Disc repair shall give, for the same work, exactly the answers on the graphics card that it gives on the processor.
- [x] **REPAIR-052**: If no graphics card can be used, or the card fails, is lost or takes longer than 2 seconds over one piece of work during a try, then Disc repair shall carry on with the try on the processor from where it was, and shall log that once for the try.
- [x] **REPAIR-057**: While Disc repair uses the graphics card, it shall ask for low priority on the card and, after each piece of work, pause for as long as the piece took before giving the card another.
- [x] **REPAIR-053**: Where the graphics card is not allowed, Disc repair shall make no use of it.
