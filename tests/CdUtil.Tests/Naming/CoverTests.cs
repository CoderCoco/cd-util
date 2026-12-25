using System.Text;
using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

/// <summary>How an audio CD's cover stands, and the one the person looks for.</summary>
public class CoverTests
{
    private static readonly byte[] Picture = { 1, 2, 3 };

    private static NamingResult Result(byte[]? cover = null, string artist = "An Artist", NamingSource source = NamingSource.Online) =>
        new(artist, "An Album", 1994, 1, 1,
            new[] { new NamedTrack(1, "One", null), new NamedTrack(2, "Two", null), new NamedTrack(3, "Three", null) },
            cover, source, "rel-1");

    private static PartNaming Named(byte[]? cover = null, bool retryDue = false) =>
        Harness.Status(NamingStatus.Confident, retryDue, Result(cover));

    // ---- standing ----

    // @spec NAME-160
    [Fact]
    public void A_disc_with_no_name_has_no_cover_standing()
    {
        var h = new Harness();
        h.PutDisc(parts: Harness.AudioPart(naming: Harness.Status(NamingStatus.NeedsName)));

        Assert.Null(h.Naming.CoverOf(Harness.Disc));
    }

    // @spec NAME-160
    [Fact]
    public void A_cover_on_the_applied_result_is_found()
    {
        var h = new Harness();
        h.PutDisc(parts: Harness.AudioPart(naming: Named(Picture)));

        var cover = h.Naming.CoverOf(Harness.Disc)!;

        Assert.Equal((CoverState.Found, "An Album", "An Artist"), (cover.State, cover.Album, cover.Artist));
        Assert.Equal(Picture, cover.Image);
    }

    // @spec NAME-160
    [Fact]
    public void A_name_without_a_cover_is_not_found_and_an_unknown_artist_is_left_out()
    {
        var h = new Harness();
        h.PutDisc(parts: Harness.AudioPart(naming: Harness.Status(NamingStatus.ByPerson, applied: Result(artist: "Unknown Artist"))));

        var cover = h.Naming.CoverOf(Harness.Disc)!;

        Assert.Equal(CoverState.NotFound, cover.State);
        Assert.Null(cover.Artist);
    }

    // @spec NAME-160, NAME-161
    [Fact]
    public async Task While_the_cover_comes_it_is_downloading_and_each_change_is_reported()
    {
        var h = new Harness();
        h.PutDisc();
        var release = Harness.Release("rel-1", hasCover: true);
        h.MusicBrainz.LookupReturns(Harness.Exact(release));
        h.CoverArt.Hold = new TaskCompletionSource();
        var changes = new List<CoverState?>();
        h.Naming.CoverChanged += (_, disc) => changes.Add(h.Naming.CoverOf(disc)?.State);

        await h.Naming.BeginAsync(Harness.Disc, PartKind.AudioTracks, CancellationToken.None);

        Assert.Equal(CoverState.Downloading, h.Naming.CoverOf(Harness.Disc)!.State);
        h.CoverArt.Hold.SetResult();
        await h.Naming.WhenIdleAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(CoverState.NotFound, h.Naming.CoverOf(Harness.Disc)!.State);
        Assert.Equal(CoverState.Downloading, changes[0]);
        Assert.Equal(CoverState.NotFound, changes[^1]);
    }

    // ---- over the real clients ----

    private sealed class Telling(FakeHttpTransport inner) : IProgressHttpTransport
    {
        public TaskCompletionSource Hold { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<HttpGetResponse> GetAsync(Uri address, string userAgent, CancellationToken cancellationToken) =>
            inner.GetAsync(address, userAgent, cancellationToken);

        public Task<HttpGetResponse> GetRangeAsync(Uri address, string userAgent, long from, long to, CancellationToken cancellationToken) =>
            inner.GetRangeAsync(address, userAgent, from, to, cancellationToken);

        public async Task<HttpGetResponse> GetWithProgressAsync(
            Uri address, string userAgent, IProgress<double> received, CancellationToken cancellationToken)
        {
            received.Report(0.6);
            await Hold.Task;
            return new HttpGetResponse(200, Picture);
        }
    }

    private sealed class Online
    {
        public Online()
        {
            Http = new FakeHttpTransport(Clock);
            Transport = new Telling(Http);
            var gate = new OnlineGate(Transport, Clock, new FakeSystemInfo());
            Covers = new CoverArtClient(gate);
            var h = new Harness();
            Records = h.Records;
            Put = () => h.PutDisc(parts: Harness.AudioPart(naming: Named(retryDue: true)));
            Naming = new NamingService(
                new MusicBrainzClient(gate), Covers, h.Records, h.Library, h.TagReader, h.TagWriter, h.Scaler, Clock, h.Diagnostics);
        }

