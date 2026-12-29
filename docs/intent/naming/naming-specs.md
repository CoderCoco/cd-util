# Naming — Specs

Design: `naming-design.md`

## General

- [x] **NAME-001**: Naming shall be the only component that makes network requests.
- [x] **NAME-002**: Naming shall never delay the reading of a disc; a confident naming result for a part that is not yet named shall be applied whenever it arrives, including after the disc is complete.
- [x] **NAME-003**: A naming result shall carry the album artist, album title, year, disc number and disc count, each track's title, track artist and number, an optional front cover, its source (on-disc text, online, or supplied by the person), and for online results the release identifier.
- [x] **NAME-004**: Naming shall hold a naming result per part of a disc (the audio-track part and the audio-file part separately) and shall apply a result only to the part it was obtained for.
- [x] **NAME-005**: Once a part of a disc has a naming result supplied by the person, Naming shall never replace or alter that result with an online result; only a further choice by the person shall change it.
- [x] **NAME-006**: When an online release is credited to MusicBrainz's "Various Artists" artist, Naming shall set the naming result's album artist to `Various Artists`.

## Audio CDs: on-disc text

- [x] **NAME-010**: When naming an audio CD, Naming shall use the decoded on-disc text in the disc description and shall not decode CD-Text packs itself.
- [x] **NAME-011**: Naming shall treat an audio CD's on-disc text as complete when it has an album title, an album artist, and a title for every audio track.
- [x] **NAME-012**: When an audio CD's on-disc text is complete, Naming shall use it as a confident naming result and make no online request to obtain names for that disc.
- [x] **NAME-013**: When an audio CD has been named from complete on-disc text, Naming shall make one online lookup by disc ID to obtain the year, cover, disc number and disc count only.
- [x] **NAME-014**: When the year-and-cover lookup for a disc named from on-disc text is confident and its album title equals the on-disc album title after normalisation, Naming shall add that release's year and cover to the naming result.
- [x] **NAME-015**: If the year-and-cover lookup for a disc named from on-disc text answers but is not confident, or returns a different album title after normalisation, then Naming shall leave the naming result without year or cover and not look again.
- [x] **NAME-016**: If the year-and-cover lookup for a disc named from on-disc text fails or times out, then Naming shall keep the part's naming status as confident, mark the lookup for retry alongside the discs awaiting an answer, and shall not report the disc as awaiting an answer or as needing a name.
- [x] **NAME-118**: When the lookup of NAME-014 is confident and its album title equals the on-disc album title, Naming shall add the disc number and disc count of the matched disc to the naming result, and shall move the files where that changes the folder they belong in.

## Audio CDs: online lookup

