namespace CdUtil.Core.Contracts;

/// <summary>
/// Reads the front picture embedded in a saved audio file, scaled down to the size a card shows.
/// Null where the file has none; throws where the file cannot be read. Serves UI-289..292.
/// </summary>
public interface ICoverReader
{
    Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken);
}
