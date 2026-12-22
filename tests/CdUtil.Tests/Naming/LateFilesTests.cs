using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;
using static CdUtil.Tests.Naming.Harness;

namespace CdUtil.Tests.Naming;

/// <summary>A pick that cannot be completed, and what a name means for files not yet placed.</summary>
public class LateFilesTests
{
    private const string Local = @"C:\Users\someone\AppData\Local\DiscTaker\work\files\Track 10.mp3";
    private static readonly byte[] Image = { 4, 5, 6 };

    private static readonly NamingCandidate[] Candidates =
    {
        new("r1", "Online Artist", "Online Album", 1994, 3),
        new("r2", "Online Artist", "Online Album (reissue)", 2004, 3),
    };

    private readonly Harness h = new();

    /// <summary>A file of the disc that has been copied but is not in the library.</summary>
    private static DiscItem Unplaced(string discPath, ItemState state = ItemState.Read)
        => new(null, discPath, state, false, Array.Empty<FlaggedRegion>(), Array.Empty<LibraryFile>(), false, LackedNames: true);

    private static DiscPart NeedsName(PartKind kind, IReadOnlyList<DiscItem> items)
        => new(kind, items, new PartNaming(NamingStatus.NeedsName, null, Candidates, false), null);

    private GivenName? GivenTo(string discPath)
        => h.Records.Part(Disc, PartKind.AudioFiles).Items.Single(i => i.DiscPath == discPath).Given;

    // @spec NAME-096
    [Theory]
    [InlineData("the request fails")]
    [InlineData("the request is not answered")]
    [InlineData("the server stays busy")]
    public async Task A_pick_whose_release_cannot_be_fetched_changes_nothing_and_says_so(string how)
    {
        var transport = new FakeHttpTransport(h.Clock);
        switch (how)
        {
            case "the request fails":
                transport.Failure = new HttpRequestException("no network");
                break;
            case "the request is not answered":
                transport.Hang = true;
                break;
            default:
                transport.Script(_ => true, new FakeHttpTransport.Answer(503));
                break;
        }

        var musicBrainz = new MusicBrainzClient(new OnlineGate(transport, h.Clock, new FakeSystemInfo()));
        var naming = new NamingService(
            musicBrainz, h.CoverArt, h.Records, h.Library, h.TagReader, h.TagWriter, h.Scaler, h.Clock, h.Diagnostics);
        var events = new List<NamingChangedEvent>();
        naming.NamingChanged += (_, e) => events.Add(e);
        h.PutDisc(parts: NeedsName(PartKind.AudioTracks, AudioPart().Items));

        var pick = naming.ChooseAsync(Disc, PartKind.AudioTracks, Candidates[0], CancellationToken.None);
        await h.Clock.RunUntilAsync(pick, TimeSpan.FromMinutes(2));
        var applied = await pick;
        await naming.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotEmpty(transport.Requests);
        Assert.False(applied);
        var after = h.NamingOf();
        Assert.Equal(NamingStatus.NeedsName, after.Status);
        Assert.Null(after.AppliedResult);
        Assert.Equal(Candidates, after.Candidates);
        Assert.Null(h.Records.Part(Disc, PartKind.AudioTracks).PendingOperation);
        Assert.Empty(h.Records.Updates);
        Assert.Empty(h.Library.Renames);
        Assert.Empty(h.TagWriter.Calls);
        Assert.Empty(events);
    }

