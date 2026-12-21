using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

public class ProblemReportLoaderTests
{
    private readonly Harness _h = new();

    // @spec DIAG-026
    [Fact]
    public async Task Loads_a_report_back_into_the_description_it_was_written_from()
    {
        var description = Samples.FullDescription();

        var text = await _h.WriteAndReadAsync(
            new ProblemReportRequest("No handler recognised this disc", null, description, Samples.Verdicts(), null));

        DescriptionAssert.Same(description, _h.Loader.Load(text));
    }

    // @spec DIAG-026
    [Fact]
    public async Task Loads_back_parts_that_were_absent_or_failed_with_their_errors()
    {
        var description = Samples.PartlyGatheredDescription();

        var text = await _h.WriteAndReadAsync(
            new ProblemReportRequest("The disc could not be described", null, description, Samples.Verdicts(), null));

        DescriptionAssert.Same(description, _h.Loader.Load(text));
    }

    // @spec DIAG-026
    [Fact]
    public async Task Loads_the_description_from_a_report_that_also_holds_a_record_an_error_and_log_lines()
    {
        var entry = Samples.RecordEntry(Harness.DiscA, Samples.FullDescription());
        _h.Store.Put(entry);
        for (var i = 0; i < 20; i++)
        {
            _h.Sut.Log(LogLevel.Warning, "RipPipeline", Harness.DiscA, $"Track 2 sector {1200 + i}: retry {i % 8 + 1} of 8");
        }

        var text = await _h.WriteAndReadAsync(new ProblemReportRequest(
            "Track 2 could not be read",
            Harness.DiscA,
            null,
            null,
            "System.IO.IOException: the request could not be performed\r\n   at Reader.ReadChunk() in Reader.cs:line 120"));

        DescriptionAssert.Same(entry.Description, _h.Loader.Load(text));
    }

    // @spec DIAG-026
    [Fact]
    public async Task Loads_the_same_description_from_the_text_returned_for_a_written_report()
    {
        var description = Samples.FullDescription();
        var path = await _h.WriteAsync(
            new ProblemReportRequest("No handler recognised this disc", null, description, Samples.Verdicts(), null));

        var text = await _h.Sut.ReadProblemReportAsync(path, CancellationToken.None);

        DescriptionAssert.Same(description, _h.Loader.Load(text));
    }
}