        public FakeClock Clock { get; } = new();
        public FakeHttpTransport Http { get; }
        public Telling Transport { get; }
        public CoverArtClient Covers { get; }
        public FakeRecords Records { get; }
        public Func<DiscRecordEntry> Put { get; }
        public NamingService Naming { get; }
        public List<CoverChoice> Offered { get; } = new();

        public async Task<CoverSearchResult> Search(string text)
        {
            var search = Naming.SearchCoversAsync(Harness.Disc, text, new Collect(Offered), CancellationToken.None);
            await Clock.RunUntilAsync(search, TimeSpan.FromMinutes(5));
            return await search;
        }

        public void Releases(params (string Id, string Group)[] releases) => Http.Json(
            a => a.AbsolutePath == "/ws/2/release",
            "{\"releases\":[" + string.Join(",", releases.Select(r =>
                $"{{\"id\":\"{r.Id}\",\"release-group\":{{\"id\":\"{r.Group}\"}}}}")) + "]}");

        public void Front(string id, byte[] picture) => Http.Bytes(a => a.AbsolutePath == $"/release/{id}/front-1200", picture);

        public IReadOnlyList<string> Pictures => Http.Requests
            .Where(r => r.Address.Host == "coverartarchive.org")
            .Select(r => r.Address.AbsolutePath)
            .ToList();
    }

    private sealed class Collect(List<CoverChoice> into) : IProgress<CoverChoice>
    {
        public void Report(CoverChoice value) => into.Add(value);
    }

    /// <summary>The head of a JPEG that says it has this size; the tag tells two of them apart.</summary>
    private static byte[] Jpeg(int width, int height, byte tag = 0) => new byte[]
    {
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, tag, 0,
        0xFF, 0xC0, 0x00, 0x11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 0, 0,
    };

    // @spec NAME-161
    [Fact]
    public async Task The_share_received_is_given_as_a_whole_percentage()
    {
        var online = new Online();
        online.Put();

        var retry = online.Naming.RetryAsync(RetryTrigger.DiscInserted, Harness.Disc, CancellationToken.None);

        var cover = online.Naming.CoverOf(Harness.Disc)!;
        Assert.Equal((CoverState.Downloading, 60), (cover.State, cover.Percent));
        online.Transport.Hold.SetResult();
        await retry.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(CoverState.Found, online.Naming.CoverOf(Harness.Disc)!.State);
    }

    // @spec NAME-162, NAME-163
    [Fact]
    public async Task A_search_asks_for_every_word_and_offers_the_large_pictures_one_group_each_first()
    {
        var online = new Online();
        online.Releases(("a1", "A"), ("a2", "A"), ("b1", "B"), ("c1", "C"));
        online.Front("a1", Jpeg(1200, 1190));
        online.Front("b1", Jpeg(599, 1200));
        online.Front("a2", Jpeg(600, 600, 1));

        var result = await online.Search("Salt & Timber");

        Assert.Equal(new CoverSearchResult(true, 2), result);
        Assert.Equal(new[] { (1200, 1190), (600, 600) }, online.Offered.Select(c => (c.Width, c.Height)));
        Assert.Equal(
            new[] { "/release/a1/front-1200", "/release/b1/front-1200", "/release/c1/front-1200", "/release/a2/front-1200" },
            online.Pictures);
        var query = Uri.UnescapeDataString(online.Http.Requests[0].Address.Query);
        Assert.Contains("query=(release:\"Salt\" OR artist:\"Salt\") AND (release:\"Timber\" OR artist:\"Timber\")&", query);
    }

    // @spec NAME-163
    [Fact]
    public async Task A_search_offers_a_picture_once_and_stops_after_eight()
    {
        var online = new Online();
        online.Releases(Enumerable.Range(0, 11).Select(i => ($"r{i}", $"g{i}")).ToArray());
        online.Front("r0", Jpeg(800, 800));
        online.Front("r1", Jpeg(800, 800));
        foreach (var i in Enumerable.Range(2, 9))
        {
            online.Front($"r{i}", Jpeg(800, 800, (byte)i));
        }

        var result = await online.Search("album");

        Assert.Equal(8, result.Found);
        Assert.Equal(9, online.Pictures.Count);
    }

    // @spec NAME-163
    [Fact]
    public async Task A_search_tries_no_more_than_twelve_releases()
    {
        var online = new Online();
        online.Releases(Enumerable.Range(0, 20).Select(i => ($"r{i}", $"g{i}")).ToArray());

        await online.Search("album");

        Assert.Equal(12, online.Pictures.Count);
    }

