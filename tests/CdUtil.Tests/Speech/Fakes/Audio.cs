namespace CdUtil.Tests.Speech.Fakes;

/// <summary>One step of a scripted recording: a chunk of samples, or a pause the test controls.</summary>
public abstract record AudioStep;

public sealed record ChunkStep(short[] Samples) : AudioStep;

public sealed record PauseStep : AudioStep;

/// <summary>Builds scripted 16 kHz mono audio at chosen levels.</summary>
public static class Audio
{
    public const int SampleRate = 16000;

    /// <summary>Square-wave amplitude well above -40 dB full scale (about -12 dB).</summary>
    public const short SpeechAmplitude = 8000;

    public static int SamplesIn(int milliseconds) => SampleRate / 1000 * milliseconds;

    /// <summary>A square wave of the given amplitude (its RMS level equals the amplitude), in equal chunks.</summary>
    public static IEnumerable<AudioStep> Tone(int milliseconds, short amplitude, int chunkMilliseconds = 100)
    {
        var position = 0;
        for (var done = 0; done < milliseconds; done += chunkMilliseconds)
        {
            var chunk = new short[SamplesIn(chunkMilliseconds)];
            for (var i = 0; i < chunk.Length; i++, position++)
            {
                chunk[i] = position % 2 == 0 ? amplitude : (short)-amplitude;
            }

            yield return new ChunkStep(chunk);
        }
    }

    public static IEnumerable<AudioStep> Speech(int milliseconds, int chunkMilliseconds = 100) =>
        Tone(milliseconds, SpeechAmplitude, chunkMilliseconds);

    public static IEnumerable<AudioStep> Silence(int milliseconds, int chunkMilliseconds = 100) =>
        Tone(milliseconds, 0, chunkMilliseconds);

    /// <summary>
    /// 100 ms chunks that are digital silence except for one loud sample each: the peak is
    /// high but the RMS level of each 100 ms stretch is <paramref name="peak"/> / 40.
    /// </summary>
    public static IEnumerable<AudioStep> Clicks(int milliseconds, short peak)
    {
        for (var done = 0; done < milliseconds; done += 100)
        {
            var chunk = new short[SamplesIn(100)];
            chunk[800] = peak;
            yield return new ChunkStep(chunk);
        }
    }

    /// <summary>The recording delivers nothing more until the test resumes it.</summary>
    public static IEnumerable<AudioStep> Pause()
    {
        yield return new PauseStep();
    }
}
