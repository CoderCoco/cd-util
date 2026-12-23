using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Naming;

public class DamageMarkTests
{
    private const string Folder = @"MP3\Unknown Artist\" + Harness.PlaceholderAlbum;

    private static FlaggedRegion Voted(int start, int length) => new(FlaggedRegionKind.Disagreement, start, length, false, 10);

    private static Harness Disc(DiscState state, Func<int, DiscItem, DiscItem> change)
    {
        var h = new Harness();
        var part = h.PlacedAudioPart(Harness.Status(NamingStatus.NeedsName));
        h.PutDisc(state: state, parts: part with { Items = part.Items.Select(i => change(i.TrackNumber!.Value, i)).ToList() });
        return h;
    }

    private static Harness Disc(params FlaggedRegion[] onTrackOne) =>
        Disc(DiscState.Finished, (n, i) => n == 1 ? i with { FlaggedRegions = onTrackOne } : i);

    private static Task Mark(Harness h, bool mark = true) => h.Run(h.Naming.MarkDamageAsync(Harness.Disc, mark, CancellationToken.None));

    private static DiscItem Track(Harness h, int number = 1) => h.Records.Part(Harness.Disc, PartKind.AudioTracks).Items[number - 1];

    // @spec NAME-130
    [Fact]
    public void Damaged_audio_is_the_voted_and_silent_sectors_counted_once()
    {
        var regions = new[]
        {
            Voted(0, 100), Voted(50, 100),
            new FlaggedRegion(FlaggedRegionKind.Unreadable, 300, 25, false),
            new FlaggedRegion(FlaggedRegionKind.Unchecked, 500, 400, false),
        };

        Assert.Equal(175, Damage.Sectors(regions, new TrackVerdict(TrackVerdictKind.Differs, 0), false));
        Assert.Equal(175, Damage.Sectors(regions, null, false));
        Assert.Equal(0, Damage.Sectors(regions, new TrackVerdict(TrackVerdictKind.Matches, 3), false));
        Assert.Equal(0, Damage.Sectors(regions, null, true));
    }

    // @spec NAME-131
    [Theory]
    [InlineData(1, "about 1 s")]
    [InlineData(2700, "about 36 s")]
    [InlineData(9022, "about 2 min")]
    public void The_note_says_how_much(int sectors, string amount) =>
        Assert.Equal($"Damaged rip: {amount} of this track is guessed or missing, so it may click or skip.", Damage.Comment(sectors));

    // @spec NAME-131, NAME-136
    [Fact]
    public async Task A_little_damage_gets_a_note_on_every_file_and_no_rename()
    {
        var h = Disc(Voted(0, 749));

        await Mark(h);

        Assert.All(h.Library.Marks, m => Assert.Equal("", m.Suffix));
        Assert.Equal(2, h.TagWriter.Calls.Count);
        Assert.All(h.TagWriter.Calls, c =>
        {
            Assert.Equal(TagWriteMode.DamageMarkOnly, c.Request.Mode);
            Assert.Equal("", c.Request.TitleSuffix);
            Assert.Equal(Damage.Comment(749), c.Request.Fields.Comment);
        });
        Assert.Equal(new DamageMark(749, false, ""), Track(h).Mark);
        Assert.Null(Track(h, 2).Mark);
    }

