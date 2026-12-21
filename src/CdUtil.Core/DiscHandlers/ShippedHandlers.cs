using CdUtil.Core.Contracts;

namespace CdUtil.Core.DiscHandlers;

/// <summary>The handlers the app ships with, in registry order.</summary>
public static class ShippedHandlers
{
    // @spec DISC-028
    public static IReadOnlyList<IDiscHandler> Create(IRipPipeline ripPipeline, IFileDiscCopy fileDiscCopy)
        => new IDiscHandler[] { new AudioCdHandler(ripPipeline), new AudioFileDiscHandler(fileDiscCopy) };
}