    // @spec NAME-096
    [Fact]
    public async Task A_failed_pick_for_a_file_disc_gives_no_file_a_name()
    {
        h.PutDisc(state: DiscState.Read, parts: NeedsName(PartKind.AudioFiles, new[] { Unplaced("1.mp3") }));

        var applied = await h.Naming.ChooseAsync(Disc, PartKind.AudioFiles, Candidates[0], CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(applied);
        Assert.Equal(NamingStatus.NeedsName, h.NamingOf(PartKind.AudioFiles).Status);
        Assert.Null(h.NamingOf(PartKind.AudioFiles).AppliedResult);
        Assert.Null(GivenTo("1.mp3"));
        Assert.Empty(h.Records.Updates);
    }

    /// <summary>A file disc with nameless files placed, waiting and still being copied, and one named file.</summary>
    private void PutMixedFileDisc()
    {
        var placed = h.Copied("1.mp3");
        var named = h.Copied("2.mp3", title: "Two", album: "Mine", albumArtist: "Band");
        h.PutDisc(
            state: DiscState.Reading,
            parts: NeedsName(PartKind.AudioFiles, new[] { Unplaced("4.mp3", ItemState.Pending), placed, Unplaced("3.mp3"), named }));
    }

    // @spec NAME-097
    [Fact]
    public async Task A_picked_release_records_a_number_and_title_for_every_nameless_file_placed_or_not()
    {
        PutMixedFileDisc();
        var release = Release("r1", media: Medium(1, 100, 100, 100, 100));
        h.MusicBrainz.Releases["r1"] = release;

        await h.Choose(Candidate(release, 4), PartKind.AudioFiles);

        Assert.Equal(new GivenName(1, "Medium 1 Track 1"), GivenTo("1.mp3"));
        Assert.Equal(new GivenName(3, "Medium 1 Track 3"), GivenTo("3.mp3"));
        Assert.Equal(new GivenName(4, "Medium 1 Track 4"), GivenTo("4.mp3"));
        Assert.Null(GivenTo("2.mp3"));
    }

    // @spec NAME-097
    [Fact]
    public async Task Use_this_name_anyway_records_each_nameless_files_own_name_and_position()
    {
        PutMixedFileDisc();

        await h.UseAnyway("Typed Album", "Typed Artist", PartKind.AudioFiles);

        Assert.Equal(new GivenName(1, "1"), GivenTo("1.mp3"));
        Assert.Equal(new GivenName(3, "3"), GivenTo("3.mp3"));
        Assert.Equal(new GivenName(4, "4"), GivenTo("4.mp3"));
        Assert.Null(GivenTo("2.mp3"));
    }

    /// <summary>A file disc already named, with two files still waiting; "Track 10" is second in file order.</summary>
    private void PutNamedFileDisc(NamingResult? applied)
        => h.PutDisc(state: DiscState.Read, parts: new DiscPart(
            PartKind.AudioFiles,
            new[] { Unplaced("Track 10.mp3"), Unplaced("Track 2.mp3") },
            Status(applied is null ? NamingStatus.NeedsName : NamingStatus.ByPerson, applied: applied),
            null));

    private Task TagCopied()
        => h.Run(h.Naming.WriteTagsToCopiedFileAsync(Local, Disc, "Track 10.mp3", CancellationToken.None));

    // @spec NAME-098
    [Fact]
    public async Task A_copy_of_a_file_named_by_a_picked_release_is_given_the_releases_fields_where_empty()
    {
        PutNamedFileDisc(new NamingResult(
            "Online Artist", "Online Album", 1994, null, null,
            new[] { new NamedTrack(1, "First", null), new NamedTrack(2, "Second", "Guest") },
            Image, NamingSource.ByPerson, "r1"));

        await TagCopied();

        var write = Assert.Single(h.TagWriter.Calls);
        Assert.Equal(Local, write.Path);
        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Request.Mode);
        var fields = write.Request.Fields;
        Assert.Equal("Second", fields.Title);
        Assert.Equal("Guest", fields.Artist);
        Assert.Equal("Online Album", fields.Album);
        Assert.Equal(2, fields.TrackNumber);
        Assert.Equal(1994, fields.Year);
        Assert.Equal(FakeImageScaler.Output(Image, 600, 600), write.Request.FrontCoverJpeg);
    }

