using CdUtil.Core.Contracts;
using CdUtil.Tests.FileDiscCopy.Fakes;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>Part read, part complete and needing a name.</summary>
public sealed class OutcomeTests
{
    private static DriveFailureKind[] AlwaysUnreadable
        => Enumerable.Repeat(DriveFailureKind.Unreadable, 20).ToArray();

    // @spec COPY-050
    [Fact]
    public async Task Reports_the_part_read_once_every_file_is_copied_or_unreadable()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.AddAudio("c.mp3");
        w.SeedRecord();
        w.Drive.FailSameRequest("b.mp3", 0, AlwaysUnreadable);

        var result = await w.ReadAsync();

        Assert.Equal(PartReadEnd.PartRead, result.End);
        Assert.Equal(ItemState.Read, w.State("a.mp3"));
        Assert.Equal(ItemState.Unreadable, w.State("b.mp3"));
        Assert.Equal(ItemState.Read, w.State("c.mp3"));
        Assert.Empty(w.Library.Calls);
    }

    // @spec COPY-061
    [Theory]
    [InlineData(false, NamingStatus.NeedsName)]
    [InlineData(true, NamingStatus.NotApplicable)]
    public async Task Writes_the_parts_naming_status_once_the_files_part_is_read(bool named, NamingStatus expected)
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, named ? FullyTagged() : null);
        w.SeedRecord();

        await w.ReadAsync();

        var part = w.Record.Get(Disc)!.Parts.Single(p => p.Kind == PartKind.AudioFiles);
        Assert.Equal(expected, part.Naming.Status);
    }

    // @spec COPY-051
    [Fact]
    public async Task Reports_the_part_complete_once_every_copied_file_is_placed_or_failed()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.AddAudio("c.mp3");
        w.SeedRecord();
        w.Drive.FailSameRequest("c.mp3", 0, AlwaysUnreadable);
        w.Library.Respond = (request, _) => request.DiscPath == "b.mp3"
            ? FakeLibrary.Error(LibraryErrorKind.Other)
            : null;

        await w.ReadAsync();
        Assert.Equal(0, w.Context!.PartCompleteReports);

        await w.DrainAsync();

        Assert.Equal(1, w.Context.PartCompleteReports);
    }

    // @spec COPY-051
    [Fact]
    public async Task Does_not_report_the_part_complete_while_a_file_is_held()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.SeedRecord();
        var reachable = false;
        w.Library.Respond = (request, _) => request.DiscPath == "b.mp3" && !reachable
            ? FakeLibrary.Error(LibraryErrorKind.SaveGone)
            : null;

        await w.ReadAndSettleAsync();
        Assert.Equal(0, w.Context!.PartCompleteReports);

        reachable = true;
        w.Library.RaiseSaveFolderReachable(Save);
        await w.SettleAsync();

        Assert.Equal(1, w.Context.PartCompleteReports);
    }

    // @spec COPY-052
    [Theory]
    [InlineData(0, 1, 0, true)]
    [InlineData(1, 2, 0, true)]
    [InlineData(1, 1, 0, false)]
    [InlineData(2, 1, 0, false)]
    [InlineData(1, 0, 0, false)]
    [InlineData(1, 1, 2, false)]
    [InlineData(0, 1, 2, true)]
    public async Task Needs_a_name_when_more_than_half_of_the_copied_files_lack_names(
        int named,
        int unnamed,
        int unreadable,
        bool needsName)
    {
        var w = new CopyWorld();
        for (var i = 0; i < named; i++)
        {
            w.AddAudio($"named{i}.mp3", Small, FullyTagged(i + 1));
        }

        for (var i = 0; i < unnamed; i++)
        {
            w.AddAudio($"unnamed{i}.mp3");
        }

        for (var i = 0; i < unreadable; i++)
        {
            w.AddAudio($"broken{i}.mp3");
            w.Drive.FailSameRequest($"broken{i}.mp3", 0, AlwaysUnreadable);
        }

        w.SeedRecord();

        await w.ReadAndSettleAsync();

        Assert.Equal(needsName ? new[] { Disc } : Array.Empty<DiscIdentity>(), w.Events.NeedsName);
    }
}
