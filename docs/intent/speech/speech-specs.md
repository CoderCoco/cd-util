# Speech to Text — Specs

Design: `speech-design.md`

SPEECH-001 and SPEECH-016 are verified by inspection.

- [x] **SPEECH-001**: Speech to text shall perform recognition entirely on the local computer and shall send no audio or transcript over the network.
- [x] **SPEECH-002**: When asked to listen, Speech to text shall record from the system's default input device at 16 kHz mono.
- [x] **SPEECH-003**: While listening, when 1.5 seconds of silence follow speech that has been heard, Speech to text shall stop recording and transcribe.
- [x] **SPEECH-017**: Speech to text shall count a 100-millisecond stretch of microphone audio as speech when its root-mean-square level is above -40 dB relative to full scale, and as silence otherwise.
- [x] **SPEECH-018**: While listening, Speech to text shall measure elapsed time and silence in audio received from the microphone.
- [x] **SPEECH-004**: While listening, when the person stops it after speech has been heard, Speech to text shall stop recording and transcribe what was recorded.
- [x] **SPEECH-019**: If the person stops a listen before any speech has been heard, then Speech to text shall return `NothingHeard` without transcribing.
- [x] **SPEECH-005**: While listening, when 15 seconds have elapsed since recording started, Speech to text shall stop recording and transcribe.
- [x] **SPEECH-006**: If no speech is heard within 5 seconds of recording starting, then Speech to text shall stop and return `NothingHeard` without transcribing.
- [x] **SPEECH-007**: Speech to text shall never write recorded microphone audio to disk and shall discard it once transcribed.
- [x] **SPEECH-008**: When asked to listen while a listen is already running, Speech to text shall cancel the running one, which returns `Cancelled`, and start the new one.
- [x] **SPEECH-020**: When the cancellation token of a listen is cancelled, Speech to text shall return `Cancelled`.
- [x] **SPEECH-009**: Speech to text shall transcribe with a multilingual Whisper "base" model that ships with the app, detecting the spoken language automatically.
- [x] **SPEECH-010**: Speech to text shall load the speech model at the first listen, before recording starts, and keep it loaded for the rest of the run.
- [x] **SPEECH-021**: While no recording device exists, Speech to text shall not load the speech model.
- [x] **SPEECH-022**: If loading the speech model fails, then Speech to text shall try to load it again at the next listen.
- [x] **SPEECH-024**: If loading the speech model fails, then Speech to text shall return `Failed` with the reason for that listen and shall remain available.
- [x] **SPEECH-011**: When returning transcribed text, Speech to text shall clean it in this order: remove annotations in `[...]`, `(...)` and `*...*`; collapse each run of whitespace to one space; remove surrounding whitespace; then remove one trailing full stop.
- [x] **SPEECH-012**: If the transcribed text is empty after cleaning, then Speech to text shall return `NothingHeard`.
- [x] **SPEECH-013**: If no recording device exists, then Speech to text shall report itself unavailable with the reason and return `NoMicrophone` to any listen request.
- [x] **SPEECH-014**: If Windows denies microphone access, then Speech to text shall report itself unavailable with the reason and return `Failed` with that reason.
- [x] **SPEECH-015**: When recording devices are added or removed, Speech to text shall re-evaluate whether it is available.
- [x] **SPEECH-023**: Speech to text shall raise `AvailabilityChanged` only when its availability changes.
- [x] **SPEECH-025**: While listening, Speech to text shall tell the caller of that listen when recording starts and when turning what was recorded into text starts, and shall say whether no recording device is present.
- [x] **SPEECH-016**: Speech to text shall take no action on transcribed text other than returning it to the caller.
