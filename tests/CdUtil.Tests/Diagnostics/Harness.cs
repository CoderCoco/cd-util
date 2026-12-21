using System.Text.RegularExpressions;
using CdUtil.Core.Contracts;
using CdUtil.Core.Diagnostics;
using CdUtil.Tests.Diagnostics.Fakes;

namespace CdUtil.Tests.Diagnostics;

/// <summary>Diagnostics wired to its fakes, plus the few ways tests look at what it wrote.</summary>
internal sealed class Harness
{
    public static readonly DiscIdentity DiscA = new("IDENTITYAAA111");
    public static readonly DiscIdentity DiscB = new("IDENTITYBBB222");

    public FakeFileSystem Fs { get; } = new();
    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 12, 21, 14, 30, 15, TimeSpan.FromHours(1)));
    public FakeSystemInfo System { get; } = new();
    public FakeDiscRecordStore Store { get; } = new();
    public FakeDiscHandlers Handlers { get; } = new();
    public DiagnosticsService Sut { get; }
    public ProblemReportLoader Loader { get; } = new();

    public Harness()
    {
        Fs.CreateFolder(System.LocalDataFolder);
        Handlers.Verdicts.AddRange(Samples.Verdicts());
        Sut = new DiagnosticsService(Fs, Clock, System, Store, Handlers);
    }

    public string ExpectedLogFolder => System.LocalDataFolder + @"\logs";
    public string ExpectedReportsFolder => System.LocalDataFolder + @"\reports";

    public IReadOnlyList<string> LogFiles() => Fs.FilesUnder(ExpectedLogFolder);

    public IReadOnlyList<string> ReportFiles() => Fs.FilesUnder(ExpectedReportsFolder);

    /// <summary>Every line of every log file.</summary>
    public IReadOnlyList<string> LogLines() =>
        LogFiles()
            .SelectMany(f => Fs.ReadAllText(f).Split('\n'))
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 0)
            .ToList();

    public string LogText() => string.Join("\n", LogLines());

    public Task<string> WriteAsync(ProblemReportRequest request) =>
        Sut.WriteProblemReportAsync(request, CancellationToken.None);

    /// <summary>Writes a report and returns its text as it is on disk.</summary>
    public async Task<string> WriteAndReadAsync(ProblemReportRequest request) =>
        Fs.ReadAllText(await WriteAsync(request));

    /// <summary>
    /// Where the first eight of these bytes appear in the text as hexadecimal (pairs of hex
    /// digits, any case, optionally separated by white space, commas, colons or dashes), or -1.
    /// </summary>
    public static int HexIndex(string text, byte[] bytes)
    {
        var pattern = string.Join(@"[\s,:\-]*(?:0x)?", bytes.Take(8).Select(b => b.ToString("x2")));
        var match = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
        return match.Success ? match.Index : -1;
    }

    /// <summary>Asserts that every marker was found and that they appear in the order given.</summary>
    public static void AssertInOrder(params (string Name, int Index)[] markers)
    {
        foreach (var (name, index) in markers)
        {
            Assert.True(index >= 0, $"The report does not contain: {name}");
        }

        for (var i = 1; i < markers.Length; i++)
        {
            Assert.True(
                markers[i - 1].Index < markers[i].Index,
                $"Expected '{markers[i - 1].Name}' before '{markers[i].Name}' in the report.");
        }
    }
}
