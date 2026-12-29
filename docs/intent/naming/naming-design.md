---
parent: high-level-design
prefix: NAME
---

# Naming

## Context and Design Philosophy

Naming decides what a disc and its tracks are called, and writes that into the
files so any player shows it. It is the only component that uses the network.

Two leans shape it. Names come from the nearest trustworthy source first: the
disc or its files, then an online database, then the person. And a wrong name
applied silently is worse than no name: a placeholder is obviously a
placeholder, while a mislabelled album looks finished. So Naming applies a name
on its own only when the match is confident, and otherwise hands the question to
the person with whatever candidates it found.

Naming never delays reading. It runs alongside, and its result is applied
whenever it arrives, including after the disc is complete.

## Scope of a result

A disc may have two parts, its audio tracks and its audio files, and each is
named on its own: a result is obtained for one part and applied only to that
part.

What the person chose is final. Once a part has a result supplied by the person,
no online result ever replaces or alters it; only another choice by the person
does. Confident online results are applied only to parts not yet named.

## What a naming result contains

- Album artist, album title, year, disc number and disc count.
- For each track: title, track artist, number, and genre when one is known.
- A front cover image, when available.
- The source: on-disc text, online, or supplied by the person.
- For online results, the release identifier, so the cover and later lookups
  refer to the same release.

## Audio CDs

Sources are tried in order; the first to produce a confident result ends the
search for names.

### 1. On-disc text

The decoded on-disc text in the disc description is used as it stands; decoding
the CD-Text packs is done once, by Disc handlers. The result is **complete** when it
has an album title, an album artist, and a title for every audio track.
Complete on-disc text is a confident result and no online request is made for
names.

Year, cover and which disc of a set this is are not on the disc. For a disc named
from on-disc text, one online lookup by disc ID is made for those alone; they are
used only when that lookup is itself confident and its album title matches the
on-disc title after normalisation. Otherwise the disc is finished without them. A
disc number that changes the folder moves the files already placed.

### 2. Online lookup by disc ID

MusicBrainz is asked for the disc ID, with the table of contents attached so it
can fall back to an approximate layout match.

| Response | Outcome |
|---|---|
| Exact disc ID match; every release listed has the same album title and album artist after normalisation | **Confident.** One release is used. |
| Exact disc ID match; releases differ in title or artist | Not confident; each distinct album is a candidate |
| Approximate layout matches only; one album alone fits by track length | **Confident.** One release of that album is used. |
| Approximate layout matches only, otherwise | Not confident; each is a candidate |
| No matches | Not confident; no candidates |
| Request failed or timed out | **No answer yet** (below) |

**Fitting by track length.** An approximate match says only that the layouts are
similar. A release **fits** when one of its discs has as many tracks as this one
and every track length is within 2 seconds of this disc's. When the releases
that fit all have the same album title and album artist after normalisation,
that album is the disc's. When two or more albums fit, or none, the person is
asked. A name reached this way is logged as matched by track length. A disc of
one or two tracks is always asked about, since so few lengths can fit an
unrelated album by chance.

**Box sets are set aside first.** A disc reissued inside a multi-disc set is
listed under the set's title as well as its own, which would turn a certain
match into a question. So before the releases are compared, a release made up
of more than one disc is set aside when a single-disc release in the same
answer has the same album artist and, for this disc, the same track titles in
the same order (compared after normalisation). The table above is then applied
to the releases that remain. A multi-disc release that differs in artist or in
any track title stays in, since it may be a different recording of the album,
and when no single-disc release is listed nothing is set aside.

Normalisation for comparison, applied to titles and artists alike: fold case,
remove diacritics, read `&` as `and`, drop a leading "the", then delete
everything that is not a letter or digit, spaces included. `Up-Beat`, `Up Beat`
and `Upbeat` are therefore equal, as are `AC/DC` and `ACDC`.

When several releases agree, the one used is the earliest dated among those with
cover art, or failing that the earliest dated. Year and cover both come from
that one release. A release credited to MusicBrainz's "Various Artists" gives
the album artist `Various Artists`.

Incomplete on-disc text is not thrown away: when the online result is not
confident, any candidate whose album title matches the partial on-disc text is
listed first, and whatever album title and artist the text holds is offered as
suggested text in the question. It is not itself a candidate, and it is not used
in placeholder names or tags.

A failed year-and-cover lookup for a disc already named from its own text does
not unsettle the name: the part stays confident and only the lookup is retried
later.