- [x] **NAME-020**: When an audio CD's on-disc text is absent or incomplete, Naming shall ask MusicBrainz for the disc ID with the table of contents attached.
- [x] **NAME-021**: When a MusicBrainz disc-ID lookup returns an exact disc ID match and every release listed and not left out as a multi-disc release has the same album title and album artist after normalisation, Naming shall treat the result as confident.
- [x] **NAME-022**: When a MusicBrainz disc-ID lookup returns an exact disc ID match whose releases, apart from any left out as multi-disc releases, differ in album title or album artist after normalisation, Naming shall treat the result as not confident and offer each distinct album as a candidate.
- [x] **NAME-093**: When a MusicBrainz disc-ID lookup returns an exact disc ID match listing both a release of exactly one disc and a release of more than one disc, and the two have the same album artist and the same track titles in the same order for the matched disc after normalisation, Naming shall leave that multi-disc release out before deciding whether the result is confident and before choosing candidates.
- [x] **NAME-094**: When a multi-disc release in an exact disc ID match differs from every single-disc release listed in album artist or in any track title of the matched disc after normalisation, Naming shall keep that multi-disc release in the comparison.
- [x] **NAME-095**: When an exact disc ID match lists no release of exactly one disc, Naming shall leave no release out on account of its number of discs.
- [x] **NAME-023**: When a MusicBrainz disc-ID lookup returns only approximate table-of-contents matches and NAME-120 does not apply, Naming shall treat the result as not confident and offer each as a candidate.
- [x] **NAME-120**: When a MusicBrainz disc-ID lookup returns only approximate table-of-contents matches for an audio CD of three or more tracks, and at least one release has a disc with as many tracks as the audio CD and every track length within 2 seconds of the corresponding audio CD track, and all such releases have the same album title and album artist after normalisation, Naming shall treat the result as confident and choose among them as NAME-026 does.
- [x] **NAME-121**: When Naming names a disc under NAME-120, it shall log the decision as matched by track length, with the release used.
- [x] **NAME-024**: When a MusicBrainz disc-ID lookup returns no matches, Naming shall treat the result as not confident with no candidates.
- [x] **NAME-025**: When comparing album titles or artists for equality, Naming shall first normalise both: fold letter case, remove diacritics, replace `&` with `and`, remove a leading "the" as a whole word, then delete every character that is not a letter or digit, including all whitespace and punctuation; this applies to album titles and to artists alike.
- [x] **NAME-026**: When several releases agree in a confident disc-ID lookup, Naming shall use the earliest-dated release among those that have cover art, or if none has cover art the earliest-dated release, treating undated releases as latest, and shall take both the year and the cover from that one release.
- [x] **NAME-027**: When an online disc-ID result is not confident and the audio CD has incomplete on-disc text, Naming shall list first any candidate whose album title matches the on-disc album title after normalisation.
- [x] **NAME-029**: When an audio CD with incomplete on-disc text needs a name, Naming shall supply whatever album title and album artist the on-disc text holds as suggested text for the naming question, shall not offer the incomplete text as a candidate, and shall not use it in the disc's placeholder names or tags.
- [x] **NAME-028**: When an audio CD has no confident naming result, Naming shall report that the audio part of the disc needs a name, together with any candidates.

## Naming by the person

- [x] **NAME-030**: When the person searches by album name and optional artist for an audio CD, Naming shall search MusicBrainz releases by that text and return only releases containing a disc whose track count equals the audio CD's and whose every track length is within 5 seconds of the corresponding audio CD track.
- [x] **NAME-031**: Naming shall return text-search results in the order MusicBrainz ranked them.
- [x] **NAME-032**: When the person picks a candidate or a text-search result, Naming shall make it the disc's naming result with source "supplied by the person".
- [x] **NAME-086**: When the person picks a candidate, Naming shall obtain that release by its identifier for the track titles, fetching it only when NAME-112 holds nothing for it.
- [x] **NAME-096**: If fetching the release the person picked fails or is not answered, then Naming shall leave the part's naming result, naming status and candidates unchanged and shall report to its caller that the pick did not succeed.
- [x] **NAME-101**: If, while the release for a pick is being fetched, the person gives another answer for the same part of the same disc (another pick or "Use this name anyway"), then Naming shall not apply the earlier pick when its release arrives and shall report to its caller that the earlier pick was not applied.
- [x] **NAME-102**: When two picks for the same part of the same disc are being fetched at once, Naming shall apply only the one the person made last, whichever release arrives first.
- [x] **NAME-033**: When the person chooses "Use this name anyway" for an audio CD, Naming shall make the typed album and artist the naming result with track titles `Track NN`.
- [x] **NAME-034**: Naming shall accept "Use this name anyway" whenever an album name has been typed, regardless of what any search returned.
- [x] **NAME-035**: If "Use this name anyway" is chosen with no artist typed, then Naming shall use `Unknown Artist` as the album artist.
- [x] **NAME-119**: When the person chooses "Use this name anyway" with a disc number typed, Naming shall give the naming result that disc number and no disc count.
- [x] **NAME-087**: Naming shall use `Unknown Artist` for the folder only and shall not write it to artist tags.

## No answer yet