    // @spec NAME-164
    [Fact]
    public async Task Two_pictures_in_a_row_with_no_answer_end_the_search_as_not_answered()
    {
        var online = new Online();
        online.Releases(("a", "A"), ("b", "B"), ("c", "C"));
        online.Http.Bytes(a => a.Host == "coverartarchive.org", Array.Empty<byte>(), 502);

        var result = await online.Search("album");

        Assert.False(result.Answered);
        Assert.Equal(2, online.Pictures.Count);
    }

    // @spec NAME-164
    [Fact]
    public async Task Refused_pictures_do_not_end_the_search()
    {
        var online = new Online();
        online.Releases(("a", "A"), ("b", "B"), ("c", "C"));
        online.Http.Bytes(a => a.Host == "coverartarchive.org" && a.AbsolutePath != "/release/c/front-1200", Array.Empty<byte>(), 403);
        online.Front("c", Jpeg(800, 800));

        var result = await online.Search("album");

        Assert.Equal(new CoverSearchResult(true, 1), result);
    }

    // @spec NAME-164
    [Fact]
    public async Task A_release_search_with_no_answer_is_not_answered()
    {
        var online = new Online();
        online.Http.Failure = new IOException("down");

        var result = await online.Search("album");

        Assert.Equal((false, 0), (result.Answered, result.Found));
    }

    // ---- using a picture ----

    // @spec NAME-165
    [Fact]
    public async Task A_picture_used_is_recorded_and_written_into_the_saved_files()
    {
        var h = new Harness();
        h.PutDisc(parts: h.PlacedAudioPart(Named(retryDue: true)));

        var used = await h.Naming.UseCoverAsync(Harness.Disc, Picture, CancellationToken.None);

        var cover = FakeImageScaler.Output(Picture, 1200, 1200);
        Assert.True(used);
        Assert.Equal(cover, h.Applied().FrontCover);
        Assert.Equal(("An Album", NamingSource.Online), (h.Applied().AlbumTitle, h.Applied().Source));
        Assert.Equal((NamingStatus.Confident, false), (h.NamingOf().Status, h.NamingOf().RetryDue));
        Assert.Null(h.Records.Part(Harness.Disc, PartKind.AudioTracks).PendingOperation);
        Assert.Equal(6, h.TagWriter.Calls.Count);
        Assert.Equal(CoverState.Found, h.Naming.CoverOf(Harness.Disc)!.State);
    }

    // @spec NAME-165, NAME-060, NAME-063
    [Fact]
    public async Task A_picture_used_with_the_save_drive_away_is_kept_and_written_when_it_is_back()
    {
        var h = new Harness();
        h.PutDisc(parts: h.PlacedAudioPart(Named()));
        h.Library.Reachable = false;

        var used = await h.Naming.UseCoverAsync(Harness.Disc, Picture, CancellationToken.None);

        Assert.True(used);
        Assert.Equal(FakeImageScaler.Output(Picture, 1200, 1200), h.Applied().FrontCover);
        Assert.NotNull(h.Records.Part(Harness.Disc, PartKind.AudioTracks).PendingOperation);
        Assert.Empty(h.TagWriter.Calls);

        h.Library.Reachable = true;
        await h.Naming.CompletePendingAsync(CancellationToken.None);

        Assert.Null(h.Records.Part(Harness.Disc, PartKind.AudioTracks).PendingOperation);
        Assert.Equal(6, h.TagWriter.Calls.Count);
    }

    // @spec NAME-166
    [Fact]
    public async Task A_disc_with_no_naming_result_takes_no_picture()
    {
        var h = new Harness();
        h.PutDisc(parts: Harness.AudioPart(naming: Harness.Status(NamingStatus.NeedsName)));

        Assert.False(await h.Naming.UseCoverAsync(Harness.Disc, Picture, CancellationToken.None));
        Assert.Null(h.NamingOf().AppliedResult);
    }

    // @spec NAME-167
    [Fact]
    public async Task A_year_lookup_answered_later_keeps_the_picture_the_person_used()
    {
        var h = new Harness();
        var text = Result(source: NamingSource.OnDiscText) with { AlbumTitle = "Disc Album", ReleaseId = null, Year = null };
        h.PutDisc(
            Harness.Description(text: Harness.CompleteText()),
            parts: Harness.AudioPart(naming: Harness.Status(NamingStatus.Confident, true, text)));
        await h.Naming.UseCoverAsync(Harness.Disc, Picture, CancellationToken.None);
        h.CoverArt.ForRelease["rel-9"] = FakeCoverArt.Cover(new byte[] { 9 });
        h.MusicBrainz.LookupReturns(Harness.Exact(Harness.Release("rel-9", title: "Disc Album")));

        await h.Retry(RetryTrigger.DiscInserted, Harness.Disc);

        Assert.Equal(1994, h.Applied().Year);
        Assert.Equal(FakeImageScaler.Output(Picture, 1200, 1200), h.Applied().FrontCover);
    }
}