### 3. The person

A disc with no confident result **needs a name**. Session presents the question;
Naming supplies the candidates and performs the search.

**Search by text.** Given an album name and optionally an artist, Naming
searches MusicBrainz releases by that text and keeps only releases containing a
disc whose track count equals this disc's and whose track lengths each differ
from this disc's by no more than 5 seconds. Results are returned in the
service's relevance order. The person picks one; it becomes the naming result.
When the person picks a candidate, Naming obtains that release by its
identifier for the track titles (see *Asking as little as possible*).

**Use this name anyway.** The typed album and artist become the naming result,
with track titles `Track NN`. This is available whenever an album name has been
typed, whatever a search returned, so a disc that is not in the online database
can always be named. When no artist was typed, the album artist is
`Unknown Artist`, which names the folder and is not written to artist tags. A
disc number typed with it is kept, with no disc count, since the person is not
asked how many discs the set has.

### A pick that cannot be completed

Picking a candidate needs one more request, for the release's track titles. If
that request fails, nothing about the disc changes: it still needs a name, its
candidates stand, and Naming tells its caller the pick did not succeed so that
the person is told and can pick again. A pick is never half applied.

The latest answer wins. A pick takes a few seconds to fetch, and in that time
the person can close the question, reopen it and answer differently. An earlier
pick whose release arrives after a later answer for the same part is dropped,
whatever order the replies come in, so a slow reply can never put back a name
the person has already replaced.

### No answer yet

A failed or timed-out request (10-second timeout) means nothing is known, which
is different from "no match". The disc keeps its placeholder name and is marked
for retry. Retries happen when the app starts, when the disc is inserted again,
and after any other online request succeeds. Each such disc is retried at most
once per app start on these occasions, except that inserting the disc always
retries it.

A disc-ID lookup for names that gets no answer is also retried on its own, 30
seconds later, then 2 minutes after that, then 10 minutes after that, for as
long as the disc is still awaiting an answer. Each disc gets one such series per
run of the app. Opening the disc's naming question retries it too.

When a retry produces a confident result it is applied;
when it produces "not confident", the disc joins the needs-a-name list.

## The cover of an audio CD

The cover of an audio CD's tracks is the front cover of their applied naming
result, kept in the disc record with it. While Naming gets one it says how the
disc stands:

| Standing | When |
|---|---|
| Found | The applied result has a cover |
| Downloading | A cover is coming, with the share received where the site states its length |
| Looking | Naming's work for the disc is running and no cover is coming yet |
| Not found | The disc has a name, no cover, and no work for it is running |

A disc with no name, and none being looked up, has no standing: there is nothing
to attach a picture to.

### Searching for a picture

The person can look for a cover while the disc is read. They give an album and
artist as one text. MusicBrainz is asked for releases in which every word of the
text appears, each in the release title or the artist. One release of each
release group comes first, then the rest. Each is asked for its front cover at
1200 pixels from the Cover Art Archive, and a picture at least 600 pixels wide
and 600 high is offered as soon as it arrives. The search ends after 8 pictures,
12 releases, or two requests in a row with no answer. A refused picture is an
answer: the search goes on to the next release. The same picture is offered
once. Requests leave through the shared gate under the rules of *Online
etiquette*, and reading never waits for them.

### Using a picture

A picture the person uses, found by the search or read from a file of theirs, is
converted to a JPEG of at most 1200 by 1200 and recorded as the cover of the
applied naming result. The name, its source and the naming status stay as they
are. It is applied as a tag change (*Applying a naming result*), so files already
in the library are rewritten and files placed later carry it. An online answer
for the same name never replaces it; a different album picked by the person
brings that album's cover.

## Genre

Players and car stereos group songs by genre, so each file carries one when
MusicBrainz knows it. No other online source supplies a genre, and the person is
never asked for one, though they can type one (*Editing songs*).

A genre belongs to a track of the naming result and is chosen from the release
used, in this order:

1. the genres of the track's recording,
2. else those of the release,
3. else those of its release group.

From the first of these that has any, the one with the most votes is taken, and
of equals the first alphabetically. Its words are capitalised (`country` is
written `Country`, `hip hop` is `Hip Hop`). A file carries one genre. A track
with none anywhere is written without one.

Genres come with the requests Naming already makes for releases, so they cost no
extra request. A disc named from complete on-disc text takes its genres from the
lookup made for year and cover, under the same test of confidence. **Use this
name anyway** gives no genre, its fill-in of cover and year included.

