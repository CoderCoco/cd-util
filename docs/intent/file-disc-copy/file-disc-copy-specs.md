# File-Disc Copy — Specs

Design: `file-disc-copy-design.md`

## What is copied

- [x] **COPY-001**: File-disc copy shall copy every file in the disc description's file listing that has an audio extension and is not a `.cda` stub, in path order, and shall read no other file on the disc.
- [x] **COPY-002**: File-disc copy shall never alter the audio data of a file it copies.

## Reading a file

- [x] **COPY-010**: File-disc copy shall copy each audio file from the disc to a working file on the computer's local disk, in the same per-disc working folder (named for the disc identity) that holds audio-track working files, before it is placed in the library.
- [x] **COPY-023**: When processing starts for an audio-file disc whose record already exists, File-disc copy shall not read files already recorded as read, placed or unreadable, and shall continue a file recorded as being read from its checkpoint.
- [x] **COPY-011**: While copying an audio file from a disc, File-disc copy shall write a checkpoint recording the byte position at least every 5 seconds.
- [x] **COPY-012**: When an audio file has been copied from a disc to its working file, File-disc copy shall read the working file back and compare its SHA-256 with the SHA-256 computed while reading from the disc.
- [x] **COPY-013**: If a working file's hash differs from the hash computed while reading from the disc, then File-disc copy shall discard the working file and copy the file again.
- [x] **COPY-014**: If a copied audio file's working-file hash has differed 3 times, then File-disc copy shall mark the file unreadable.
- [x] **COPY-015**: If a read request for part of an audio file on a disc is classified `Unreadable`, then File-disc copy shall retry that same read request up to 8 times, the count starting afresh for each read request.
- [x] **COPY-016**: If a read request for part of an audio file on a disc is still `Unreadable` after 8 retries, then File-disc copy shall mark the file unreadable, delete its partial working file, and continue with the next file.
- [x] **COPY-017**: File-disc copy shall never place a file marked unreadable in the library.
- [x] **COPY-018**: When a read of an audio file on a disc is classified as a drop, File-disc copy shall write a checkpoint, wait on the presence guard, and on Returned continue from the checkpointed byte position.
- [x] **COPY-019**: File-disc copy shall not count a drop toward the 8 retries allowed for an `Unreadable` file read.
- [x] **COPY-020**: If 3 drops have occurred while reading the same audio file from a disc, counted in that file's checkpoint so that the count survives the app restarting and a re-copy after a hash mismatch, then File-disc copy shall mark that file unreadable, delete its partial working file, and continue with the next file.
- [x] **COPY-058**: File-disc copy shall keep a file's count of hash mismatches in that file's checkpoint, as it does the drop count.
- [x] **COPY-021**: When the presence guard completes with Superseded, Cancelled or Gave up during a file-disc copy, File-disc copy shall stop reading with its checkpoint and completed working files kept.
- [x] **COPY-022**: File-disc copy shall pause and resume reading under the same limits as the rip pipeline (more than 4 GB of working files able to proceed, or under 2 GB free on the computer's local disk), with its working files counted in the same totals.
- [x] **COPY-060**: When a backlog limit requires pausing while a file is being copied, File-disc copy shall pause between read requests without waiting for the end of the file.

## What is known about each file

- [x] **COPY-030**: When an audio file is in working storage, File-disc copy shall read from it the artist, album artist, album, title, track number, disc number, year, and whether it has an embedded cover.
- [x] **COPY-031**: File-disc copy shall treat a copied audio file as having names when both its album and its title are present and not blank.

## Placing a file

- [x] **COPY-040**: When a copied audio file has names, File-disc copy shall request a library destination in the format tree for its type (`MP3`, `FLAC`, or `Other`), under its album artist folder and its album, named by track number and title.
- [x] **COPY-047**: When choosing the album artist folder for a copied audio file that has names, File-disc copy shall use `Various Artists` if the file is marked as part of a compilation, otherwise its album artist, otherwise its artist, otherwise `Unknown Artist`.
- [x] **COPY-048**: When a copied audio file that has names carries a disc number, and either that number or the disc total is greater than 1, File-disc copy shall request a `Disc N` folder inside the album folder for it.
- [x] **COPY-041**: When a copied audio file lacks names and the disc record holds no track number and title given to it by a naming result, File-disc copy shall request a library destination under `Discs\<disc label>\` that keeps the file's folder path on the disc and its own file name, and shall request it as soon as the file is read, without waiting for the disc to be named.
- [x] **COPY-062**: When a copied audio file that lacks names is to be placed and the disc record holds a track number and title given to it by a naming result, File-disc copy shall request its library destination in the format tree for its type, under the album artist folder and album of the part's applied naming result and, where that result is for a release of more than one disc, its `Disc N` folder, named by that track number and title, and shall not request a destination under `Discs\<disc label>\`.
- [x] **COPY-063**: Before requesting the placement of a copied audio file under COPY-062, File-disc copy shall hand its working copy to Naming for the result's fields to be written.
- [x] **COPY-064**: When the app starts with a copied audio file read but not placed whose record holds a track number and title given by a naming result, File-disc copy shall place it under COPY-062 and COPY-063.
- [x] **COPY-065**: When a copied audio file has been read, File-disc copy shall record on its item in the disc record whether the file lacks names.
- [x] **COPY-066**: When a copied audio file that lacks names has been read and a naming result has already been applied to the disc's audio-file part, File-disc copy shall ask Naming for the file's name before requesting its placement.
- [x] **COPY-067**: File-disc copy shall decide a copied audio file's destination from the track number and title the disc record holds for it whenever the record holds them, whatever tags the working copy then has.
- [x] **COPY-068**: When a copied audio file has been placed from a request made without names and the disc record then holds a track number and title given to it by a naming result, File-disc copy shall hand that library file to Naming for the result's fields to be written.
- [x] **COPY-069**: When a copied audio file is placed under a track number and title given by a naming result and lacks a cover or a year, File-disc copy shall pass it to Naming for fill-in without delaying its placement.
- [x] **COPY-070**: When asked to start a disc over, File-disc copy shall cancel the placing queued for that disc's files, delete its working copies, and copy every file of the disc afresh.
- [x] **COPY-043**: If a copied audio file cannot be placed because the save folder is not reachable or its volume is full, then File-disc copy shall hold the file and retry when the library reports the folder reachable or free space increased, without counting a failure.
- [x] **COPY-044**: If placing a copied audio file fails for a reason other than the save folder being unreachable or full, then File-disc copy shall retry it twice, and if it still fails, mark the file failed and keep its working file.
- [x] **COPY-045**: When a copied audio file has been placed in the library, File-disc copy shall mark it placed and checked in the disc record and then delete its working file.
- [x] **COPY-046**: When the app starts, File-disc copy shall queue for placement every copied audio file recorded as read, and shall not queue files recorded as failed.

## Outcomes for the files part of a disc

- [x] **COPY-050**: When every audio file of a disc has been copied to working storage or marked unreadable, File-disc copy shall report its part read.
- [x] **COPY-051**: When every copied audio file of a disc is either placed or failed, File-disc copy shall report its part complete.
- [x] **COPY-057**: When a disc's audio-file part becomes complete while no read of that disc is running, File-disc copy shall report it through the pipeline events.
- [x] **COPY-054**: When asked to copy again files of a disc that already has library files, File-disc copy shall copy each to a separate candidate working file and replace the existing library file only once the candidate has passed its hash check and been placed.
- [x] **COPY-059**: While a file is being copied again, File-disc copy shall leave its item state unchanged.
- [x] **COPY-055**: When asked to try again a disc's unreadable files, File-disc copy shall start each afresh with its drop count at zero and, if it is now copied, place it as for a first copy.
- [x] **COPY-056**: If copying a disc again is stopped by the app closing, by another disc taking its place, or by the presence guard giving up, then File-disc copy shall delete the candidate working files of files not yet replaced and leave those files' existing library files unchanged.
- [x] **COPY-052**: When the files part of a disc has been read and more than half of the audio files that were copied to working storage (not counting files marked unreadable) lack names, File-disc copy shall report that the files part of the disc needs a name.
- [x] **COPY-061**: When the files part of a disc has been read, File-disc copy shall write that part's naming status, `needs-name` or `not-applicable`, to the disc record.
- [x] **COPY-053**: When a copied audio file has names but lacks a cover or a year, File-disc copy shall pass it to Naming for fill-in without delaying its placement.
