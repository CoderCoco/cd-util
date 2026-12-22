---
parent: high-level-design
prefix: SPEECH
---

# Speech to Text

## Context and Design Philosophy

When the app asks what an album is, the person is holding a disc and may be away
from the keyboard. Speaking the name is quicker than typing it. This component
turns one short spoken phrase into text.

It is a convenience for filling a text box and nothing more. It never acts on
what it hears: the text it produces is shown, editable, and only used when the
person presses a button. Because the text then feeds a search that tolerates
near-misses, perfect recognition is not required.

Recognition runs entirely on the computer. No audio leaves it.

## Interface

`Listen()` → text, or one of: `NoMicrophone`, `NothingHeard`, `Failed(reason)`,
`Cancelled`.

`IsAvailable` → whether a recording device exists, re-evaluated when devices
change. It also becomes false, with a reason, if
Windows denies microphone access. A model that fails to load does not make
speech unavailable: that listen returns `Failed` with the reason, and the next
listen loads the model again, so the person can simply press the button again. `AvailabilityChanged` is raised only when
availability actually changes.

Text returned by `Listen()` replaces whatever is in the box it was requested
for.

A fake implementation returning scripted results stands in for tests.

## Listening

1. Recording starts on the system's default input device: 16 kHz, mono.
2. Elapsed time and silence are measured in audio received from the
   microphone. Recording stops at the first of:
   - 1.5 seconds of silence after speech has been heard (a 100 ms stretch counts
     as speech when its level is above -40 dB relative to full scale);
   - the person stopping it;
   - 15 seconds elapsed.
3. If no speech was heard at all within 5 seconds, or the person stops before
   any was heard, the result is `NothingHeard` and nothing is transcribed.
4. The recording is transcribed and discarded. It is never written to disk.

Only one listen runs at a time; starting another cancels the first. Cancelling a
listen's cancellation token gives `Cancelled`.

## Transcription

A Whisper model (multilingual, "base" size) ships with the app. It is loaded at
the first listen, before recording starts, and not when there is no microphone;
it is then kept in memory, and a failed load is tried again at the next listen. Language is detected
automatically, since album and artist names are not always in the system
language.

The text returned is cleaned for use as a name, in this order: non-speech
annotations in `[...]`, `(...)` and `*...*` are removed; runs of whitespace
become one space; surrounding whitespace is trimmed; one trailing full stop is
removed. A result that is empty after cleaning is `NothingHeard`.

## Decisions & Alternatives

| Decision | Chosen | Alternatives Considered | Rationale |
|----------|--------|------------------------|-----------|
| Recogniser | Whisper, run locally through `Whisper.net` | Windows online dictation; the legacy offline Windows recogniser | Online dictation depends on a privacy setting being enabled and sends audio off the machine. The legacy recogniser is poor at proper names. |
| Model | Multilingual "base" (about 150 MB), bundled | Larger models; download on first use | Larger models are slower to load and transcribe for little gain on a short phrase. Bundling keeps the app working offline and installable as one folder. |
| Ending a recording | Silence, a click, or a time limit | Click only | Hands may be full; a pause is the natural end of a spoken name. |
| What speech can do | Fill a text box | Search or apply directly | A misheard name applied without review would mislabel an album. |
| Keeping recordings | Never stored | Keep for troubleshooting | Nothing recorded from a microphone should persist. |

## Open Questions & Future Decisions

### Deferred
1. Whether "base" is fast enough on the target machine or "tiny" is needed.

## References

- `docs/high-level-design.md`
- `docs/intent/session/session-design.md`