- [x] **NAME-040**: If an online naming request fails or does not complete within 10 seconds, then Naming shall record the disc as awaiting an answer, keep its placeholder name, and mark it for retry.
- [x] **NAME-089**: If an online request is answered with HTTP status 500, 503 or 429, then Naming shall send the same request again after waiting 2 seconds, then 4 seconds, then 8 seconds, stopping at the first answer with any other status.
- [x] **NAME-090**: If an online request is still answered with HTTP status 500, 503 or 429 on its third repeat, then Naming shall treat the request as failed.
- [x] **NAME-091**: While Naming is waiting to repeat a request answered with HTTP status 500, 503 or 429, Naming shall send no other online request.
- [x] **NAME-092**: Naming shall not send an online request while an earlier online request has not yet had its final answer, failed or timed out.
- [x] **NAME-041**: Naming shall not treat a failed or timed-out online request as a lookup that found no match.
- [x] **NAME-042**: When the app starts, when a disc awaiting an answer is inserted again, and after any online request succeeds, Naming shall retry the lookup for discs awaiting an answer.
- [x] **NAME-043**: Naming shall retry the lookup for a given disc awaiting an answer on the occasions of NAME-042 at most once per run of the app.
- [x] **NAME-122**: When a disc-ID lookup for names gets no answer, Naming shall retry it 30 seconds later, then 2 minutes after that, then 10 minutes after that, while the part's status is still awaiting an answer, making one such series per disc per run of the app.
- [x] **NAME-123**: When the naming question for a disc awaiting an answer is opened, Naming shall retry its lookup even if that disc's lookup has already been retried in this run of the app.
- [x] **NAME-044**: When a retried lookup for a disc part whose status is still awaiting an answer is confident, Naming shall apply the result.
- [x] **NAME-046**: When a disc awaiting an answer is inserted again, Naming shall retry its lookup even if that disc's lookup has already been retried once in this run of the app.
- [x] **NAME-045**: When a retried lookup for a disc awaiting an answer is not confident, Naming shall report that the disc needs a name.

## Audio-file discs

- [x] **NAME-050**: Naming shall make no online request to name a copied audio file that has names (album and title present).
- [x] **NAME-051**: When adding information to a copied audio file, Naming shall write only fields that are empty in the file and shall never change a field that has a value.
- [x] **NAME-052**: When copied audio files have names but lack a cover or year, Naming shall group all of the disc's copied audio files that have names by their album artist folder name (as chosen for placement) and album, whether or not each file lacks a cover or year, and search MusicBrainz once per group that has at least one file lacking a cover or year.
- [x] **NAME-053**: When, among the MusicBrainz releases matching a group of copied audio files by normalised title and artist, exactly one has a disc whose track count equals the number of files in the group, Naming shall add that release's cover and year to the files of the group that lack them.
- [x] **NAME-054**: If zero or more than one MusicBrainz release matches a group of copied audio files by normalised title, artist and track count, then Naming shall add nothing to that group.
- [x] **NAME-055**: When the person searches by text for an audio-file disc that needs a name, Naming shall return only releases containing a disc whose track count equals the number of audio files copied from the disc and whose every track length is within 5 seconds of the corresponding file's duration taken in file order.
- [x] **NAME-048**: Wherever Naming takes an audio-file disc's files "in file order", it shall order them by full relative path, case-insensitively, comparing runs of digits by numeric value so that `Track 2` precedes `Track 10`, as one continuous sequence across all folders of the disc.
- [x] **NAME-056**: When the person picks a release for an audio-file disc that needs a name, Naming shall offer artist, album, title, track number, year and cover to every audio file of the disc, each file taking only the fields it lacks.
- [x] **NAME-057**: When a release is picked for an audio-file disc that needs a name, Naming shall have the files that lacked names moved to the album's folder under their library names and leave files that already had names where they were placed.
- [x] **NAME-058**: When the person chooses "Use this name anyway" for an audio-file disc, Naming shall offer the typed artist and album, and a track number from file path order, to every audio file on an empty-fields-only basis, and have the files that lacked names moved to the album's folder keeping their own file names.
- [x] **NAME-085**: When the person chooses "Use this name anyway" for an audio-file disc, Naming shall give as each renamed file's title its own file name without its extension, and as its number its position in file order.
- [x] **NAME-059**: If a copied audio file is in a format whose tags cannot be written, then Naming shall leave it untagged, still have it placed and renamed, and mark that item in the disc's entry as having tags that could not be written.