    // @spec NAME-098
    [Fact]
    public async Task A_copy_of_a_file_named_by_use_this_name_anyway_is_given_artist_album_and_number_but_no_title()
    {
        PutNamedFileDisc(new NamingResult(
            "Typed Artist", "Typed Album", null, null, null,
            new[] { new NamedTrack(1, "Track 2", null), new NamedTrack(2, "Track 10", null) },
            null, NamingSource.ByPerson, null));

        await TagCopied();

        var write = Assert.Single(h.TagWriter.Calls);
        Assert.Equal(Local, write.Path);
        Assert.Equal(TagWriteMode.FillEmptyFieldsOnly, write.Request.Mode);
        var fields = write.Request.Fields;
        Assert.Equal("Typed Artist", fields.Artist);
        Assert.Equal("Typed Album", fields.Album);
        Assert.Equal(2, fields.TrackNumber);
        Assert.Null(fields.Title);
        Assert.Null(write.Request.FrontCoverJpeg);
    }

    // @spec NAME-098
    [Fact]
    public async Task Nothing_is_written_into_a_copy_while_the_part_has_no_applied_result()
    {
        PutNamedFileDisc(null);

        await TagCopied();

        Assert.Empty(h.TagWriter.Calls);
    }

    private Task<GivenName?> AskName(string discPath)
        => h.Naming.GiveNameToCopiedFileAsync(Disc, discPath, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

    private static NamingResult Released() => new(
        "Online Artist", "Online Album", 1994, null, null,
        new[] { new NamedTrack(1, "First", null), new NamedTrack(2, "Second", null) },
        null, NamingSource.ByPerson, "r1");

    // @spec NAME-099
    [Fact]
    public async Task A_file_read_after_the_name_was_applied_is_given_its_number_and_title_and_they_are_recorded()
    {
        PutNamedFileDisc(Released());

        var given = await AskName("Track 10.mp3");

        Assert.Equal(new GivenName(2, "Second"), given);
        Assert.Equal(new GivenName(2, "Second"), GivenTo("Track 10.mp3"));
        Assert.Null(GivenTo("Track 2.mp3"));
    }

    // @spec NAME-099
    [Fact]
    public async Task A_file_read_after_use_this_name_anyway_is_given_its_own_name_and_position()
    {
        PutNamedFileDisc(new NamingResult(
            "Typed Artist", "Typed Album", null, null, null,
            new[] { new NamedTrack(1, "Track 2", null), new NamedTrack(2, "Track 10", null) },
            null, NamingSource.ByPerson, null));

        Assert.Equal(new GivenName(2, "Track 10"), await AskName("Track 10.mp3"));
        Assert.Equal(new GivenName(2, "Track 10"), GivenTo("Track 10.mp3"));
    }

    // @spec NAME-100
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task No_name_is_recorded_for_a_file_the_record_does_not_mark_as_lacking_names(bool? lacked)
    {
        h.PutDisc(state: DiscState.Read, parts: new DiscPart(
            PartKind.AudioFiles,
            new[] { Unplaced("1.mp3") with { LackedNames = lacked } },
            Status(NamingStatus.ByPerson, applied: Released()),
            null));

        Assert.Null(await AskName("1.mp3"));
        Assert.Null(GivenTo("1.mp3"));
    }

    // @spec NAME-100
    [Fact]
    public async Task Applying_a_result_records_no_name_for_a_file_the_record_does_not_mark()
    {
        h.PutDisc(state: DiscState.Read, parts: NeedsName(
            PartKind.AudioFiles, new[] { Unplaced("1.mp3") with { LackedNames = null } }));

        await h.UseAnyway("Typed Album", "Typed Artist", PartKind.AudioFiles);

        Assert.Null(GivenTo("1.mp3"));
    }

    // @spec NAME-099
    [Fact]
    public async Task No_name_is_given_while_the_part_has_no_applied_result()
    {
        PutNamedFileDisc(null);

        Assert.Null(await AskName("Track 10.mp3"));
        Assert.Null(GivenTo("Track 10.mp3"));
    }
}
