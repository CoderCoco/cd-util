using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class ProblemDetailsTests
{
    private const string ReportPath = @"C:\Data\CdUtil\reports\2026-12-21-154200.txt";

    private static readonly ProblemView Problem = new(
        Views.Disc,
        new DateTimeOffset(2026, 12, 21, 15, 42, 0, TimeSpan.Zero),
        "No handler recognised this disc",
        ReportPath,
        false);

    // @spec UI-060
    [Fact]
    public void Shows_the_problems_reason_and_time_and_offers_open_report_and_copy_report()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Problems = new[] { Problem } });

        h.Window.OpenProblemDetails(Problem);

        var details = h.Window.ProblemDetails!;
        Assert.Equal("No handler recognised this disc", details.Reason);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 15, 42, 0, TimeSpan.Zero), details.Time);
        Assert.True(details.CanOpenReport);
        Assert.True(details.CanCopyReport);
    }

    // @spec UI-061
    [Fact]
    public async Task Copy_report_places_the_full_report_text_on_the_clipboard()
    {
        const string fullText = "CD Ripper problem report\r\nReason: No handler recognised this disc\r\n\r\n[toc]\r\n1 0 15000\r\n";
        var h = new WindowHarness();
        h.Session.ReportText = fullText;
        h.Show(Views.MainView() with { Problems = new[] { Problem } });
        h.Window.OpenProblemDetails(Problem);

        await h.Window.ProblemDetails!.CopyReportAsync();

        Assert.Equal(new[] { fullText }, h.Shell.ClipboardTexts);
        Assert.Equal(new[] { ReportPath }, h.Session.ReportTextRequests);
    }

    // @spec UI-060
    [Fact]
    public void Open_report_opens_the_report_file()
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Problems = new[] { Problem } });
        h.Window.OpenProblemDetails(Problem);

        h.Window.ProblemDetails!.OpenReport();

        Assert.Equal(new[] { ReportPath }, h.Shell.OpenedFiles);
    }

    // @spec UI-081
    [Fact]
    public void Open_report_and_copy_report_are_disabled_without_a_report_path()
    {
        var h = new WindowHarness();
        var problem = Problem with { ReportPath = null };
        h.Show(Views.MainView() with { Problems = new[] { problem } });

        h.Window.OpenProblemDetails(problem);

        Assert.False(h.Window.ProblemDetails!.CanOpenReport);
        Assert.False(h.Window.ProblemDetails!.CanCopyReport);
    }

    // @spec UI-494
    [Fact]
    public void Gives_the_discs_name_where_the_problem_has_one()
    {
        var h = new WindowHarness();
        var named = Problem with { Name = "Glass Orchard" };
        h.Show(Views.MainView() with { Problems = new[] { named } });

        h.Window.OpenProblemDetails(named);

        Assert.Equal("Glass Orchard", h.Window.ProblemDetails!.Name);
    }
}
