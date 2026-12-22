using CdUtil.Core.Contracts;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

/// <summary>The latest answer wins over a pick whose release is still being fetched.</summary>
public class LatestAnswerTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);
    private readonly Harness h = new();
    private readonly NamingCandidate a = Candidate(Release("a", title: "Album A"));
    private readonly NamingCandidate b = Candidate(Release("b", title: "Album B"));

    public LatestAnswerTests()
    {
        h.MusicBrainz.Releases["a"] = Release("a", title: "Album A");
        h.MusicBrainz.Releases["b"] = Release("b", title: "Album B");
    }

    private void PutPlacedDisc(DiscIdentity? disc = null)
        => h.PutDisc(disc: disc, state: DiscState.Finished,
            parts: h.PlacedAudioPart(Status(NamingStatus.NeedsName)));

    private Task<bool> Pick(NamingCandidate choice, DiscIdentity? disc = null, PartKind part = PartKind.AudioTracks)
        => h.Naming.ChooseAsync(disc ?? Disc, part, choice, CancellationToken.None);

    private Task Idle() => h.Naming.WhenIdleAsync().WaitAsync(Guard);

    private IEnumerable<string?> RecordedAlbums()
        => h.Records.Updates.Select(e => e.Parts.Single(p => p.Kind == PartKind.AudioTracks).Naming.AppliedResult?.AlbumTitle);

    // @spec NAME-101
    [Fact]
    public async Task A_pick_arriving_after_use_this_name_anyway_is_dropped()
    {
        PutPlacedDisc();
        var release = h.MusicBrainz.HoldRelease("a");
        var pick = Pick(a);
        await h.UseAnyway("Typed Album", "Me");
        var renames = h.Library.Renames.Count;

        release.SetResult();

        Assert.False(await pick.WaitAsync(Guard));
        await Idle();
        Assert.Equal("Typed Album", h.Applied().AlbumTitle);
        Assert.DoesNotContain("Album A", RecordedAlbums());
        Assert.Equal(renames, h.Library.Renames.Count);
        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
    }

    // @spec NAME-101
    [Fact]
    public async Task A_later_answer_given_while_the_cover_is_being_fetched_still_drops_the_pick()
    {
        PutPlacedDisc();
        h.MusicBrainz.Releases["a"] = Release("a", title: "Album A", hasCover: true);
        var cover = h.CoverArt.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pick = Pick(a);
        await h.UseAnyway("Typed Album", "Me");

        cover.SetResult();

        Assert.False(await pick.WaitAsync(Guard));
        await Idle();
        Assert.Equal("Typed Album", h.Applied().AlbumTitle);
        Assert.DoesNotContain("Album A", RecordedAlbums());
    }

    // @spec NAME-102
    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "a")]
    public async Task Of_two_picks_only_the_later_is_applied_whichever_arrives_first(string first, string second)
    {
        PutPlacedDisc();
        var holds = new Dictionary<string, TaskCompletionSource>
        {
            ["a"] = h.MusicBrainz.HoldRelease("a"),
            ["b"] = h.MusicBrainz.HoldRelease("b"),
        };
        var picks = new Dictionary<string, Task<bool>> { ["a"] = Pick(a), ["b"] = Pick(b) };

        holds[first].SetResult();
        await picks[first].WaitAsync(Guard);
        holds[second].SetResult();
        await picks[second].WaitAsync(Guard);
        await Idle();

        Assert.False(picks["a"].Result);
        Assert.True(picks["b"].Result);
        Assert.Equal("Album B", h.Applied().AlbumTitle);
        Assert.DoesNotContain("Album A", RecordedAlbums());
        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
    }

    // @spec NAME-101
    [Fact]
    public async Task A_later_answer_for_another_disc_or_part_does_not_drop_the_pick()
    {
        PutPlacedDisc();
        PutPlacedDisc(OtherDisc);
        h.PutDisc(disc: new DiscIdentity("unused"));
        h.Records.Poke(Disc, e => e with
        {
            Parts = e.Parts.Append(FilesPart(NamingStatus.NeedsName, h.Copied("1.mp3"))).ToList(),
        });
        var release = h.MusicBrainz.HoldRelease("a");
        var pick = Pick(a);
        await h.Run(h.Naming.UseThisNameAnywayAsync(OtherDisc, PartKind.AudioTracks, "Other", "Me", CancellationToken.None));
        await h.UseAnyway("Files", "Me", PartKind.AudioFiles);

        release.SetResult();

        Assert.True(await pick.WaitAsync(Guard));
        await Idle();
        Assert.Equal("Album A", h.Applied().AlbumTitle);
    }

    // @spec NAME-101
    [Fact]
    public async Task A_later_answer_given_while_the_pick_is_being_applied_is_applied_after_it()
    {
        PutPlacedDisc();
        var rename = h.Library.HoldRename = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pick = Pick(a);
        Assert.Equal("Album A", h.Applied().AlbumTitle);

        var later = h.Naming.UseThisNameAnywayAsync(Disc, PartKind.AudioTracks, "Typed Album", "Me", CancellationToken.None);
        rename.SetResult();

        Assert.True(await pick.WaitAsync(Guard));
        await h.Run(later);
        Assert.Equal("Typed Album", h.Applied().AlbumTitle);
        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
    }
}