A copied file is given a genre only when its own genre field is empty, whenever
Naming fills other fields into it from a release. A missing genre alone does not
start a search. When a fill-in names no track for a file, the genre is that of
the release's track with the file's title, and none where no title matches.

The genre is written as `TCON` and the ID3v1 genre byte in MP3 (ID3v1 holds only
its own fixed list; a genre outside it is left out of that tag alone), and as
`GENRE` in FLAC.

### Discs named without genres

A disc whose applied result names a release, and was recorded without genres
having been looked up, has its release asked for once more. The genres found are
recorded on the result and written into the files as a tag change. Names, cover
and naming status stay as they are. This runs at start, one disc at a time
through the shared gate. Two unanswered requests in a row end a pass. While a disc
is still to be asked about, another pass starts 5 minutes later, so a busy server
is waited out without the app being started again. Naming reports how many of
these discs are done and, between passes, when the next one starts, for the window
to show: the pass takes minutes and writes into the person's files. A release is
asked for once for all its songs, so what moves song by song is the tagging, and
the count of songs is of files written.
Nothing waits for these genres, so the requests are spaced well beyond the gate's
one a second, further still while the server is busy. The wait is made before a
request reaches the gate, so the lookup for a disc in the drive is not behind it.
A result records that its genres were looked up, so a release that has none is
not asked for again.

## Editing songs

An album MusicBrainz does not list is named with `Track NN` titles and no
genres. The person can give each song of a named audio CD its own title, artist
and genre, with or without the disc. A named disc whose names came from online
or on-disc text is edited the same way, to put a wrong title right. A disc with
no name is named first; audio-file discs keep their files' own information.

The edits go into the applied naming result, which becomes one supplied by the
person, so no online answer and no later genre lookup alters it. The album
name, year, disc number and cover stay as they are. Saving is applying a naming
result (below): files are renamed and retagged, and a save folder that is away
leaves the change pending.

| Field left empty | Outcome |
|---|---|
| Title | `Track NN` |
| Artist | The album artist, as for a song with none of its own |
| Genre | No genre in the file |

A title is the song's real title. The damage label of *Marking damaged tracks*
is not part of it: it is neither shown for editing nor lost by saving, and
follows the new title in the tag and the file name.

**Wrong album? afterwards.** Picking a listed album replaces every song with
that release's. **Use this name anyway** renames the album only: it keeps the
songs' titles, artists and genres, where the person has edited them.

## Audio-file discs

### Information already in the files

Files that have names are placed using their own information; no online request
is made to name them. File-disc copy records whether the part needs a name;
Naming's work for the part is the fill-in and any naming question.

### Filling in what is missing

Naming adds information to copied files only where a field is empty. A field
with a value is never changed.

- **Albums missing a cover or year.** Files are grouped by album artist and
  album. For each group Naming searches MusicBrainz by those two names. The
  cover and year are added only when exactly one release matches by normalised
  title and artist and has a disc whose track count equals the number of files
  in the group. Zero or several matches: nothing is added.
- **Discs that need a name.** The typed album and artist are searched as for
  audio CDs, comparing against the number of audio files on the disc and their
  durations in file path order. Picking a release offers artist, album, title,
  track number, year and cover to every file, and each file takes only the
  fields it lacks. Files that lacked names move to the album's folder under
  their library names. Files that already had names stay where they were
  placed.
- **Use this name anyway** offers artist and album, and track number from file
  order, on the same empty-fields-only basis. Files that lacked names move to
  the album's folder and keep their own file names.

When the audio-file part is renamed, Naming works out each file's track number
and title and gives them in the rename request, pairing files with a release's
tracks in file order. For **Use this name anyway**, each file's title is its own
file name without extension and its number is its position in file order.

Formats whose tags cannot be written are placed and renamed like the others but
left untagged; the disc's entry notes it.

Details that fix the outcome:

- A group is every named file on the disc sharing an album artist folder and
  album, not just the ones missing something; the track-count test uses the
  whole group, and "exactly one release" is judged after that test.
- "File order" means full relative path, case-insensitive, with numbers compared
  by value (`Track 2` before `Track 10`), as one sequence across all folders.
- Adding a missing cover or year is not a pending operation. If it is
  interrupted, the files not yet reached stay as they were; each file is always
  whole.
- A copied MP3 keeps the tag version it came with; missing fields are added to
  it. Only a file with no ID3v2 tag at all is given an ID3v2.3 one. The
  car-stereo tag format is a rule for files the app encodes itself.