## Applying a naming result

- [x] **NAME-060**: When a naming result is applied to the audio-track part of a disc, Naming shall have every ripped file of that part already in the library moved to the path the new names give and have its tags and cover rewritten.
- [x] **NAME-180**: If a file recorded for a disc is not in its reachable save folder when its tags are to be rewritten, then Naming shall write the disc's other files and shall not keep the operation pending for that file.
- [x] **NAME-065**: When a naming result is applied to the audio-file part of a disc, Naming shall have moved only the copied files that lacked names, and shall leave copied files that already had names in the folders and under the file names they were placed with.
- [x] **NAME-061**: When a naming result has been applied to a part of a disc, files of that part placed afterwards shall be placed and tagged according to that result, including files that were encoded before it was applied.
- [x] **NAME-097**: When a naming result is applied to the audio-file part of a disc, Naming shall record in the disc record, for every audio file of that part that the disc record marks as lacking names, whether or not it has been placed, the track number and title that result gives it.
- [x] **NAME-098**: When File-disc copy hands Naming the working copy of a copied audio file that lacks names and whose part has an applied naming result, Naming shall write into that copy the fields that result offers (NAME-056 for a picked release, NAME-058 for "Use this name anyway"), each only where the file's own field is empty.
- [x] **NAME-099**: When File-disc copy asks for the name of an audio file that it has read after a naming result was applied to the file's part and that lacks names, Naming shall record in the disc record the track number and title that result gives the file and return them.
- [x] **NAME-100**: Naming shall record a track number and title given by a naming result only for an audio file that the disc record marks as lacking names.
- [x] **NAME-103**: When File-disc copy hands Naming a library file that was placed without names and whose part has an applied naming result, Naming shall have the fields that result offers written into it, each only where the file's own field is empty, by the copy-then-replace of NAME-064.
- [x] **NAME-104**: When files named by "Use this name anyway" lack a cover or year, Naming shall treat them for fill-in as one group under the typed artist and album and apply NAME-053 and NAME-054 to that group.
- [x] **NAME-105**: When Naming applies a "Use this name anyway" answer for an audio-file disc, Naming shall start the fill-in of NAME-104 itself, for the files that took the typed name whether they are already in the library, are being placed or are placed afterwards.
- [x] **NAME-106**: Naming shall leave files that kept their own album and artist out of the group of NAME-104 and fill them in by their own groups.
- [x] **NAME-107**: If "Use this name anyway" was chosen with no artist typed, then Naming shall make no fill-in search for the group of NAME-104.
- [x] **NAME-108**: Naming shall make no fill-in search for files named from a picked release; their cover and year come from that release.
- [x] **NAME-109**: When a disc lookup or a text search ends without an answer, Naming shall give its cause as one of: the lookup site answered with an error, with its HTTP status; no connection to the site could be made; or the site did not answer in time.
- [x] **NAME-110**: While a text search is trying again after a failed request, Naming shall report the number of the attempt and the number of attempts allowed.
- [x] **NAME-111**: When a text search given both an album and an artist finds no match, Naming shall search once more with the album and artist exchanged, and shall return any matches found marked as found with the two exchanged.
- [x] **NAME-062**: Before starting to apply a naming result to a part of a disc, Naming shall record the operation as pending on that part in the disc record, and shall clear it when the operation ends.
- [x] **NAME-063**: When the save folder becomes reachable or the app starts while a naming operation is pending for a disc, Naming shall complete that operation.
- [x] **NAME-066**: Naming shall not record the adding of missing cover and year to copied files as a pending operation; if it is interrupted, the files not yet reached shall simply remain without the added fields.
- [x] **NAME-064**: Naming shall change the tags of a file in the library only by handing the change to Library to apply to a copy that then replaces the original, and shall never modify a library file in place.

