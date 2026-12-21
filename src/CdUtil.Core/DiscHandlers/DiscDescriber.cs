using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>Gathers the disc description of the disc in a drive, each part on its own.</summary>
internal sealed class DiscDescriber
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    private readonly IOpticalDrives _drives;
    private readonly IClock _clock;

    public DiscDescriber(IOpticalDrives drives, IClock clock)
    {
        _drives = drives;
        _clock = clock;
    }

    // @spec DISC-001, DISC-002
    public async Task<DiscDescription> DescribeAsync(DriveKey key, DateTimeOffset arrivedAt, CancellationToken cancellationToken)
    {
        var deadline = arrivedAt + Window;
        var details = await Gather(async () =>
        {
            var info = await _drives.FindAsync(key, null, cancellationToken);
            return info is null ? Failed<DriveDetails>("The drive is not attached") : Gathered(info.Details);
        }, cancellationToken);
        var drive = _drives.Open(key, details.Value?.Letter);
        var toc = await ReadTocAsync(drive, deadline, cancellationToken);
        var text = await ReadOnDiscTextAsync(drive, cancellationToken);
        var mayBeMounting = toc.Value is null || toc.Value.Tracks.Any(t => t.Type == TrackType.Data);
        var (volume, listing) = await ReadVolumeAsync(drive, mayBeMounting ? deadline : null, cancellationToken);
        return new DiscDescription(details, volume, toc, text, listing);
    }

    // @spec DISC-006
    private async Task<DescriptionPart<TableOfContents>> ReadTocAsync(IOpticalDrive drive, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        while (true)
        {
            var part = await Gather(async () =>
            {
                var read = await drive.ReadTocAsync(cancellationToken);
                return read.Failure is null && read.Value is not null
                    ? Gathered(read.Value)
                    : Failed<TableOfContents>(Describe(read.Failure));
            }, cancellationToken);
            if (part.Status == GatherStatus.Gathered || !await PauseAsync(deadline, cancellationToken))
            {
                return part;
            }
        }
    }

    private static Task<DescriptionPart<OnDiscText>> ReadOnDiscTextAsync(IOpticalDrive drive, CancellationToken cancellationToken)
        => Gather(async () =>
        {
            var read = await drive.ReadCdTextAsync(cancellationToken);
            if (read.Failure is not null || read.Value is null)
            {
                return Failed<OnDiscText>(Describe(read.Failure));
            }

            return read.Value.Present
                ? Gathered(new OnDiscText(read.Value.RawPacks, CdTextDecoder.Decode(read.Value.RawPacks)))
                : Absent<OnDiscText>();
        }, cancellationToken);

    /// <summary>Volume and file listing; with a deadline, attempted until both are gathered or it passes.</summary>
    // @spec DISC-009
    private async Task<(DescriptionPart<VolumeInfo>, DescriptionPart<FileListing>)> ReadVolumeAsync(
        IOpticalDrive drive, DateTimeOffset? deadline, CancellationToken cancellationToken)
    {
        DescriptionPart<VolumeInfo>? volume = null;
        while (true)
        {
            if (volume is not { Status: GatherStatus.Gathered })
            {
                volume = await Gather(async () =>
                {
                    var read = await drive.ReadVolumeInfoAsync(cancellationToken);
                    if (read.Failure is not null || read.Value is null)
                    {
                        return Failed<VolumeInfo>(Describe(read.Failure));
                    }

                    return read.Value is { Mounted: true, Volume: { } info } ? Gathered(info) : Absent<VolumeInfo>();
                }, cancellationToken);
            }

            var listing = volume.Status switch
            {
                GatherStatus.Gathered => await Gather(async () =>
                {
                    var files = await drive.ListFilesAsync(cancellationToken);
                    return files.Failure is null && files.Value is not null
                        ? Gathered(FileListingBuilder.Build(files.Value))
                        : Failed<FileListing>(Describe(files.Failure));
                }, cancellationToken),
                GatherStatus.Absent => Absent<FileListing>(),
                _ => Failed<FileListing>("The volume could not be read: " + volume.Error),
            };

            if (listing.Status == GatherStatus.Gathered || deadline is not { } until || !await PauseAsync(until, cancellationToken))
            {
                return (volume, listing);
            }
        }
    }

    /// <summary>Waits before another attempt; false when the deadline has passed.</summary>
    private async Task<bool> PauseAsync(DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        var left = deadline - _clock.Now;
        if (left <= TimeSpan.Zero)
        {
            return false;
        }

        await _clock.DelayAsync(left < RetryInterval ? left : RetryInterval, cancellationToken);
        return true;
    }

    private static async Task<DescriptionPart<T>> Gather<T>(Func<Task<DescriptionPart<T>>> gather, CancellationToken cancellationToken)
    {
        try
        {
            return await gather();
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed<T>($"{error.GetType().Name}: {error.Message}");
        }
    }

    private static DescriptionPart<T> Gathered<T>(T value) => new(GatherStatus.Gathered, value, null);

    private static DescriptionPart<T> Absent<T>() => new(GatherStatus.Absent, default, null);

    private static DescriptionPart<T> Failed<T>(string error) => new(GatherStatus.Failed, default, error);

    private static string Describe(DriveFailure? failure)
        => failure is null ? "The drive returned no data" : $"{failure.Kind} (Windows error {failure.WindowsErrorCode})";
}