## Applying a naming result

Applying a result to a disc means, for every file of that disc already in the
library and every file placed later:

1. Library moves it to the path the new names give.
2. Tags and cover are rewritten.

For the audio-file part, "every file placed later" includes files still being
copied or waiting for the save drive when the name is chosen, and files placed
after the app has been restarted. So when a result is applied to that part,
Naming writes into the disc record, for every file that lacks names, the track
number and title the result gives it. Whether a file lacks names is noted on
the record by File-disc copy when it reads the file, so it is known for files
not yet in the library and stays true after the file's tags have been filled
in. A file read only after the name was chosen is given its number and title
when File-disc copy asks for them. File-disc copy places such a file from
what the record says: in the album's folder under its library name, after
Naming has written the result's fields into the working copy, each only where
the file's own field is empty.

A file whose placement was already under way when the name was chosen arrives
in the album's folder without the name's fields; File-disc copy hands it back
to Naming as soon as it lands, and the fields are written then. Files named by
"Use this name anyway" carry no cover or year of their own, so they go through
the same fill-in as files that came with names: one search for the typed artist
and album, used only when exactly one release fits.

Both are recorded as a pending operation in the disc record before they start.
An interrupted operation is completed as soon as it can be: when the save drive
returns, or on the next start. A recorded file that the person has removed from
a reachable save folder is passed over, so the other files are still written and
nothing stays pending for it.

**Tag writes never modify a library file in place.** Naming hands Library the
change to make; Library copies the file to a `.part` file beside it, the change
is made to the copy, and the copy replaces the original. A save-drive drop
mid-write therefore cannot leave a damaged file, and all writing to the save
drive stays with Library.

## Tag format

| | MP3 | FLAC |
|---|---|---|
| Container | ID3v2.3 (text as UTF-16) plus ID3v1 | Vorbis comments |
| Fields | Title, artist, album artist, album, track n/total, disc n/total, year, genre | Same |
| Cover | One front-cover JPEG, at most 600×600 | One front-cover JPEG, at most 1200×1200 |

Covers larger than the limit are scaled down preserving aspect ratio; smaller
ones are used as they are. Non-JPEG covers are converted.

Copied files in other formats are tagged in whatever native form the tagging
library writes for that format.

## Marking damaged tracks

A track the app had to guess at, or the person rated badly, says so to whoever
plays it. Only tracks are marked; album titles, artist names and folders never
are. The label follows the song name in the title tag and the file name, which
is what car players show.

**Ratings come first.** The worst rating among a track's sections and pieces
decides:

| Ratings | Label | Comment tag |
|---|---|---|
| Worst is 3 | ` (FLAWED)` | `Damaged rip: rated 3 of 5 (flawed), where 5 is the worst.` |
| Worst is 4 | ` (DAMAGED)` | the same, for 4 (damaged) |
| Worst is 5 | ` (RUINED)` | the same, for 5 (ruined) |
| Every section rated, worst is 2 | None | `Slight defects, nothing major: rated 2 of 5, where 5 is the worst.` |
| Every section rated 1 | None | None |

A rating of 3 or more applies at once. A rating of 1 or 2 takes nothing off while
any section or piece is still not rated: the track is then treated as not rated.

**A track not rated** goes by its audio. What counts is audio that was voted on
(the reads disagreed and the most common was kept) or left silent because it
could not be read. Audio read once and never compared is not known to be wrong
and does not count. A track that matches other rips, one rebuilt from the repair
database included, has correct audio and counts nothing, as does a track the
person has said sounds fine.

| Damaged audio in the track | Marking |
|---|---|
| None | None |
| Under 10 seconds | A note in the comment tag |
| 10 seconds or more | The note, and ` (SCRATCHED)` after the song name |

The note reads `Damaged rip: about 36 s of this track is guessed or missing, so
it may click or skip.`, in minutes from one minute up.

The label words are in one place (`Damage`). Only the app's own labels are ever
taken off: label words that are part of a song's real title stay. Files labelled
` (SONG DAMAGED)` are recognised and moved to the label they now call for.

A disc's tracks are marked once its reading has finished, never while tracks are
still being checked. Marking is brought up to date when a disc finishes, when the
person rates a section, and, for work left pending, when the app starts and when
a save folder returns. A track whose files cannot be changed
then, for being in use or for a name already taken, stays pending and does not
hold up the others.

