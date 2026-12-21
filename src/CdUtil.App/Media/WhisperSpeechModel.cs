using System.IO;
using System.Text;
using CdUtil.Core.Contracts;
using Whisper.net;

namespace CdUtil.App.Media;

/// <summary>
/// The multilingual Whisper "base" model, run on this computer from a file shipped beside the
/// app. Nothing is downloaded and nothing is sent.
/// </summary>
// @spec SPEECH-001, SPEECH-009, SPEECH-010, SPEECH-014
public sealed class WhisperSpeechModel : ISpeechModel, IDisposable
{
    // Whisper returns nothing for less than a second of audio; a little silence is added.
    private const int MinimumSamples = 16000 + 1600;

    private readonly string _modelPath;

    // One load or transcription at a time: the native context is shared.
    private readonly SemaphoreSlim _turn = new(1, 1);
    private WhisperFactory? _factory;

    public WhisperSpeechModel()
        : this(Path.Combine(AppContext.BaseDirectory, "models", "ggml-base.bin"))
    {
    }

    public WhisperSpeechModel(string modelPath) => _modelPath = modelPath;

    public async Task<string?> LoadAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(Load, CancellationToken.None);
        }
        finally
        {
            _turn.Release();
        }
    }

    public async Task<string> TranscribeAsync(short[] samples, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(samples);
        await _turn.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(() => TranscribeOnWorkerAsync(samples, cancellationToken), cancellationToken);
        }
        finally
        {
            _turn.Release();
        }
    }

    public void Dispose()
    {
        _turn.Wait();
        try
        {
            _factory?.Dispose();
            _factory = null;
        }
        finally
        {
            _turn.Release();
        }
    }

    private string? Load()
    {
        if (_factory is not null)
            return null;
        if (!File.Exists(_modelPath))
            return "The speech model file is missing: models\\" + Path.GetFileName(_modelPath);

        WhisperFactory? factory = null;
        try
        {
            factory = WhisperFactory.FromPath(_modelPath);
            // Building once shows that the file really is a model.
            using (factory.CreateBuilder().WithLanguage("auto").Build())
            {
            }

            _factory = factory;
            return null;
        }
        catch (Exception error)
        {
            factory?.Dispose();
            return "The speech model could not be loaded: " + error.Message;
        }
    }

    private async Task<string> TranscribeOnWorkerAsync(short[] samples, CancellationToken cancellationToken)
    {
        var factory = _factory ?? throw new InvalidOperationException("The speech model is not loaded.");
        var audio = new float[Math.Max(samples.Length, MinimumSamples)];
        for (var i = 0; i < samples.Length; i++)
            audio[i] = samples[i] / 32768f;

        await using var processor = factory.CreateBuilder().WithLanguage("auto").Build();
        var text = new StringBuilder();
        await foreach (var segment in processor.ProcessAsync(audio, cancellationToken))
            text.Append(segment.Text);
        return text.ToString();
    }
}
