using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>Rip again and Try those again on a file disc.</summary>
public sealed class CopyAgainTests
{
    private static CopyWorld PlacedDisc()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, FullyTagged(1));
        w.AddAudio("b.mp3", Big, FullyTagged(2));
        w.SeedRecord(_ => ItemState.Placed);
        return w;
    }

    private static void AssertExistingFilesStand(CopyWorld w)
    {
        foreach (var path in w.AudioPaths)
        {
            Assert.Equal(new[] { OriginalLibraryFile(path) }, w.Item(path).LibraryFiles);
        }
    }

    // @spec COPY-054
    [Fact]
    public async Task Copies_to_a_candidate_and_replaces_only_after_it_passes_its_hash_check()
    {
        var w = PlacedDisc();
        w.CorruptReadBack("a.mp3", copies: 1);

        await w.ReadAsync(ReadMode.RipAgain);

        Assert.Empty(w.Library.Calls);
        AssertExistingFilesStand(w);
        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));

        await w.SettleAsync();

        Assert.Equal(2, w.Drive.CopiesStarted("a.mp3"));
        foreach (var path in w.AudioPaths)
        {
            var call = Assert.Single(w.Library.CallsFor(path));
            Assert.Equal(w.Source(path), call.LocalContent);
            Assert.StartsWith(w.DiscFolder + @"\", call.Request.LocalFilePath, StringComparison.OrdinalIgnoreCase);
            Assert.False(w.WorkingFolderHoldsAnyPartOf(path));
        }
    }

    // @spec COPY-059
    [Fact]
    public async Task Leaves_the_item_state_unchanged_while_a_file_is_copied_again()
    {
        var w = PlacedDisc();
        var seen = new List<ItemState>();
        w.Drive.BeforeRead = (path, _, _) => seen.Add(w.State(path));

        await w.ReadAsync(ReadMode.RipAgain);

        Assert.NotEmpty(seen);
        Assert.All(seen, state => Assert.Equal(ItemState.Placed, state));
        Assert.All(w.AudioPaths, path => Assert.Equal(ItemState.Placed, w.State(path)));
    }

    // @spec COPY-054
    [Fact]
    public async Task Leaves_the_existing_file_when_the_candidate_cannot_be_read()
    {
        var w = PlacedDisc();
        w.Drive.FailSameRequest("b.mp3", Midway, Enumerable.Repeat(DriveFailureKind.Unreadable, 20).ToArray());

        await w.ReadAndSettleAsync(ReadMode.RipAgain);

        Assert.Single(w.Library.CallsFor("a.mp3"));
        Assert.Empty(w.Library.CallsFor("b.mp3"));
        Assert.Equal(new[] { OriginalLibraryFile("b.mp3") }, w.Item("b.mp3").LibraryFiles);
        Assert.False(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
    }

    // @spec COPY-055
    [Fact]
    public async Task Tries_only_the_unreadable_files_again_and_places_them_as_for_a_first_copy()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Small, FullyTagged(1));
        w.AddAudio("b.mp3", Small, FullyTagged(2));
        w.SeedRecord(path => path == "b.mp3" ? ItemState.Unreadable : ItemState.Placed);

        await w.ReadAndSettleAsync(ReadMode.TryThoseAgain);

        Assert.Equal(new[] { "b.mp3" }, w.Drive.PathsRead());
        var call = Assert.Single(w.Library.Calls);
        Assert.Equal("Title 2", call.Request.Names!.Title);
        Assert.Equal(w.Source("b.mp3"), call.LocalContent);
        Assert.Equal(ItemState.Placed, w.State("b.mp3"));
        Assert.True(w.Item("b.mp3").Checked);
    }

    // @spec COPY-055
    [Fact]
    public async Task Starts_a_file_tried_again_with_a_drop_count_of_zero()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Big);
        w.SeedRecord();
        w.Drive.FailNextReads(
            "a.mp3", Midway, DriveFailureKind.DriveGone, DriveFailureKind.DriveGone, DriveFailureKind.DriveGone);
        await w.ReadAndSettleAsync();
        Assert.Equal(ItemState.Unreadable, w.State("a.mp3"));

        var later = w.Fork();
        later.Drive.FailNextReads("a.mp3", Midway, DriveFailureKind.DriveGone, DriveFailureKind.DriveGone);
        await later.ReadAndSettleAsync(ReadMode.TryThoseAgain);

        Assert.Equal(0, later.Drive.ReadsOf("a.mp3")[0].Offset);
        Assert.Equal(ItemState.Placed, later.State("a.mp3"));
        Assert.Equal(w.Source("a.mp3"), Assert.Single(later.Library.Calls).LocalContent);
    }

    // @spec COPY-056
    [Theory]
    [InlineData(PresenceOutcome.Superseded)]
    [InlineData(PresenceOutcome.Cancelled)]
    [InlineData(PresenceOutcome.GaveUp)]
    public async Task Discards_candidates_when_the_guard_ends_a_copy_again(PresenceOutcome outcome)
    {
        var w = PlacedDisc();
        w.Drive.FailNextReads("b.mp3", Midway, DriveFailureKind.MediaGone);
        w.Guard.Outcomes.Enqueue(outcome);

        await w.ReadAsync(ReadMode.RipAgain);
        await w.SettleAsync();

        Assert.False(w.WorkingFolderHoldsAnyPartOf("a.mp3"));
        Assert.False(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
        Assert.Empty(w.Library.Calls);
        AssertExistingFilesStand(w);
    }

    // @spec COPY-056
    [Fact]
    public async Task Discards_candidates_when_the_app_closes_during_a_copy_again()
    {
        var w = PlacedDisc();
        using var closing = new CancellationTokenSource();
        w.Drive.BeforeRead = (path, offset, _) =>
        {
            if (path == "b.mp3" && offset >= Midway)
            {
                closing.Cancel();
            }
        };

        try
        {
            await w.ReadAsync(ReadMode.RipAgain, closing.Token);
        }
        catch (OperationCanceledException)
        {
            // Ending by cancellation and ending with a Cancelled result are both a stop.
        }

        await w.SettleAsync();

        Assert.False(w.WorkingFolderHoldsAnyPartOf("a.mp3"));
        Assert.False(w.WorkingFolderHoldsAnyPartOf("b.mp3"));
        Assert.Empty(w.Library.Calls);
        AssertExistingFilesStand(w);
    }
}