The disc record holds, for each track, what its files are marked with, so names
given later (a rename, a re-read) carry the mark until it is brought up to date.
Marking a file already in the library changes its title and the app's own comment
and leaves every other tag as it is, so taking the mark off restores the file.

`LabelDamagedTracks` in `settings.json`, true unless set otherwise, turns marking
off: set to false, the app takes every mark off at its next start, by marking
every finished track pending (`../data-versions/data-versions-design.md`).

| Decision | Choice | Alternatives considered and why not |
|---|---|---|
| Labels | One word each, after the song name | Before the name, which sorts and reads badly; longer phrases, which car screens cut off |
| Partial ratings | A bad rating counts at once, a good one only when all are rated | Waiting for every section, which hides a known bad song; trusting a single good section, which unlabels unheard damage |

## Online etiquette

- At most one request per second across the whole app.
- One request at a time: the next is not sent until the one before it has its
  final answer, including any repeats after a busy answer.
- A server that answers "busy" (HTTP 503), "too many requests" (429) or with a
  server error (500) is
  asked again after 2, then 4, then 8 seconds, with nothing else sent meanwhile.
  These services answer busy for a moment far more often than they are down,
  and one busy answer should not leave a disc unnamed. A fourth such answer
  counts as a failed request.
- Requests carry a user-agent of the form `Name/Version ( contact )`, where the
  contact is the address of the project's public web page,
  `https://github.com/CoderCoco/cd-util`. MusicBrainz asks every client for a
  contact and throttles those without one. Nothing else goes in it: nothing
  about the person, the machine or the disc.
- Covers come from the Cover Art Archive for the chosen release, falling back
  to its release group when the release has none or the site refuses it
  (HTTP 403). A refusal is not proof that there is no cover: where the group
  yields none either, the download has failed.
- A cover that fails to download is not retried in a loop: the disc completes
  without one and is retried with the other "no answer yet" discs. The success of
  that disc's own name lookup does not count as the request that triggers the
  retry.

### Asking as little as possible

Every request counts against the services' limits, so Naming asks only for what
it does not already hold.

A search names releases without their track lengths, so their tracks are asked
for afterwards:

- A release whose every disc has, according to the search answer, fewer tracks
  than are needed cannot fit and is not asked for. More tracks than needed does
  not rule a release out, since the answer may count data or hidden tracks.
- Releases sharing a release group are asked for together, by listing the
  group's releases with their tracks (up to 100 a request). A release alone in
  its group is asked for by its identifier.
- A group's list can run over several requests. Naming reads the next one only
  while the last one supplied at least two wanted releases and at least two are
  still missing; whatever is left is asked for by identifier. So a group never
  costs more than one request beyond asking for each release singly.

For as long as the app runs, Naming holds every release it has been given with
its tracks, whether from a disc-ID lookup or a search, and every text search
that found something. So a pick from the results or candidates, and a repeated
search, send nothing. A search that found nothing, and any request that failed,
is asked again.

A busy answer's own explanation is logged with the request, so that the log
tells a busy server apart from too many requests.

Covers are scaled, and converted to JPEG when they are not, through an
image-scaling capability supplied to Naming, so the rules about size can be
tested without real image work.

## What a lookup answered, and looking again

The disc details say what MusicBrainz answered, so each answered disc-ID lookup
for names records how it matched, how many albums it offered and how many of
them fit every track length.

