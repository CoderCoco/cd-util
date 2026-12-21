using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>Audio CD handler: claims a disc with at least one audio track; reading is the rip pipeline's.</summary>
public sealed class AudioCdHandler : IDiscHandler
{
    private readonly IRipPipeline _ripPipeline;

    public AudioCdHandler(IRipPipeline ripPipeline) => _ripPipeline = ripPipeline;

    public string Name => "Audio CD";

    public PartKind Part => PartKind.AudioTracks;

    // @spec DISC-021, DISC-024
    public HandlerInspection Inspect(DiscDescription description)
    {
        if (description.TableOfContents is not { Status: GatherStatus.Gathered, Value: { } toc })
        {
            return new HandlerInspection(false, "The table of contents could not be read");
        }

        var tracks = toc.Tracks.Count(t => t.Type == TrackType.Audio);
        return tracks > 0
            ? new HandlerInspection(true, $"The disc has {tracks} audio track(s)")
            : new HandlerInspection(false, "The disc has no audio tracks");
    }

    /// <summary>The rip pipeline reads the audio tracks only.</summary>
    // @spec DISC-025
    public Task<PartReadResult> ProcessAsync(IDiscHandlerContext context, CancellationToken cancellationToken)
        => _ripPipeline.ReadPartAsync(context, cancellationToken);
}
