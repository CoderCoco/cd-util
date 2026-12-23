using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming;

public class RatedDamageTests
{
    private static async Task<int> MarkedSectors(HeardSection[]? heard, SectionSplit[]? splits = null)
    {
        var h = new Harness();
        var part = h.PlacedAudioPart(Harness.Status(NamingStatus.NeedsName));
        h.PutDisc(state: DiscState.Finished, parts: part with
        {
            Items = part.Items.Select(i => i.TrackNumber != 1 ? i : i with
            {
                FlaggedRegions = new[]
                {
                    new FlaggedRegion(FlaggedRegionKind.Disagreement, 1000, 100, false),
                    new FlaggedRegion(FlaggedRegionKind.Disagreement, 5000, 40, false),
                },
                Heard = heard,
                Splits = splits,
            }).ToList(),
        });
        await h.Run(h.Naming.MarkDamageAsync(Harness.Disc, true, CancellationToken.None));
        return h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items[0].Mark?.Sectors ?? 0;
    }

    // @spec NAME-140
    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 140)]
    [InlineData(5, 140)]
    public async Task Only_a_section_rated_1_counts_as_no_damage(int rating, int sectors) =>
        Assert.Equal(sectors, await MarkedSectors(new[] { HeardSection.Rated(1000, 100, rating) }));

    // The first spot lies across the divider, and the last piece has no spot in it.
    // @spec NAME-141
    [Theory]
    [InlineData(1, 1, 40)]
    [InlineData(1, 4, 140)]
    [InlineData(1, null, 140)]
    [InlineData(3, 1, 140)]
    public async Task A_split_section_counts_until_every_piece_is_rated_1(int second, int? third, int sectors)
    {
        var heard = new List<HeardSection> { HeardSection.Rated(850, 200, 1), HeardSection.Rated(1050, 100, second) };
        if (third is { } rating)
        {
            heard.Add(HeardSection.Rated(1150, 100, rating));
        }

        Assert.Equal(sectors, await MarkedSectors(heard.ToArray(), new[] { new SectionSplit(850, 400, new[] { 1050, 1150 }) }));
    }
}
