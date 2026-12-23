using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming;

public class RatedDamageTests
{
    // Two spots, 100 and 40 sectors, or as long as asked.
    private static Harness Disc(HeardSection[]? heard, SectionSplit[]? splits = null, int first = 100, DamageMark? mark = null)
    {
        var h = new Harness();
        var part = h.PlacedAudioPart(Harness.Status(NamingStatus.NeedsName));
        h.PutDisc(state: DiscState.Finished, parts: part with
        {
            Items = part.Items.Select(i => i.TrackNumber != 1 ? i : i with
            {
                FlaggedRegions = new[]
                {
                    new FlaggedRegion(FlaggedRegionKind.Disagreement, 1000, first, false),
                    new FlaggedRegion(FlaggedRegionKind.Disagreement, 5000, 40, false),
                },
                Heard = heard,
                Splits = splits,
                Mark = mark,
            }).ToList(),
        });
        return h;
    }

    private static async Task<DamageMark?> Marked(Harness h)
    {
        await h.Run(h.Naming.MarkDamageAsync(Harness.Disc, true, CancellationToken.None));
        return h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items[0].Mark;
    }

    private static HeardSection First(int rating, int length = 100) => HeardSection.Rated(1000, length, rating);

    private static HeardSection Second(int rating) => HeardSection.Rated(5000, 40, rating);

    // @spec NAME-140
    [Theory]
    [InlineData(3, 1, Damage.Flawed)]
    [InlineData(4, 3, Damage.Damaged)]
    [InlineData(2, 5, Damage.Ruined)]
    public async Task The_worst_rating_names_the_track(int first, int second, string label)
    {
        var h = Disc(new[] { First(first), Second(second) });

        var mark = await Marked(h);

        Assert.Equal(label, mark!.Label);
        Assert.All(h.TagWriter.Calls, c => Assert.Equal(label, c.Request.TitleSuffix));
        Assert.All(h.TagWriter.Calls, c => Assert.Equal(Damage.NoteOf(mark), c.Request.Fields.Comment));
        Assert.All(
            h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items[0].LibraryFiles,
            f => Assert.Contains("01 - Track 01" + label + ".", f.RelativePath));
    }

    // @spec DATA-044
    [Fact]
    public async Task A_recorded_file_that_is_gone_does_not_keep_the_marking_pending()
    {
        var h = Disc(new[] { First(4), Second(4) });
        var files = h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items[0].LibraryFiles;
        var gone = files[0].RelativePath;
        // Named as it will be once the track's files are renamed.
        h.Library.Removed.Add(Damage.Marked(Path.ChangeExtension(gone, null), Damage.Damaged, "Track 01") + Path.GetExtension(gone));

        var mark = await Marked(h);

        Assert.False(mark!.Pending);
        Assert.Equal(files.Count - 1, h.TagWriter.Calls.Count);
    }

    // @spec NAME-143
    [Fact]
    public void The_note_says_the_rating() => Assert.Equal(
        "Damaged rip: rated 4 of 5 (damaged), where 5 is the worst.",
        Damage.NoteOf(new DamageMark(0, false, Damage.Damaged)));

    // @spec NAME-140
    [Fact]
    public async Task Ratings_of_1_on_every_section_take_everything_off()
    {
        var h = Disc(new[] { First(1, 900), Second(1) }, first: 900, mark: new DamageMark(940, false, Damage.Unrated));

        Assert.Null(await Marked(h));
        Assert.All(h.TagWriter.Calls, c => Assert.Equal("", c.Request.TitleSuffix));
        Assert.All(h.TagWriter.Calls, c => Assert.Null(c.Request.Fields.Comment));
    }

