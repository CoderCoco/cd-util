namespace CdUtil.Core.Speech;

/// <summary>
/// The audio of one spoken phrase, judged in 100 ms stretches as it arrives: whether speech has
/// been heard, and whether the recording is over. Time is counted in samples received.
/// </summary>
internal sealed class Phrase
{
    private const int SampleRate = 16000;
    private const int Stretch = SampleRate / 10;
    private const int EndingSilence = SampleRate * 3 / 2;
    private const int NoSpeechLimit = SampleRate * 5;
    private const int LengthLimit = SampleRate * 15;

    /// <summary>Mean square of a level at -40 dB relative to 16-bit full scale.</summary>
    private const double SpeechThreshold = 32768.0 * 32768.0 / 10000.0;

    private readonly List<short> samples = new();
    private double sumOfSquares;
    private int silence;

    public bool SpeechHeard { get; private set; }

    /// <summary>Takes a chunk; true when the recording is over, the rest of the chunk dropped.</summary>
    // @spec SPEECH-003, SPEECH-005, SPEECH-006, SPEECH-017, SPEECH-018
    public bool Add(short[] chunk)
    {
        foreach (var sample in chunk)
        {
            samples.Add(sample);
            sumOfSquares += (double)sample * sample;
            if (samples.Count % Stretch != 0)
            {
                continue;
            }

            if (sumOfSquares / Stretch > SpeechThreshold)
            {
                SpeechHeard = true;
                silence = 0;
            }
            else
            {
                silence += Stretch;
            }

            sumOfSquares = 0;

            if (SpeechHeard ? silence >= EndingSilence : samples.Count >= NoSpeechLimit)
            {
                return true;
            }

            if (samples.Count >= LengthLimit)
            {
                return true;
            }
        }

        return false;
    }

    public short[] ToArray() => samples.ToArray();
}