    // @spec NAME-141, SES-283
    [Fact]
    public async Task Audio_in_a_stretch_said_to_sound_fine_counts_until_every_section_is_rated()
    {
        var h = Disc(Voted(0, 900), Voted(5000, 100));
        h.Records.Poke(Harness.Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i with { Heard = new[] { new HeardSection(0, 900, true) } }).ToList(),
            }).ToList(),
        });

        await Mark(h);

        Assert.Equal(new DamageMark(1000, false, Damage.Unrated), Track(h).Mark);
    }

    // @spec NAME-132
    [Fact]
    public async Task Ten_seconds_of_damage_also_renames_the_track()
    {
        var h = Disc(Voted(0, 750));

        await Mark(h);

        Assert.Equal((1, Damage.Unrated), Assert.Single(h.Library.Marks));
        Assert.All(h.TagWriter.Calls, c => Assert.Equal(Damage.Unrated, c.Request.TitleSuffix));
        Assert.All(Track(h).LibraryFiles, f => Assert.Contains("01 - Track 01 (SCRATCHED).", f.RelativePath));
        Assert.All(Track(h).LibraryFiles, f => Assert.Contains(Harness.PlaceholderAlbum + @"\", f.RelativePath));
    }

    // @spec NAME-133
    [Fact]
    public async Task A_track_said_to_sound_fine_loses_its_mark()
    {
        var h = Disc(Voted(0, 900));
        await Mark(h);
        h.Records.Poke(Harness.Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with { Items = p.Items.Select(i => i with { SoundsFine = true }).ToList() }).ToList(),
        });
        h.TagWriter.Calls.Clear();

        await Mark(h);

        Assert.Equal((1, ""), h.Library.Marks.Last());
        Assert.All(h.TagWriter.Calls, c => Assert.Null(c.Request.Fields.Comment));
        Assert.All(h.TagWriter.Calls, c => Assert.Equal("", c.Request.TitleSuffix));
        Assert.Null(Track(h).Mark);
        Assert.All(Track(h).LibraryFiles, f => Assert.DoesNotContain("SCRATCHED", f.RelativePath));
    }

    // @spec NAME-138
    [Fact]
    public async Task With_marking_off_every_mark_comes_off()
    {
        var h = Disc(Voted(0, 900));
        await Mark(h);

        await Mark(h, mark: false);

        Assert.Null(Track(h).Mark);
        Assert.All(Track(h).LibraryFiles, f => Assert.DoesNotContain("SCRATCHED", f.RelativePath));
    }

    // @spec NAME-134
    [Theory]
    [InlineData(DiscState.Reading, true)]
    [InlineData(DiscState.Read, true)]
    [InlineData(DiscState.Finished, false)]
    public async Task Nothing_is_marked_before_the_disc_is_finished_or_with_its_folder_away(DiscState state, bool reachable)
    {
        var h = Disc(state, (n, i) => i with { FlaggedRegions = new[] { Voted(0, 900) } });
        h.Library.Reachable = reachable;

        await Mark(h);

        Assert.Empty(h.Library.Marks);
        Assert.Empty(h.TagWriter.Calls);
        Assert.Null(Track(h).Mark);
    }

    // @spec NAME-135
    [Fact]
    public async Task An_interrupted_marking_is_completed_next_time()
    {
        var h = Disc(Voted(0, 900));
        h.Library.SaveGoesAfterRewrites = 1;
        await Mark(h);
        Assert.Equal(new DamageMark(900, true, Damage.Unrated), Track(h).Mark);
        h.Library.SaveGoesAfterRewrites = null;
        h.TagWriter.Calls.Clear();

        await Mark(h);

        Assert.Equal(new DamageMark(900, false, Damage.Unrated), Track(h).Mark);
        Assert.Equal(2, h.TagWriter.Calls.Count);
    }

    // @spec NAME-135
    [Fact]
    public async Task A_track_already_marked_is_left_alone()
    {
        var h = Disc(Voted(0, 900));
        await Mark(h);
        h.TagWriter.Calls.Clear();

        await Mark(h);

        Assert.Empty(h.TagWriter.Calls);
        Assert.Single(h.Library.Marks);
    }

    // @spec NAME-137
    [Fact]
    public async Task A_name_that_arrives_late_keeps_the_mark()
    {
        var h = Disc(DiscState.Finished, (n, i) => n == 1 ? i with { Mark = new DamageMark(900, false, Damage.Unrated) } : i);

        await h.UseAnyway("Late Album", "Late Artist");

        var first = h.TagWriter.Calls.Where(c => c.Request.Fields.TrackNumber == 1).ToList();
        Assert.Equal(2, first.Count);
        Assert.All(first, c => Assert.Equal("Track 01 (SCRATCHED)", c.Request.Fields.Title));
        Assert.All(first, c => Assert.Equal(Damage.Comment(900), c.Request.Fields.Comment));
        Assert.All(first, c => Assert.Equal("Late Album", c.Request.Fields.Album));
    }

    // @spec NAME-137
    [Fact]
    public async Task A_full_tag_write_of_a_marked_track_carries_the_mark()
    {
        var h = Disc(DiscState.Finished, (n, i) => n == 1 ? i with { Mark = new DamageMark(900, false, Damage.Unrated) } : i);

        await h.Naming.WriteTagsToEncodedFileAsync(@"C:\work\01.flac", Harness.Disc, 1, null, CancellationToken.None);
        await h.Naming.WriteTagsToEncodedFileAsync(@"C:\work\02.flac", Harness.Disc, 2, null, CancellationToken.None);

        Assert.Equal("Track 01 (SCRATCHED)", h.TagWriter.Calls[0].Request.Fields.Title);
        Assert.Equal(Damage.Comment(900), h.TagWriter.Calls[0].Request.Fields.Comment);
        Assert.Equal("Track 02", h.TagWriter.Calls[1].Request.Fields.Title);
        Assert.Null(h.TagWriter.Calls[1].Request.Fields.Comment);
    }
}