    // @spec NAME-146
    [Fact]
    public async Task A_worst_rating_of_2_notes_slight_defects_and_names_nothing()
    {
        var h = Disc(new[] { First(2, 900), Second(1) }, first: 900, mark: new DamageMark(940, false, Damage.Unrated));

        var mark = await Marked(h);

        Assert.Equal(new DamageMark(0, false, "", true), mark);
        Assert.All(h.TagWriter.Calls, c => Assert.Equal("", c.Request.TitleSuffix));
        Assert.All(h.TagWriter.Calls, c => Assert.Equal(
            "Slight defects, nothing major: rated 2 of 5, where 5 is the worst.", c.Request.Fields.Comment));
        Assert.True(Damage.IsOurComment(Damage.NoteOf(mark)));
    }

    // @spec NAME-146, NAME-142
    [Fact]
    public async Task The_slight_defects_note_goes_when_the_rating_changes()
    {
        var h = Disc(new[] { First(1), Second(1) }, mark: new DamageMark(0, false, "", true));

        Assert.Null(await Marked(h));
        Assert.All(h.TagWriter.Calls, c => Assert.Null(c.Request.Fields.Comment));
    }

    // @spec NAME-141
    [Fact]
    public async Task A_rating_of_1_or_2_takes_nothing_off_while_a_section_is_not_rated()
    {
        var mark = await Marked(Disc(new[] { First(1, 900) }, first: 900));

        Assert.Equal(new DamageMark(940, false, Damage.Unrated), mark);
    }

    // @spec NAME-141
    [Fact]
    public async Task A_bad_rating_labels_before_every_section_is_rated()
    {
        var mark = await Marked(Disc(new[] { First(3, 900) }, first: 900));

        Assert.Equal(Damage.Flawed, mark!.Label);
    }

    // The first spot lies across the divider, and the last piece has no spot in it.
    // @spec NAME-141
    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, null, true)]
    public async Task A_split_section_is_rated_when_every_piece_is(int second, int? third, bool marked)
    {
        var heard = new List<HeardSection>
        {
            HeardSection.Rated(850, 200, 1), HeardSection.Rated(1050, 100, second), Second(1),
        };
        if (third is { } rating)
        {
            heard.Add(HeardSection.Rated(1150, 100, rating));
        }

        var mark = await Marked(Disc(heard.ToArray(), new[] { new SectionSplit(850, 400, new[] { 1050, 1150 }) }));

        Assert.Equal(marked, mark is not null);
    }

    // @spec NAME-142
    [Fact]
    public async Task A_new_rating_replaces_the_label()
    {
        var h = Disc(new[] { First(5), Second(1) });
        await Marked(h);
        h.Records.Poke(Harness.Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i with { Heard = new[] { First(3), Second(1) } }).ToList(),
            }).ToList(),
        });

        await Marked(h);

        var files = h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items[0].LibraryFiles;
        Assert.All(files, f => Assert.Contains("01 - Track 01 (FLAWED).", f.RelativePath));
    }

    // @spec NAME-145
    [Fact]
    public async Task The_label_no_longer_given_is_replaced()
    {
        var h = Disc(null, first: 900, mark: new DamageMark(940, false));

        var mark = await Marked(h);

        Assert.Equal(Damage.Unrated, mark!.Label);
        Assert.All(h.TagWriter.Calls, c => Assert.Equal(Damage.Unrated, c.Request.TitleSuffix));
    }

    // @spec NAME-144
    [Theory]
    [InlineData("Girls (SONG DAMAGED)", "", "Girls", "Girls")]
    [InlineData("Girls (RUINED)", Damage.Flawed, "Girls", "Girls (FLAWED)")]
    [InlineData("Love (Ruined)", "", "Love (Ruined)", "Love (Ruined)")]
    [InlineData("Love (Ruined)", Damage.Flawed, "Love (Ruined)", "Love (Ruined) (FLAWED)")]
    [InlineData("01 - Love (Ruined) (2) (FLAWED)", "", "Love (Ruined)", "01 - Love (Ruined) (2)")]
    [InlineData("Damaged", Damage.Damaged, "Damaged", "Damaged (DAMAGED)")]
    public void Words_of_the_real_title_are_never_taken_off(string name, string suffix, string real, string expected) =>
        Assert.Equal(expected, Damage.Marked(name, suffix, real));
}
