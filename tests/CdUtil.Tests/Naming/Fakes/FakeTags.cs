using System.Text;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming.Fakes;

/// <summary>Answers with the information the test said each library file holds.</summary>
internal sealed class FakeTagReader : ITagReader
{
    private readonly FakeLibrary library;

    public FakeTagReader(FakeLibrary library) => this.library = library;

    /// <summary>Keyed by the path the file had when the test set it up.</summary>
    public Dictionary<string, EmbeddedInfo> Info { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Reads { get; } = new();

    public Task<EmbeddedInfo> ReadAsync(string filePath, CancellationToken cancellationToken)
    {
        lock (Reads)
        {
            Reads.Add(filePath);
        }

        var original = library.OriginalOfCurrent(filePath);
        if (original is null || !Info.TryGetValue(original, out var info))
        {
            throw new FileNotFoundException("The fake tag reader knows no file at this path.", filePath);
        }

        return Task.FromResult(info);
    }
}

/// <summary>Notes every tag write; refuses formats the test marks as not writable.</summary>
internal sealed class FakeTagWriter : ITagWriter
{
    public sealed record Call(string Path, TagWriteRequest Request);

    public List<Call> Calls { get; } = new();

    /// <summary>True for a path whose format's tags cannot be written.</summary>
    public Func<string, bool> NotWritable { get; set; } = _ => false;

    public Task<bool> WriteAsync(string filePath, TagWriteRequest request, CancellationToken cancellationToken)
    {
        lock (Calls)
        {
            Calls.Add(new Call(filePath, request));
        }

        return Task.FromResult(!NotWritable(filePath));
    }
}

/// <summary>Does no image work: its output says what it was asked for.</summary>
internal sealed class FakeImageScaler : IImageScaler
{
    public sealed record Call(byte[] Image, int MaxWidth, int MaxHeight);

    public List<Call> Calls { get; } = new();

    public static byte[] Output(byte[] image, int maxWidth, int maxHeight)
        => Encoding.UTF8.GetBytes($"jpeg within {maxWidth}x{maxHeight} of {Convert.ToBase64String(image)}");

    public Task<byte[]> ToJpegWithinAsync(byte[] image, int maxWidth, int maxHeight, CancellationToken cancellationToken)
    {
        lock (Calls)
        {
            Calls.Add(new Call(image, maxWidth, maxHeight));
        }

        return Task.FromResult(Output(image, maxWidth, maxHeight));
    }
}
