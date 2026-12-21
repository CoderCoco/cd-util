using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>Audio-file disc handler: claims a disc whose listing has an audio file; reading is file-disc copy's.</summary>
public sealed class AudioFileDiscHandler : IDiscHandler
{
    private readonly IFileDiscCopy _fileDiscCopy;

    public AudioFileDiscHandler(IFileDiscCopy fileDiscCopy) => _fileDiscCopy = fileDiscCopy;

    public string Name => "Audio-file disc";

    public PartKind Part => PartKind.AudioFiles;

    // @spec DISC-021, DISC-026, DISC-027
    public HandlerInspection Inspect(DiscDescription description)
    {
        if (description.FileListing is not { Status: GatherStatus.Gathered, Value: { } listing })
        {
            return new HandlerInspection(false, "The disc has no file listing");
        }

        var files = listing.Entries.Count(AudioExtensions.IsAudioFile);
        return files > 0
            ? new HandlerInspection(true, $"The disc has {files} audio file(s)")
            : new HandlerInspection(false, "The disc has no audio files");
    }

    public Task<PartReadResult> ProcessAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
        => _fileDiscCopy.ReadPartAsync(context, cancellationToken);
}
