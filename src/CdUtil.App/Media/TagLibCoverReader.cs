using System.IO;
using CdUtil.Core.Contracts;
using TagLib;

namespace CdUtil.App.Media;

/// <summary>The front picture of a saved audio file, scaled down to what a card shows. Throws if unreadable.</summary>
// @spec UI-289, UI-291
public sealed class TagLibCoverReader : ICoverReader
{
    // Twice the size a card draws it, so it stays sharp on a scaled display.
    private const int Size = 112;

    private readonly IImageScaler _scaler;

    public TagLibCoverReader(IImageScaler scaler) => _scaler = scaler;

    public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var picture = await Task.Run(() => Front(path), cancellationToken);
        return picture is null ? null : await _scaler.ToJpegWithinAsync(picture, Size, Size, cancellationToken);
    }

    private static byte[]? Front(string path)
    {
        try
        {
            using var file = AudioFileTags.Open(path);
            var pictures = file.Tag.Pictures.Where(p => p.Type != PictureType.NotAPicture).ToArray();
            var front = pictures.FirstOrDefault(p => p.Type == PictureType.FrontCover) ?? pictures.FirstOrDefault();
            return front?.Data.Data;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw AudioFileTags.Failure(path, error);
        }
    }
}