## Tag format

- [x] **NAME-070**: Naming shall write the tags of MP3 files the app itself encodes as ID3v2.3 with text encoded as UTF-16, together with an ID3v1 tag, and shall not write ID3v2.4 to them.
- [x] **NAME-078**: When adding missing fields to a copied MP3 file that already has an ID3v2 tag, Naming shall add them to that tag in its existing version and shall not convert the tag to another version or remove any of its existing frames.
- [x] **NAME-079**: When adding missing fields to a copied MP3 file that has no ID3v2 tag, Naming shall write them as an ID3v2.3 tag.
- [x] **NAME-071**: Naming shall write FLAC tags as Vorbis comments.
- [x] **NAME-072**: Naming shall write into each MP3 and FLAC file it tags the title, artist, album artist, album, track number and total, disc number and total, year and genre, where known.
- [x] **NAME-073**: When a cover is available, Naming shall embed in each MP3 exactly one front-cover JPEG no larger than 600×600 pixels.
- [x] **NAME-074**: When a cover is available, Naming shall embed in each FLAC exactly one front-cover JPEG no larger than 1200×1200 pixels.
- [x] **NAME-075**: When a cover exceeds the size limit for the file type it is embedded in, Naming shall scale it down preserving its aspect ratio; a cover within the limit shall be embedded at its own size.
- [x] **NAME-084**: Naming shall scale covers through an image-scaling capability supplied to it, and shall embed a cover only after it is within the size limit for the file's format.
- [x] **NAME-076**: When a cover is not a JPEG, Naming shall convert it to JPEG before embedding.
- [x] **NAME-077**: Naming shall write the original, unsanitised names into tags, not the file-system-safe forms used for paths.

## Online etiquette

- [x] **NAME-080**: Naming shall send at most one online request per second across the whole app.
- [x] **NAME-081**: Naming shall identify itself in every online request with the user-agent `<app name>/<app version> ( https://github.com/CoderCoco/cd-util )` and shall put no other information in it.
- [x] **NAME-082**: Naming shall fetch a cover from the Cover Art Archive for the chosen release, and if that release has none, or the site refuses it with HTTP 403, for its release group.
- [x] **NAME-083**: If a cover download fails, then Naming shall let the disc complete without a cover and retry the cover with the discs awaiting an answer.
- [x] **NAME-168**: If the site refuses a release's cover with HTTP 403 and no cover is received for its release group, then Naming shall treat the cover download as failed, not as there being no cover.
- [x] **NAME-088**: Naming shall not treat a disc's own successful name lookup as the successful online request that retries that disc's failed cover download.
- [x] **NAME-112**: While the app runs, Naming shall hold each release it has received with its tracks, from a disc-ID lookup, a listing or a fetch, and shall not request that release by its identifier again.
- [x] **NAME-113**: While the app runs, Naming shall answer a text search identical to an earlier one that found releases without sending the search again, and shall send again a search that found none or got no answer.
- [x] **NAME-114**: When a text search answer gives every disc of a release fewer tracks than are needed, Naming shall not request that release's tracks.
- [x] **NAME-115**: When two or more releases whose tracks a search needs share a release group, Naming shall request them by listing that group's releases with their tracks, up to 100 to a request.
- [x] **NAME-116**: When a release group's list runs past one request, Naming shall request the next part only while the last part supplied at least two needed releases and at least two are still missing, and shall request each release still missing by its identifier.
- [x] **NAME-117**: When an online request is answered with HTTP status 500, 503 or 429 and the answer says why, Naming shall log that explanation with the request.

## The cover of an audio CD

