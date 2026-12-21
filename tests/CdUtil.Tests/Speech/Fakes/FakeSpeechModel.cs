using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Speech.Fakes;

/// <summary>A speech model that returns canned text and remembers what it was given.</summary>
public sealed class FakeSpeechModel : ISpeechModel
{
    /// <summary>When set, loading fails with this reason.</summary>
    public string? LoadFailure { get; set; }

    /// <summary>The raw transcript returned for any audio.</summary>
    public string Transcript { get; set; } = "Abbey Road";

    public int LoadCount { get; private set; }

    /// <summary>A copy of the samples of each transcription request, in order.</summary>
    public List<short[]> Transcribed { get; } = new();

    public Task<string?> LoadAsync(CancellationToken cancellationToken)
    {
        LoadCount++;
        return Task.FromResult(LoadFailure);
    }

    public Task<string> TranscribeAsync(short[] samples, CancellationToken cancellationToken)
    {
        Transcribed.Add((short[])samples.Clone());
        return Task.FromResult(Transcript);
    }
}
