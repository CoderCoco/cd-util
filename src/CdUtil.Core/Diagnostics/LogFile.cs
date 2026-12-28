using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CdUtil.Core.Assistant;
using CdUtil.Core.Contracts;

namespace CdUtil.Core.Diagnostics;

/// <summary>
/// The log on disk: <c>cdutil.log</c> is being written, <c>cdutil.1.log</c> to
/// <c>cdutil.4.log</c> are the earlier ones, newest first.
/// </summary>
internal sealed class LogFile
{
    /// <summary>The log being written, in the log folder.</summary>
    public const string CurrentFileName = "cdutil.log";

    private const long MaxFileBytes = 10_000_000;
    private const int FilesKept = 5;
    private const string NoDisc = "-";
    private const int TailBytes = 2_000_000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] LineBreaks = { "\r\n", "\n", "\r" };

    // timestamp, level, [component], [disc identity or -], message
    private static readonly Regex LinePattern = new(@"^\S+ \S+ \[[^\]]*\] \[(?<disc>[^\]]*)\] ", RegexOptions.CultureInvariant);

    private readonly object _gate = new();
    private readonly IFileSystem _fileSystem;
    private readonly IClock _clock;

    public LogFile(IFileSystem fileSystem, IClock clock, string folder)
    {
        _fileSystem = fileSystem;
        _clock = clock;
        Folder = folder;
    }

    public string Folder { get; }

    private string PathOf(int age) =>
        Path.Join(Folder, age == 0 ? CurrentFileName : string.Create(CultureInfo.InvariantCulture, $"cdutil.{age}.log"));

    /// <summary>A message of several lines becomes several log lines, each with the full prefix.</summary>
    // @spec DIAG-001, DIAG-011
    public void Write(LogLevel level, string component, DiscIdentity? disc, string message)
    {
        var prefix = string.Create(
            CultureInfo.InvariantCulture,
            $"{_clock.Now:yyyy-MM-ddTHH:mm:ss.fffzzz} {level.ToString().ToUpperInvariant()} [{Field(component)}] [{(disc is { } d ? Field(d.Value) : NoDisc)}] ");

        lock (_gate)
        {
            try
            {
                _fileSystem.CreateFolder(Folder);
                foreach (var line in message.Split(LineBreaks, StringSplitOptions.None))
                {
                    Append(Utf8.GetBytes(prefix + line + "\r\n"));
                }
            }
            catch (IOException)
            {
                // A log that cannot be written must not stop the work it describes.
            }
        }
    }

    /// <summary>The last lines, oldest first, that carry this disc's identity or none.</summary>
    public IReadOnlyList<string> Recent(DiscIdentity? disc, int count)
    {
        var wanted = disc is { } d ? Field(d.Value) : NoDisc;
        var found = new List<string>();
        lock (_gate)
        {
            for (var age = 0; age < FilesKept && found.Count < count; age++)
            {
                var path = PathOf(age);
                if (!_fileSystem.FileExists(path))
                {
                    continue;
                }

                using var reader = new StreamReader(_fileSystem.OpenRead(path), Utf8);
                var lines = reader.ReadToEnd().Split('\n');
                for (var i = lines.Length - 1; i >= 0 && found.Count < count; i--)
                {
                    var line = lines[i].TrimEnd('\r');
                    var match = LinePattern.Match(line);
                    if (match.Success && match.Groups["disc"].Value is var carried && (carried == NoDisc || carried == wanted))
                    {
                        found.Add(line);
                    }
                }
            }
        }

        found.Reverse();
        return found;
    }

    /// <summary>
    /// The newest lines asked for, oldest first. Only the end of the log is copied while logging
    /// waits; the lines are picked from the copy.
    /// </summary>
    public IReadOnlyList<string> Tail(LogQuery query)
    {
        var parts = new List<(byte[] Bytes, bool Cut)>();
        lock (_gate)
        {
            var left = TailBytes;
            for (var age = 0; age < FilesKept && left > 0; age++)
            {
                var path = PathOf(age);
                if (!_fileSystem.FileExists(path))
                {
                    continue;
                }

                using var stream = _fileSystem.OpenRead(path);
                var length = (int)Math.Min(left, stream.Length);
                stream.Seek(-length, SeekOrigin.End);
                var bytes = new byte[length];
                stream.ReadExactly(bytes);
                parts.Add((bytes, length < stream.Length));
                left -= length;
            }
        }

        var disc = query.Disc is { } wanted ? Field(wanted) : null;
        var found = new List<string>();
        foreach (var (bytes, cut) in parts)
        {
            var lines = Utf8.GetString(bytes).Split('\n');
            // The first piece of a cut file is the end of a line.
            for (var i = lines.Length - 1; i >= (cut ? 1 : 0) && found.Count < query.Count; i--)
            {
                var line = lines[i].TrimEnd('\r');
                if (line.Length > 0
                    && (query.Containing is null || line.Contains(query.Containing, StringComparison.OrdinalIgnoreCase))
                    && (disc is null || (LinePattern.Match(line) is { Success: true } match && match.Groups["disc"].Value == disc)))
                {
                    found.Add(line);
                }
            }
        }

        found.Reverse();
        return found;
    }

    private static string Field(string value) => value.Replace(']', ')').Replace('\r', ' ').Replace('\n', ' ');

    private void Append(byte[] line)
    {
        var current = PathOf(0);
        if (_fileSystem.FileExists(current) && _fileSystem.GetFileSize(current) >= MaxFileBytes)
        {
            Roll();
        }

        using var stream = _fileSystem.OpenWrite(current, WriteMode.OpenOrCreate);
        stream.Seek(0, SeekOrigin.End);
        stream.Write(line, 0, line.Length);
    }

    private void Roll()
    {
        var oldest = PathOf(FilesKept - 1);
        if (_fileSystem.FileExists(oldest))
        {
            _fileSystem.DeleteFile(oldest);
        }

        for (var age = FilesKept - 2; age >= 0; age--)
        {
            if (_fileSystem.FileExists(PathOf(age)))
            {
                _fileSystem.MoveFile(PathOf(age), PathOf(age + 1), replace: true);
            }
        }
    }
}
