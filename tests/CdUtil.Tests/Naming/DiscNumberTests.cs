using CdUtil.Core.Contracts;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

public sealed class DiscNumberTests
{
    private readonly Harness h = new();

    // @spec NAME-118
    [Fact]
    public async Task A_disc_named_from_its_own_text_takes_its_number_from_the_online_lookup()
    {
        h.PutDisc(Description(text: CompleteText()), parts: h.PlacedAudioPart());
        h.MusicBrainz.LookupReturns(Exact(Release("r1", title: "Disc Album", media: new[] { Medium(1, 90, 90), Medium(2, DefaultLengths) })));

        await h.Begin();

        Assert.Equal((2, 2), (h.Applied().DiscNumber, h.Applied().DiscCount));
        Assert.Equal(NamingSource.OnDiscText, h.Applied().Source);
        Assert.Equal(2, h.Library.Renames.Count);
        Assert.Single(h.MusicBrainz.Lookups);
    }

    // @spec NAME-119
    [Theory]
    [InlineData(2)]
    [InlineData(null)]
    public async Task A_typed_disc_number_is_kept_without_a_disc_count(int? typed)
    {
        h.PutDisc();

        await h.Run(h.Naming.UseThisNameAnywayAsync(Disc, PartKind.AudioTracks, "Gold", "Band", CancellationToken.None, typed));

        Assert.Equal((typed, (int?)null), (h.Applied().DiscNumber, h.Applied().DiscCount));
    }
}