- [x] **NAME-160**: Naming shall give the cover standing of an audio CD's tracks as found, with the picture, where their applied naming result has a cover; else downloading while a cover is coming; else looking while Naming's work for them is running; else not found where they have a naming result; and as none otherwise.
- [x] **NAME-161**: While a cover is downloading and the site states its length, Naming shall say what whole percentage has arrived, and shall report each change of cover standing.
- [x] **NAME-162**: When asked to search for a cover by a text, Naming shall ask MusicBrainz for releases in which every word of the text is in the release title or the artist, and shall take one release of each release group before the others.
- [x] **NAME-163**: When searching for a cover, Naming shall ask the Cover Art Archive for each release's front cover at 1200 pixels and shall offer each different picture at least 600 pixels wide and 600 high as it arrives, ending after 8 pictures or 12 releases.
- [x] **NAME-164**: If two requests in a row of a cover search get no answer, a picture refused with HTTP 403 counting as an answer, or the release search gets none, then Naming shall end the search, and shall say it was not answered where it offered no picture.
- [x] **NAME-165**: When asked to use a picture as a disc's cover, Naming shall record it, converted to a JPEG of at most 1200 by 1200, as the cover of the audio tracks' applied naming result, leaving its names, source and status, and shall write it into the disc's library files as a tag change.
- [x] **NAME-166**: If the picture given cannot be converted, or the audio tracks have no naming result, then Naming shall change nothing and say the picture was not used.
- [x] **NAME-167**: Naming shall not replace a cover the person used with one from an online answer for the same name.

## Marking damaged tracks

- [x] **NAME-130**: Naming shall take a ripped track's damaged audio as the sectors covered by its flagged disagreement and unreadable regions and its stalled ones (NAME-147), counting a sector once however many cover it, and as none where the track matches other rips or the person has said it sounds fine.
- [x] **NAME-131**: When asked to mark a disc's tracks, Naming shall give each ripped track of a finished disc that has damaged audio, and is not named by a rating (NAME-142), a comment tag saying how much of it is guessed or missing, in seconds under one minute and in minutes from one minute, on every library file of the track.
- [x] **NAME-132**: When asked to mark a disc's tracks and a track not settled by ratings (NAME-140, NAME-142) has 750 sectors or more of damaged audio, Naming shall also end its title tag and each of its file names with ` (SCRATCHED)`, and shall leave the album title, artist names and folder names unchanged.
- [x] **NAME-133**: When asked to mark a disc's tracks and a marked track calls for less marking than it has, Naming shall take off what it no longer calls for.
- [x] **NAME-134**: Naming shall not mark or unmark the tracks of a disc whose state is not `finished`, whose save folder is not reachable, or that has a pending rename or retag.
- [x] **NAME-135**: When marking a track is interrupted, Naming shall complete it the next time it is asked to mark that disc's tracks.
- [x] **NAME-136**: When Naming marks or unmarks a library file, it shall change only the title tag's ending and the app's own `Damaged rip:` comment, and shall leave every other tag and picture as it was.
- [x] **NAME-137**: When Naming writes all the tags of a ripped track that is marked, it shall include the track's mark.
- [x] **NAME-138**: When asked to mark a disc's tracks with marking turned off, Naming shall take off every mark.

## Looking again

- [x] **NAME-150**: When a disc-ID lookup for names is answered, Naming shall record on the audio part how it matched, the number of albums offered and the number fitting every track length, and shall clear any cause of an earlier lookup without an answer.
- [x] **NAME-151**: When asked to look again at an audio disc that needs a name or awaits an answer, Naming shall make the disc-ID lookup again, apply its answer as for any lookup, and complete when it has.
- [x] **NAME-152**: If looking again at a disc that needs a name gets no answer, then Naming shall keep the status and the candidates, record the cause, and set no retry.
- [x] **NAME-153**: If asked to look again at a disc whose audio part neither needs a name nor awaits an answer, then Naming shall make no request.
- [x] **NAME-140**: While every section of a track is rated 1, Naming shall give the track no label and no damage comment.
- [x] **NAME-141**: While some section of a track is not rated and none is rated 3 or more, Naming shall take the track's damaged audio from all its flagged regions, those rated 1 or 2 included, a section split into pieces being rated only when every piece is.
- [x] **NAME-142**: When asked to mark a disc's tracks and a track has a section or piece rated 3 or more, Naming shall end its title tag and file names with ` (FLAWED)`, ` (DAMAGED)` or ` (RUINED)` for a worst rating of 3, 4 or 5, in place of any other label, whatever its audio, and whether or not every section is rated.
- [x] **NAME-143**: While a track is labelled by a rating, its damage comment shall say the rating out of 5 and its word, and that 5 is the worst.
- [x] **NAME-144**: When Naming changes the label of a title or file name, it shall take off only labels the app adds, and shall keep label words that are part of the song's real title.
- [x] **NAME-145**: When asked to mark a disc's tracks and a track's files are labelled ` (SONG DAMAGED)`, Naming shall replace that label with the one the track now calls for.
- [x] **NAME-146**: While every section of a track is rated and the worst rating is 2, Naming shall give the track no label and a comment tag saying it has slight defects, nothing major, rated 2 of 5.
- [x] **NAME-147**: Naming shall count the sectors of a region recorded as stalled among the track's damaged audio (NAME-130), whatever the kind of the region.

