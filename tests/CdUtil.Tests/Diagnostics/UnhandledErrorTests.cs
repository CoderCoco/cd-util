using System.Runtime.CompilerServices;
using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Diagnostics;

public class UnhandledErrorTests
{
    private readonly Harness _h = new();

    // @spec DIAG-012
    [Fact]
    public async Task An_unhandled_error_is_logged_with_its_full_technical_detail()
    {
        await _h.Sut.ReportUnhandledErrorAsync(Thrown(), null, CancellationToken.None);

        var log = _h.LogText();
        Assert.Contains("System.InvalidOperationException", log);
        Assert.Contains("UNHANDLED-OUTER-MARKER", log);
        Assert.Contains("System.IO.IOException", log);
        Assert.Contains("UNHANDLED-INNER-MARKER", log);
        Assert.Contains(nameof(ThrowingMethodMarker), log); // the stack trace
    }

    // @spec DIAG-012
    [Fact]
    public async Task An_unhandled_error_writes_a_problem_report_for_the_disc_in_the_drive()
    {
        _h.Store.Put(Samples.RecordEntry(Harness.DiscA, Samples.FullDescription()));

        await _h.Sut.ReportUnhandledErrorAsync(Thrown(), Harness.DiscA, CancellationToken.None);

        // Both are on disk by the time the call completes, so the app can exit.
        Assert.Contains("UNHANDLED-OUTER-MARKER", _h.LogText());
        var file = Assert.Single(_h.ReportFiles());
        Assert.Contains(Harness.DiscA.Value, Path.GetFileName(file));
        var text = _h.Fs.ReadAllText(file);
        Assert.Contains("VENDORX", text); // the disc's sections, from its record
        Assert.Contains("System.InvalidOperationException", text);
        Assert.Contains("UNHANDLED-OUTER-MARKER", text);
        Assert.Contains("UNHANDLED-INNER-MARKER", text);
        Assert.Contains(nameof(ThrowingMethodMarker), text);
    }

    private static Exception Thrown()
    {
        try
        {
            ThrowingMethodMarker();
        }
        catch (Exception e)
        {
            return e;
        }

        throw new InvalidOperationException("unreachable");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowingMethodMarker() =>
        throw new InvalidOperationException("UNHANDLED-OUTER-MARKER", new IOException("UNHANDLED-INNER-MARKER"));
}
