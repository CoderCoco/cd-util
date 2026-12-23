using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class DiscDetailsTests
{
    private static readonly DiscIdentity Disc = new("kT3xQ9mVbn2.LrWc7dYh0aPz5eU-");

    private static readonly NeedsNameEntry Entry = new(
        Disc, PartKind.AudioTracks, 3, TimeSpan.FromSeconds(680), DateTimeOffset.UnixEpoch, new SuggestedText(null, null));

    private static DiscRecordEntry Record(
        DiscIdAnswer? answer = null, LookupFailure? failure = null, int firstStart = 0, bool dataTrack = false,
        OnDiscText? text = null)
    {
        var tracks = new List<TocTrack>
        {
            new(1, 1, TrackType.Audio, firstStart, 15000 - firstStart),
            new(2, 1, TrackType.Audio, 15000, 18000),
            new(3, 1, TrackType.Audio, 33000, 18000),
        };
        var sessions = new List<TocSession> { new(1, 1, 3, 51000) };
        if (dataTrack)
        {
            sessions.Add(new TocSession(2, 4, 4, 80000));
            tracks.Add(new TocTrack(4, 2, TrackType.Data, 62400, 17600));
        }

        var description = new DiscDescription(
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Absent, null, null),
            new(GatherStatus.Gathered, new TableOfContents(sessions, tracks, Array.Empty<byte>()), null),
            new(text is null ? GatherStatus.Absent : GatherStatus.Gathered, text, null),
            new(GatherStatus.Absent, null, null));
        var naming = new PartNaming(NamingStatus.NeedsName, null, Array.Empty<NamingCandidate>(), false, failure)
        {
            DiscIdAnswer = answer,
        };
        return new DiscRecordEntry(
            Disc, DateTimeOffset.UnixEpoch, description, DiscState.Read, false, false,
            new[] { new DiscPart(PartKind.AudioTracks, Array.Empty<DiscItem>(), naming, null) },
            new SaveFolder(@"D:\Music", 1), Array.Empty<string>(), null);
    }

    private static async Task<(WindowHarness H, DiscDetailsViewModel Details)> Opened(DiscRecordEntry record)
    {
        var h = new WindowHarness();
        h.Session.Records[Disc] = record;
        h.Show(Views.MainView() with { NeedsName = new[] { Entry } });
        await h.Window.Main.ToggleDiscDetailsAsync(Entry);
        return (h, h.Window.Main.DiscDetails!);
    }

    private static string Value(IReadOnlyList<DiscDetailRow> rows, string label) => rows.Single(r => r.Label == label).Value;

    // @spec UI-340
    [Fact]
    public async Task One_cards_details_are_open_until_closed_or_the_disc_has_its_name()
    {
        var (h, _) = await Opened(Record());

        await h.Window.Main.ToggleDiscDetailsAsync(Entry);
        Assert.Null(h.Window.Main.DiscDetails);

        await h.Window.Main.ToggleDiscDetailsAsync(Entry);
        h.Show(Views.MainView());
        Assert.Null(h.Window.Main.DiscDetails);
    }

    // @spec UI-340
    [Fact]
    public async Task The_open_details_follow_the_record()
    {
        var (h, details) = await Opened(Record());
        h.Session.Records[Disc] = Record() with
        {
            Codes = new DiscCodes(new DiscCode(true, "0743215587240"), new DiscCode(true, null), 1),
        };

        h.Show(Views.MainView() with { NeedsName = new[] { Entry } });

        Assert.Same(details, h.Window.Main.DiscDetails);
        Assert.Equal("0743215587240", Value(details.OnDisc, "Barcode (UPC)"));
        Assert.Equal("None on this disc", Value(details.OnDisc, "ISRC, track 1"));
    }

    // @spec UI-341, UI-342, UI-343
    [Fact]
    public async Task The_details_give_the_ids_what_is_on_the_disc_and_the_track_lengths()
    {
        var (_, details) = await Opened(Record());

        Assert.Equal(
            new[] { "MusicBrainz disc ID", "FreeDB / CDDB ID", "AccurateRip ID", "CUETools TOC ID" },
            details.Ids.Select(r => r.Label));
        Assert.Equal(Disc.Value, details.Ids[0].Value);
        Assert.Equal("1002a803", details.Ids[1].Value);
        Assert.All(details.Ids, r => Assert.True(r.CanCopy));
        Assert.Equal("None on this disc", Value(details.OnDisc, "CD-Text"));
        Assert.Equal("Not read", Value(details.OnDisc, "Barcode (UPC)"));
        Assert.Equal("3 tracks · 11:20 · no data track · no hidden track", Value(details.OnDisc, "Layout"));
        Assert.Equal(
            new[] { new DiscTrackLength("01", "3:20"), new DiscTrackLength("02", "4:00"), new DiscTrackLength("03", "4:00") },
            details.Tracks);
    }

    // @spec UI-342
    [Fact]
    public async Task The_layout_tells_of_a_data_track_and_of_audio_space_before_track_1()
    {
        var text = new OnDiscText(Array.Empty<byte>(), new DecodedCdText("Salt", "Lanterns", Array.Empty<DecodedCdTextTrack>()));

        var (_, details) = await Opened(Record(firstStart: 4500, dataTrack: true, text: text));

        Assert.Equal("3 tracks · 10:20 · 1 data track · 1:00 before track 1", Value(details.OnDisc, "Layout"));
        Assert.Equal("Lanterns – Salt", Value(details.OnDisc, "CD-Text"));
    }

    // @spec UI-342
    [Fact]
    public async Task A_drive_that_did_not_answer_is_said_so()
    {
        var (_, details) = await Opened(Record() with
        {
            Codes = new DiscCodes(new DiscCode(false, null), new DiscCode(false, null), 1),
        });

        var barcode = details.OnDisc.Single(r => r.Label == "Barcode (UPC)");
        Assert.Equal("The drive did not answer", barcode.Value);
        Assert.False(barcode.CanCopy);
    }

    public static TheoryData<DiscIdAnswer?, string[]> Answers => new()
    {
        { new DiscIdAnswer(MbDiscMatch.None, 0, 0), new[] { "no album has this disc ID", "nothing within 2 s on every track" } },
        { new DiscIdAnswer(MbDiscMatch.Approximate, 3, 2), new[] { "no album has this disc ID", "2 albums within 2 s on every track" } },
        { new DiscIdAnswer(MbDiscMatch.Exact, 2, 0), new[] { "2 albums have this disc ID" } },
        { null, new[] { "asked, but the answer was not kept" } },
    };

    // @spec UI-344
    [Theory]
    [MemberData(nameof(Answers))]
    public async Task Where_it_looked_says_what_MusicBrainz_answered(DiscIdAnswer? answer, string[] expected)
    {
        var (_, details) = await Opened(Record(answer));

        Assert.Equal(expected, details.Lookups.Where(l => l.Where.StartsWith("MusicBrainz", StringComparison.Ordinal)).Select(l => l.Answer));
    }

    // @spec UI-344
    [Fact]
    public async Task A_lookup_without_an_answer_gives_its_cause()
    {
        var (_, details) = await Opened(Record(failure: new LookupFailure(LookupFailureCause.SiteError, 503)));

        Assert.Equal("no answer: the site gave error 503", details.Lookups[0].Answer);
    }

    // @spec UI-344
    [Theory]
    [InlineData(null, 0, "not asked")]
    [InlineData(RipLookupOutcome.NotInDatabase, 0, "not in the database")]
    [InlineData(RipLookupOutcome.Found, 23, "23 other rips of this disc")]
    public async Task Where_it_looked_says_what_the_CUETools_Database_answered(RipLookupOutcome? outcome, int rips, string expected)
    {
        var record = Record() with
        {
            RipLookup = outcome is { } o ? new RipLookupResult(o) : null,
            RipLookupRips = rips,
        };

        var (_, details) = await Opened(record);

        Assert.Equal(expected, details.Lookups.Single(l => l.Where == "CUETools Database").Answer);
    }

    // @spec UI-345
    [Fact]
    public async Task A_value_or_everything_can_be_copied()
    {
        var (h, details) = await Opened(Record());

        details.Copy(details.Ids[1]);
        details.CopyAll();

        Assert.Equal("1002a803", h.Shell.ClipboardTexts[0]);
        var all = h.Shell.ClipboardTexts[1];
        Assert.All(details.Ids.Concat(details.OnDisc), r => Assert.Contains($"{r.Label}: {r.Value}", all));
        Assert.Contains("01  3:20", all);
        Assert.All(details.Lookups, l => Assert.Contains($"{l.Where}: {l.Answer}", all));
    }

    // @spec UI-346
    [Fact]
    public async Task The_MusicBrainz_search_opens_the_page_for_the_discs_table_of_contents()
    {
        var (h, details) = await Opened(Record(dataTrack: true));

        details.OpenMusicBrainzSearch();

        Assert.Equal(
            $"https://musicbrainz.org/cdtoc/attach?id={Disc.Value}&tracks=3&toc=1+3+51150+150+15150+33150",
            h.Shell.OpenedAddresses.Single().AbsoluteUri);
    }

    // @spec UI-347
    [Fact]
    public async Task Looking_again_is_asked_once_while_it_runs()
    {
        var (h, details) = await Opened(Record());
        h.Session.HeldLookAgain = new TaskCompletionSource();

        var first = details.LookAgainAsync();
        await details.LookAgainAsync();
        Assert.True(details.IsLookingAgain);
        h.Session.HeldLookAgain.SetResult();
        await first;

        Assert.False(details.IsLookingAgain);
        Assert.Equal(new[] { Disc }, h.Session.LookAgainRequests);
    }
}