## Genre

- [x] **NAME-170**: Naming shall take a track's genre from the MusicBrainz genres of its recording on the release used, else of that release, else of its release group, and shall give the track none where all three are empty.
- [x] **NAME-171**: From the first of those that has genres, Naming shall take the one with the most votes, and of equals the first alphabetically, and shall capitalise each of its words.
- [x] **NAME-172**: Naming shall ask for genres within the release requests it already makes and shall make no request for genres alone, except under NAME-176.
- [x] **NAME-173**: When the lookup of NAME-014 is confident and its album title equals the on-disc album title, Naming shall add that release's genres to the naming result.
- [x] **NAME-174**: Naming shall write one genre into each file whose track has one, as `TCON` and, where ID3v1 lists it, the ID3v1 genre in MP3, and as `GENRE` in FLAC.
- [x] **NAME-175**: When Naming fills fields into a copied audio file, it shall add the genre only where the file's genre is empty, and shall not start a search because a genre is missing. In the fill-in of NAME-053 the genre shall be that of the release's track with the file's title.
- [x] **NAME-176**: When the app starts, for each disc whose applied result names a release and records no genre lookup, Naming shall ask for that release once, record the genres, and have the disc's files retagged, leaving names, cover and status as they are.
- [x] **NAME-177**: If a request of NAME-176 is not answered, then Naming shall leave the result unmarked, shall make no further such request in that pass after two in a row go unanswered, and, 5 minutes after a pass that leaves any disc unmarked, shall go through the unmarked discs again.
- [x] **NAME-178**: While discs are being looked up under NAME-176, the wait between passes included, Naming shall report how many of those discs are done and how many there are, how many of their songs are done and how many there are, the album being done with how many of its songs have had their files tagged, whether the wait between requests is longer than 5 seconds and, between passes, when the next pass starts, and shall report nothing once none is left.
- [x] **NAME-179**: Between two requests of NAME-176, Naming shall wait 5 seconds, a wait it shall double, up to 60 seconds, after a request that is not answered or is answered only after a repeat of NAME-089, and halve, to no less than 5 seconds, after one answered at once; during the wait other online requests shall go out as usual.

## Editing songs

- [x] **NAME-181**: When asked to change the songs of a part of audio tracks that has an applied result, Naming shall record each given song's title, track artist and genre in the result, mark the result as supplied by the person with its songs edited, and apply it (NAME-060), leaving the album's names, year, disc number and cover as they were.
- [x] **NAME-182**: When a changed song is given a blank title, Naming shall title it `Track NN`; a blank artist, or one equal to the album artist, shall be recorded as none of its own; and a blank genre as no genre.
- [x] **NAME-183**: When asked to change songs and nothing given differs from the applied result, Naming shall change nothing.
- [x] **NAME-184**: When songs have been changed, Naming shall ask for no genres for that result.
- [x] **NAME-185**: When Use this name anyway is applied to a part of audio tracks whose applied result has edited songs, Naming shall keep each song's title, track artist and genre.