The person can have a disc looked up again while it needs a name or awaits an
answer. An answer is taken as that of any lookup. No answer leaves a disc that
needs a name as it was, with the cause recorded and no retry set: the person has
asked once, and the candidates already found still stand.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| When to name automatically | Complete on-disc text, or an exact disc ID match whose releases all agree | Take the top online result; always ask | The top result of an approximate match is wrong often enough to mislabel albums unnoticed. Always asking defeats unattended ripping. |
| On-disc text vs. online | Complete on-disc text wins and suppresses the name lookup | Prefer online when both exist | The disc's own text is the publisher's; preferring it avoids a network dependency for discs that do not need one. |
| Filtering text search | Track count equal, every length within 5 seconds | Title match only | Album names are shared across editions and artists; the disc's own shape is the best available discriminator. |
| Tag version for MP3 | ID3v2.3 plus ID3v1 | ID3v2.4 | Older car stereos and portable players ignore v2.4 tags. |
| MP3 cover size | At most 600×600 JPEG | Embed at original size | Large or non-JPEG embedded covers are a common cause of players showing no art. |
| Filling in copied files | Empty fields only | Overwrite with online data | What someone deliberately tagged is more trustworthy than a match. |
| Cover-only fill-in | Only on exactly one matching release | Best match | Wrong cover art on an otherwise correct album is a silent error. |
| A refused (403) release cover | Try the release group's cover; retry later if that yields none | Retry the same picture only; record that there is no cover | The archive can refuse one picture of an album for as long as it is asked, while the group's picture downloads. A refusal may also lift, so it does not settle the question. |
| Rewriting tags | Copy, modify, replace | Modify in place | In-place rewrites shift file contents; an interruption on a USB stick corrupts the file. |
| Failed request | "No answer yet", retried later | Treat as no match and ask the person | A network blip would otherwise turn a whole session into questions. |
| A "busy" or server-error answer | Ask again after 2, 4 and 8 seconds | Treat it as a failed request at once; retry without limit | The lookup services shed load for seconds at a time; three spaced repeats get through nearly always and cost at most 14 seconds. Unlimited retries would hammer a service that is really down. |
| Tracks of search results | One listing per release group, singly for a lone release | One request per result; one search query naming every identifier | A search for an album mostly returns editions of one release group, so a listing replaces several requests with the same data. A search answer carries no track lengths. |
| Holding answers | In memory for the run | On disk; not at all | A pick straight after a search asks for a release just received. A fresh start picks up corrections made in the online database. |
| Narrowing a search by track count | Drop only releases with too few tracks, from the answer already received | Put the count in the query; require an equal count | A query change alters which releases are ranked in the results. An equal count could drop a release whose count includes a data track. |
| Approximate matches | Apply one when a single album fits every track within 2 seconds | Always ask; accept the 5 seconds the text search allows | Many pressings have no disc ID on record although their album is listed with the same lengths. Here nothing the person typed narrows the choice, so the lengths must agree more closely than for a search. A wrong name is corrected with *Wrong album?*. |
| Retrying an unanswered disc lookup | 30 seconds, 2 minutes and 10 minutes later, and when the question is opened | Wait for another request to succeed; retry without end | An overloaded service usually recovers within minutes, often while no other request is made. Three spaced retries add little load. |
| Contact in the user-agent | The project's public web page | No contact; an email address | Without a contact MusicBrainz answers "busy" far more often. A project page satisfies its rule without putting a personal address in every request. |
| A disc also listed inside a box set | Set the multi-disc release aside when a single-disc release has the same artist and track titles | Ask the person whenever titles differ; always prefer the earliest release | The disc in hand carries its own album's name, not the set's; asking for every reissued album stalls the stack. Requiring the same artist and track titles keeps a different recording from being set aside. |
| Tagging library | TagLibSharp | Hand-written tag writers | Covers every audio format the app copies. |
| Genre source | MusicBrainz genres: recording, then release, then release group | A second online service; asking the person; the artist's genres as a last resort | The requests are already made and need no key. An artist's genres describe a career, not the song, and are often wrong for it. |
| Genres per file | One, the most voted | All of them | Many players and car stereos show or group by one genre only. |
| Online source | MusicBrainz and Cover Art Archive | Commercial metadata services | No account or key, lookup by disc layout, open data. |

| Which discs can have a cover searched for | Audio CDs that have a name | Also unnamed discs; also audio-file discs | A picture is part of a naming result, so an unnamed disc has nowhere to keep it. Audio files come with their own art, which is never overwritten. |
| Size of a searched picture | At least 600×600, fetched as the 1200 thumbnail | Offer any size; fetch originals | 600 is the MP3 cover size; 1200 is the FLAC one, and originals can be many megabytes. The Archive's listing gives no sizes, so each picture is measured after it arrives. |
| Size of a picture from the person's file | Any size | Refuse under 600×600 | It is the person's own choice of picture. |
| Search text | One text, each word matched against title or artist | Two boxes; the text as a title only | The words of an album and its artist can be typed in any order into one box. |

## Open Questions & Future Decisions

### Deferred
1. Whether the 5-second track-length tolerance is right across pressings.

## References

- `docs/high-level-design.md`
- `docs/intent/library/library-design.md`
- `docs/intent/disc-record/disc-record-design.md`
- MusicBrainz API: https://musicbrainz.org/doc/MusicBrainz_API
- Cover Art Archive API: https://musicbrainz.org/doc/Cover_Art_Archive/API
