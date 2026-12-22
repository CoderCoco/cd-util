using CdUtil.Core.Contracts;
using CdUtil.Core.Speech;
using CdUtil.Tests.Speech.Fakes;

namespace CdUtil.Tests.Speech;

public class SpeechToTextTests
{
    private readonly FakeClock clock = new();
    private readonly FakeMicrophone microphone;
    private readonly FakeSpeechModel model = new();

    public SpeechToTextTests()
    {
        microphone = new FakeMicrophone(clock);
    }

    private ISpeechToText CreateSpeech() => new SpeechToText(microphone, model, clock);

    private sealed class Stages(Action<ListenStage> told) : IProgress<ListenStage>
    {
        public void Report(ListenStage value) => told(value);
    }

    // A hang guard only: no test relies on this time passing.
    private static Task<T> Guard<T>(Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    private static Task Guard(Task task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>A phrase that ends by itself: one second of speech, then silence.</summary>
    private FakeRecording ScriptOnePhrase() => microphone.Script(Audio.Speech(1000), Audio.Silence(10000));

    /// <summary>The recording stopped at the given time on the clock, give or take one 100 ms stretch.</summary>
    private void AssertStoppedAt(int milliseconds)
    {
        Assert.InRange(
            clock.Elapsed,
            TimeSpan.FromMilliseconds(milliseconds),
            TimeSpan.FromMilliseconds(milliseconds + 100));
    }

    /// <summary>
    /// Exactly one transcription was asked for, of the audio the recording delivered from its
    /// start up to the given time, give or take one 100 ms stretch.
    /// </summary>
    private void AssertTranscribedRecordingUpTo(FakeRecording recording, int milliseconds)
    {
        var samples = Assert.Single(model.Transcribed);
        Assert.InRange(samples.Length, Audio.SamplesIn(milliseconds - 100), Audio.SamplesIn(milliseconds + 100));
        Assert.Equal(recording.ScriptedSamples.Take(samples.Length), samples);
    }

    // ---- What is told while listening --------------------------------------------------

    // @spec UI-163
    [Fact]
    public async Task Tells_the_listener_as_recording_starts_and_again_as_transcribing_starts()
    {
        var recording = ScriptOnePhrase();
        var speech = CreateSpeech();
        var told = new List<(ListenStage Stage, int Started, bool Stopped, int Transcribed)>();

        await Guard(speech.ListenAsync(
            CancellationToken.None,
            new Stages(stage => told.Add((stage, microphone.StartCount, recording.IsDisposed, model.Transcribed.Count)))));

        Assert.Equal(
            new[] { (ListenStage.Recording, 1, false, 0), (ListenStage.Transcribing, 1, true, 0) }, told);
    }

    // @spec UI-163
    [Fact]
    public async Task A_listen_that_hears_nothing_is_never_said_to_be_transcribing()
    {
        microphone.Script(Audio.Silence(10000));
        var told = new List<ListenStage>();

        await Guard(CreateSpeech().ListenAsync(CancellationToken.None, new Stages(told.Add)));

        Assert.Equal(new[] { ListenStage.Recording }, told);
    }

    // @spec UI-163
    [Fact]
    public async Task A_listen_whose_recording_is_refused_is_never_said_to_be_recording()
    {
        microphone.DeniedReason = "Denied";
        var told = new List<ListenStage>();

        await Guard(CreateSpeech().ListenAsync(CancellationToken.None, new Stages(told.Add)));

        Assert.Empty(told);
    }

    // @spec SPEECH-013
    [Fact]
    public void Says_whether_there_is_no_recording_device_at_all()
    {
        var speech = CreateSpeech();
        Assert.False(speech.IsMicrophoneMissing);

        microphone.ChangeDevices(false);
        Assert.True(speech.IsMicrophoneMissing);

        microphone.ChangeDevices(true);
        Assert.False(speech.IsMicrophoneMissing);
    }

    // ---- Recording --------------------------------------------------------------------

    // @spec SPEECH-002
    [Fact]
    public async Task Records_from_the_microphone_only_when_asked_to_listen()
    {
        var recording = ScriptOnePhrase();
        var speech = CreateSpeech();
        Assert.Equal(0, microphone.StartCount);

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal(1, microphone.StartCount);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // @spec SPEECH-003
    [Fact]
    public async Task Stops_and_transcribes_after_one_and_a_half_seconds_of_silence_following_speech()
    {
        var recording = microphone.Script(Audio.Speech(1000), Audio.Silence(10000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal("Abbey Road", result.Text);
        AssertStoppedAt(2500);
        Assert.True(recording.IsDisposed);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // @spec SPEECH-003
    [Fact]
    public async Task A_one_second_pause_between_words_does_not_stop_the_recording()
    {
        var recording = microphone.Script(
            Audio.Speech(1000),
            Audio.Silence(1000),
            Audio.Speech(1000),
            Audio.Silence(10000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        AssertStoppedAt(4500);
        AssertTranscribedRecordingUpTo(recording, 4500);
    }

    // @spec SPEECH-003, SPEECH-006
    [Fact]
    public async Task Silence_before_the_first_speech_does_not_stop_the_recording()
    {
        var recording = microphone.Script(Audio.Silence(3000), Audio.Speech(1000), Audio.Silence(10000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal("Abbey Road", result.Text);
        AssertStoppedAt(5500);
        AssertTranscribedRecordingUpTo(recording, 5500);
    }

    // @spec SPEECH-003
    [Fact]
    public async Task Measures_silence_the_same_when_audio_arrives_in_50_millisecond_chunks()
    {
        var recording = microphone.Script(Audio.Speech(1000, 50), Audio.Silence(10000, 50));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        AssertStoppedAt(2500);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // ---- Speech level -----------------------------------------------------------------

    // @spec SPEECH-017
    [Fact]
    public async Task Audio_just_above_minus_40_dB_counts_as_speech()
    {
        // RMS 400 of 32768 full scale is -38.3 dB.
        var recording = microphone.Script(Audio.Tone(1000, 400), Audio.Silence(10000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal("Abbey Road", result.Text);
        AssertStoppedAt(2500);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // @spec SPEECH-017
    [Fact]
    public async Task Audio_just_below_minus_40_dB_counts_as_silence()
    {
        // RMS 250 of 32768 full scale is -42.3 dB.
        microphone.Script(Audio.Tone(20000, 250));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.NothingHeard, result.Outcome);
        AssertStoppedAt(5000);
    }

    // @spec SPEECH-017
    [Fact]
    public async Task Audio_just_below_minus_40_dB_after_speech_ends_the_recording_as_silence()
    {
        var recording = microphone.Script(Audio.Speech(1000), Audio.Tone(10000, 250));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        AssertStoppedAt(2500);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // @spec SPEECH-017
    [Fact]
    public async Task A_single_loud_100_millisecond_stretch_counts_as_speech()
    {
        var recording = microphone.Script(Audio.Silence(1000), Audio.Speech(100), Audio.Silence(10000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        AssertStoppedAt(2600);
        AssertTranscribedRecordingUpTo(recording, 2600);
    }

    // @spec SPEECH-017
    [Fact]
    public async Task Level_is_root_mean_square_so_a_lone_loud_sample_in_a_quiet_stretch_is_silence()
    {
        // One sample of 8000 in each 100 ms stretch of 1600: peak -12 dB, RMS 200 = -44.3 dB.
        microphone.Script(Audio.Clicks(20000, 8000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.NothingHeard, result.Outcome);
        AssertStoppedAt(5000);
    }

    // ---- Other ways a recording ends --------------------------------------------------

    // @spec SPEECH-004
    [Fact]
    public async Task Stops_and_transcribes_what_was_recorded_when_the_person_stops_it()
    {
        var recording = microphone.Script(Audio.Speech(2000), Audio.Pause(), Audio.Speech(30000));
        var speech = CreateSpeech();

        var listen = speech.ListenAsync(CancellationToken.None);
        await Guard(recording.ReachedPause);
        speech.StopListening();
        recording.Resume();
        var result = await Guard(listen);

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal("Abbey Road", result.Text);
        AssertStoppedAt(2000);
        Assert.True(recording.IsDisposed);
        var samples = Assert.Single(model.Transcribed);
        Assert.InRange(samples.Length, Audio.SamplesIn(2000), Audio.SamplesIn(2100));
        Assert.Equal(recording.ScriptedSamples.Take(samples.Length), samples);
    }

    // @spec SPEECH-019
    [Fact]
    public async Task Stopping_before_any_speech_returns_NothingHeard_without_transcribing()
    {
        var recording = microphone.Script(Audio.Silence(1000), Audio.Pause(), Audio.Silence(30000));
        var speech = CreateSpeech();

        var listen = speech.ListenAsync(CancellationToken.None);
        await Guard(recording.ReachedPause);
        speech.StopListening();
        recording.Resume();
        var result = await Guard(listen);

        Assert.Equal(ListenOutcome.NothingHeard, result.Outcome);
        Assert.Empty(model.Transcribed);
        Assert.True(recording.IsDisposed);
    }

    // @spec SPEECH-020
    [Fact]
    public async Task Cancelling_the_token_of_a_listen_returns_Cancelled()
    {
        var recording = microphone.Script(Audio.Speech(1000), Audio.Pause(), Audio.Speech(30000));
        var speech = CreateSpeech();
        using var cancel = new CancellationTokenSource();

        var listen = speech.ListenAsync(cancel.Token);
        await Guard(recording.ReachedPause);
        cancel.Cancel();
        recording.Resume();
        var result = await Guard(listen);

        Assert.Equal(ListenOutcome.Cancelled, result.Outcome);
        Assert.Null(result.Text);
        Assert.True(recording.IsDisposed);
    }

    // @spec SPEECH-018
    [Fact]
    public async Task Time_passing_with_no_audio_received_does_not_end_the_recording()
    {
        var recording = microphone.Script(Audio.Speech(1000), Audio.Silence(500), Audio.Pause(), Audio.Silence(10000));
        var speech = CreateSpeech();

        var listen = speech.ListenAsync(CancellationToken.None);
        await Guard(recording.ReachedPause);
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.False(listen.IsCompleted);
        Assert.False(recording.IsDisposed);
        recording.Resume();
        var result = await Guard(listen);

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // @spec SPEECH-005
    [Fact]
    public async Task Stops_and_transcribes_when_15_seconds_have_elapsed()
    {
        var recording = microphone.Script(Audio.Speech(30000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal("Abbey Road", result.Text);
        AssertStoppedAt(15000);
        Assert.True(recording.IsDisposed);
        AssertTranscribedRecordingUpTo(recording, 15000);
    }

    // @spec SPEECH-006
    [Fact]
    public async Task Returns_NothingHeard_when_no_speech_is_heard_within_5_seconds()
    {
        var recording = microphone.Script(Audio.Silence(20000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.NothingHeard, result.Outcome);
        AssertStoppedAt(5000);
        Assert.True(recording.IsDisposed);
        Assert.Empty(model.Transcribed);
    }

    // @spec SPEECH-006
    [Fact]
    public async Task Speech_that_starts_after_four_and_a_half_seconds_is_heard()
    {
        var recording = microphone.Script(Audio.Silence(4500), Audio.Speech(1000), Audio.Silence(10000));
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal("Abbey Road", result.Text);
        AssertStoppedAt(7000);
        AssertTranscribedRecordingUpTo(recording, 7000);
    }

    // @spec SPEECH-007
    [Theory]
    [InlineData("Abbey Road", ListenOutcome.Text)]
    [InlineData("[music]", ListenOutcome.NothingHeard)]
    public async Task Ends_the_recording_once_it_has_been_transcribed(string transcript, ListenOutcome expected)
    {
        model.Transcript = transcript;
        var recording = ScriptOnePhrase();
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(expected, result.Outcome);
        Assert.Single(model.Transcribed);
        Assert.True(recording.IsDisposed);
    }

    // @spec SPEECH-008
    [Fact]
    public async Task A_new_listen_cancels_the_running_one_and_starts_recording_afresh()
    {
        var first = microphone.Script(Audio.Speech(1000), Audio.Pause(), Audio.Speech(30000));
        var second = microphone.Script(Audio.Speech(1000), Audio.Silence(10000));
        var speech = CreateSpeech();

        var firstListen = speech.ListenAsync(CancellationToken.None);
        await Guard(first.ReachedPause);
        var secondListen = speech.ListenAsync(CancellationToken.None);
        first.Resume();
        var firstResult = await Guard(firstListen);
        var secondResult = await Guard(secondListen);

        Assert.Equal(ListenOutcome.Cancelled, firstResult.Outcome);
        Assert.Null(firstResult.Text);
        Assert.True(first.IsDisposed);
        Assert.Equal(2, microphone.StartCount);
        Assert.Equal(ListenOutcome.Text, secondResult.Outcome);
        Assert.Equal("Abbey Road", secondResult.Text);
        Assert.True(second.IsDisposed);
    }

    // ---- Transcription ----------------------------------------------------------------

    // @spec SPEECH-009
    [Fact]
    public async Task Returns_the_text_the_speech_model_produces_for_the_recorded_audio()
    {
        model.Transcript = "Sigur Rós";
        var recording = ScriptOnePhrase();
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(new ListenResult(ListenOutcome.Text, "Sigur Rós", null), result);
        AssertTranscribedRecordingUpTo(recording, 2500);
    }

    // @spec SPEECH-010
    [Fact]
    public async Task Loads_the_model_on_the_first_listen_and_keeps_it_for_later_listens()
    {
        ScriptOnePhrase();
        ScriptOnePhrase();
        var speech = CreateSpeech();
        Assert.Equal(0, model.LoadCount);

        var first = await Guard(speech.ListenAsync(CancellationToken.None));
        Assert.Equal(1, model.LoadCount);
        var second = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(1, model.LoadCount);
        Assert.Equal(ListenOutcome.Text, first.Outcome);
        Assert.Equal(ListenOutcome.Text, second.Outcome);
        Assert.Equal(2, model.Transcribed.Count);
    }

    // @spec SPEECH-010
    [Fact]
    public async Task Loads_the_model_before_recording_starts()
    {
        model.LoadFailure = "The speech model file is missing";
        ScriptOnePhrase();
        var speech = CreateSpeech();

        await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(1, model.LoadCount);
        Assert.Equal(0, microphone.StartCount);
    }

    // @spec SPEECH-021
    [Fact]
    public async Task Does_not_load_the_model_while_no_recording_device_exists()
    {
        microphone.DeviceExists = false;
        var speech = CreateSpeech();

        await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(0, model.LoadCount);
    }

    // @spec SPEECH-022
    [Fact]
    public async Task Tries_to_load_the_model_again_at_the_next_listen_after_a_failure()
    {
        model.LoadFailure = "The speech model file is missing";
        ScriptOnePhrase();
        var speech = CreateSpeech();
        await Guard(speech.ListenAsync(CancellationToken.None));
        model.LoadFailure = null;

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(2, model.LoadCount);
        Assert.Equal(ListenOutcome.Text, result.Outcome);
    }

    // @spec SPEECH-011
    [Theory]
    [InlineData("  Abbey Road \n", "Abbey Road")]
    [InlineData("Abbey Road.", "Abbey Road")]
    [InlineData(" Abbey Road. ", "Abbey Road")]
    [InlineData("Abbey Road..", "Abbey Road.")]
    [InlineData("Mr. Blue Sky", "Mr. Blue Sky")]
    [InlineData("[music] Abbey Road", "Abbey Road")]
    [InlineData("Abbey Road [applause]", "Abbey Road")]
    [InlineData("[BLANK_AUDIO] Abbey Road.", "Abbey Road")]
    [InlineData("Abbey Road", "Abbey Road")]
    [InlineData("(applause) Abbey Road", "Abbey Road")]
    [InlineData("*coughs* Abbey Road", "Abbey Road")]
    [InlineData("Abbey   Road", "Abbey Road")]
    [InlineData("Abbey [music] Road", "Abbey Road")]
    [InlineData("Abbey Road. (applause)", "Abbey Road")]
    public async Task Cleans_the_transcribed_text_for_use_as_a_name(string transcript, string expected)
    {
        model.Transcript = transcript;
        ScriptOnePhrase();
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Text, result.Outcome);
        Assert.Equal(expected, result.Text);
    }

    // @spec SPEECH-012
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData(" . ")]
    [InlineData("[music]")]
    [InlineData(" [BLANK_AUDIO] ")]
    [InlineData("[music] [applause]")]
    [InlineData("(silence)")]
    [InlineData("*sighs*")]
    public async Task Returns_NothingHeard_when_the_text_is_empty_after_cleaning(string transcript)
    {
        model.Transcript = transcript;
        ScriptOnePhrase();
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.NothingHeard, result.Outcome);
        Assert.Null(result.Text);
        Assert.Single(model.Transcribed);
    }

    // ---- Availability -----------------------------------------------------------------

    // @spec SPEECH-013
    [Fact]
    public void Is_available_with_no_reason_when_a_recording_device_exists()
    {
        microphone.DeviceExists = true;

        var speech = CreateSpeech();

        Assert.True(speech.IsAvailable);
        Assert.Null(speech.UnavailableReason);
    }

    // @spec SPEECH-013
    [Fact]
    public void Is_unavailable_with_a_reason_when_no_recording_device_exists()
    {
        microphone.DeviceExists = false;

        var speech = CreateSpeech();

        Assert.False(speech.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(speech.UnavailableReason));
    }

    // @spec SPEECH-013
    [Fact]
    public async Task Returns_NoMicrophone_to_a_listen_when_no_recording_device_exists()
    {
        microphone.DeviceExists = false;
        var speech = CreateSpeech();

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.NoMicrophone, result.Outcome);
        Assert.Null(result.Text);
        Assert.Empty(model.Transcribed);
    }

    // @spec SPEECH-024
    [Fact]
    public async Task Returns_Failed_and_stays_available_when_the_model_fails_to_load()
    {
        model.LoadFailure = "The speech model file is missing";
        ScriptOnePhrase();
        var speech = CreateSpeech();
        var changes = 0;
        speech.AvailabilityChanged += (_, _) => changes++;
        Assert.True(speech.IsAvailable);

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Failed, result.Outcome);
        Assert.Null(result.Text);
        Assert.Contains("The speech model file is missing", result.FailureReason);
        Assert.True(speech.IsAvailable);
        Assert.Null(speech.UnavailableReason);
        Assert.Equal(0, changes);
        Assert.Empty(model.Transcribed);
    }

    // @spec SPEECH-022, SPEECH-024
    [Fact]
    public async Task A_second_failed_load_is_reported_like_the_first_and_a_later_listen_can_still_succeed()
    {
        model.LoadFailure = "The speech model file is missing";
        ScriptOnePhrase();
        var speech = CreateSpeech();
        var changes = 0;
        speech.AvailabilityChanged += (_, _) => changes++;

        await Guard(speech.ListenAsync(CancellationToken.None));
        model.LoadFailure = "Not enough memory for the speech model";
        var second = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Failed, second.Outcome);
        Assert.Contains("Not enough memory for the speech model", second.FailureReason);
        Assert.True(speech.IsAvailable);

        model.LoadFailure = null;
        var third = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(3, model.LoadCount);
        Assert.Equal(ListenOutcome.Text, third.Outcome);
        Assert.True(speech.IsAvailable);
        Assert.Equal(0, changes);
    }

    // @spec SPEECH-014
    [Fact]
    public async Task Returns_Failed_and_becomes_unavailable_when_Windows_denies_microphone_access()
    {
        microphone.DeniedReason = "Microphone access is turned off in Windows privacy settings";
        var speech = CreateSpeech();
        var changes = 0;
        speech.AvailabilityChanged += (_, _) => changes++;
        Assert.True(speech.IsAvailable);

        var result = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.Failed, result.Outcome);
        Assert.Null(result.Text);
        Assert.Contains("Microphone access is turned off in Windows privacy settings", result.FailureReason);
        Assert.False(speech.IsAvailable);
        Assert.Contains("Microphone access is turned off in Windows privacy settings", speech.UnavailableReason);
        Assert.Equal(1, changes);
        Assert.Empty(model.Transcribed);
    }

    // @spec SPEECH-015
    [Fact]
    public void Becomes_available_when_a_recording_device_is_added()
    {
        microphone.DeviceExists = false;
        var speech = CreateSpeech();
        var changes = 0;
        speech.AvailabilityChanged += (_, _) => changes++;
        Assert.False(speech.IsAvailable);

        microphone.ChangeDevices(deviceExists: true);

        Assert.True(speech.IsAvailable);
        Assert.Null(speech.UnavailableReason);
        Assert.Equal(1, changes);
    }

    // @spec SPEECH-015
    [Fact]
    public void Becomes_unavailable_when_the_last_recording_device_is_removed()
    {
        microphone.DeviceExists = true;
        var speech = CreateSpeech();
        var changes = 0;
        speech.AvailabilityChanged += (_, _) => changes++;
        Assert.True(speech.IsAvailable);

        microphone.ChangeDevices(deviceExists: false);

        Assert.False(speech.IsAvailable);
        Assert.False(string.IsNullOrWhiteSpace(speech.UnavailableReason));
        Assert.Equal(1, changes);
    }

    // @spec SPEECH-023
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Raises_no_availability_change_when_devices_change_but_availability_does_not(bool deviceExists)
    {
        microphone.DeviceExists = deviceExists;
        var speech = CreateSpeech();
        var changes = 0;
        speech.AvailabilityChanged += (_, _) => changes++;
        Assert.Equal(deviceExists, speech.IsAvailable);

        microphone.ChangeDevices(deviceExists);

        Assert.Equal(0, changes);
    }

    // @spec SPEECH-013, SPEECH-015
    [Fact]
    public async Task A_listen_follows_the_devices_present_at_the_time_it_is_requested()
    {
        microphone.DeviceExists = false;
        ScriptOnePhrase();
        var speech = CreateSpeech();

        var without = await Guard(speech.ListenAsync(CancellationToken.None));
        microphone.ChangeDevices(deviceExists: true);
        var with = await Guard(speech.ListenAsync(CancellationToken.None));
        microphone.ChangeDevices(deviceExists: false);
        var withoutAgain = await Guard(speech.ListenAsync(CancellationToken.None));

        Assert.Equal(ListenOutcome.NoMicrophone, without.Outcome);
        Assert.Equal(ListenOutcome.Text, with.Outcome);
        Assert.Equal("Abbey Road", with.Text);
        Assert.Equal(ListenOutcome.NoMicrophone, withoutAgain.Outcome);
    }
}
