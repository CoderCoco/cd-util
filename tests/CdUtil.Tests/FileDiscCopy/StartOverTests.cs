using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>Copying an unfinished file disc again from the beginning.</summary>
public sealed class StartOverTests
{
    private static CopyWorld TwoFiles()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, FullyTagged(1));
        w.AddAudio("b.mp3", Big, FullyTagged(2));
        w.SeedRecord();
        return w;
    }

    // @spec COPY-070
    [Fact]
    public async Task Copies_every_file_again_and_places_each_once_from_the_new_copy()
    {
        var w = TwoFiles();
        await w.ReadAsync();
        var leftover = w.DiscFolder + @"\files\old.mp3";
        w.Fs.CreateFolder(w.DiscFolder + @"\files");
        using (var stream = w.Fs.OpenWrite(leftover, WriteMode.Create))
        {
            stream.WriteByte(1);
        }

        await w.ReadAndSettleAsync(ReadMode.StartOver);

        Assert.False(w.Fs.FileExists(leftover));
        foreach (var path in w.AudioPaths)
        {
            Assert.Equal(2, w.Drive.CopiesStarted(path));
            Assert.Equal(w.Source(path), Assert.Single(w.Library.CallsFor(path)).LocalContent);
            Assert.Equal(ItemState.Placed, w.State(path));
        }
    }

    // @spec COPY-070
    [Fact]
    public async Task Places_a_file_whose_earlier_placing_was_still_queued_when_its_job_was_dropped()
    {
        var w = TwoFiles();
        await w.ReadAsync();
        w.Work.DropQueued();

        await w.ReadAndSettleAsync(ReadMode.StartOver);

        Assert.All(w.AudioPaths, path => Assert.Equal(ItemState.Placed, w.State(path)));
    }

    // @spec COPY-070
    [Fact]
    public async Task Forgets_a_held_placing()
    {
        var w = TwoFiles();
        w.Library.Respond = (_, attempt) => attempt == 1 ? CdUtil.Tests.FileDiscCopy.Fakes.FakeLibrary.Error(LibraryErrorKind.SaveGone) : null;
        await w.ReadAndSettleAsync();
        Assert.Equal(ItemState.Read, w.State("a.mp3"));
        w.Library.Respond = null;

        await w.ReadAndSettleAsync(ReadMode.StartOver);

        Assert.All(w.AudioPaths, path => Assert.Equal(ItemState.Placed, w.State(path)));
        Assert.Contains(w.Work.HeldChanges, c => c.Item == w.Ref("a.mp3") && !c.Held);
    }

    // @spec COPY-070
    [Fact]
    public async Task Notes_that_the_library_files_of_an_item_reset_from_placed_are_to_be_replaced()
    {
        var w = TwoFiles();
        w.SeedRecord(_ => ItemState.Placed);
        var seen = new List<(ItemState State, bool Outdated)>();
        w.Drive.BeforeRead = (path, _, _) => seen.Add((w.State(path), w.Item(path).LibraryFilesOutdated));

        await w.ReadAndSettleAsync(ReadMode.StartOver);

        Assert.All(seen, s => Assert.Equal((ItemState.Reading, true), s));
        Assert.All(w.AudioPaths, path => Assert.False(w.Item(path).LibraryFilesOutdated));
    }

    // @spec COPY-070, SES-154
    [Fact]
    public async Task Leaves_an_answer_waiting_for_the_files_part_as_it_stands()
    {
        var w = TwoFiles();
        await w.Record.UpdateAsync(
            Disc,
            e => e with { Parts = e.Parts.Select(p => p with { Naming = p.Naming with { Status = NamingStatus.AwaitingAnswer } }).ToList() },
            CancellationToken.None);

        await w.ReadAndSettleAsync(ReadMode.StartOver);

        Assert.Equal(NamingStatus.AwaitingAnswer, w.Record.Get(Disc)!.Parts.Single().Naming.Status);
    }
}
