using System.Text.Json;
using CdUtil.Core.Contracts;
using CdUtil.Core.Naming;
using CdUtil.Tests.Naming.Fakes;

namespace CdUtil.Tests.Naming;

/// <summary>A disc that is also listed inside a multi-disc set.</summary>
public class BoxSetTests
{
    private const string Artist = "Brooks & Dunn";

    // 15 titles, as on the looked-up disc.
    private static readonly string[] Titles =
    {
        "Red Dirt Road", "You Can't Take the Honky Tonk Out of the Girl", "Caroline", "When We Were Kings",
        "That's What She Gets for Loving Me", "My Baby's Everything I Love", "I Used to Know This Song by Heart",
        "Believer", "Señorita", "She Was Born to Run", "Till My Dyin' Day", "Feels Good Don't It",
        "Memory Town", "The Long Goodbye", "Good Day to Be Me",
    };

    private static MbMedium Disc(int position, IReadOnlyList<string> titles, bool matched = true)
        => new(position, titles.Select((t, i) => new MbTrack(i + 1, t, null, TimeSpan.FromSeconds(200))).ToList(), matched);

    private static MbRelease Single(
        string id, string title = "Red Dirt Road", string artist = Artist, string date = "2003-07-15",
        bool hasCover = true, IReadOnlyList<string>? titles = null)
        => Harness.Release(id, title, artist, date, hasCover, media: Disc(1, titles ?? Titles));

    // A five-disc set whose disc number `position` is the looked-up one. The other discs differ.
    private static MbRelease Box(
        string id = "box", string title = "Original Album Classics", string artist = Artist,
        IReadOnlyList<string>? titles = null, int position = 3)
        => Harness.Release(
            id, title, artist, "1999-01-01", true,
            media: Enumerable.Range(1, 5)
                .Select(n => n == position
                    ? Disc(n, titles ?? Titles)
                    : Disc(n, Titles.Select(t => $"Disc {n} {t}").ToList(), matched: false))
                .ToArray());

    private static async Task<Harness> Name(params MbRelease[] releases)
    {
        var h = new Harness();
        h.PutDisc(
            Harness.Description(Enumerable.Repeat(200d, 15).ToArray()),
            parts: Harness.AudioPart(15));
        h.MusicBrainz.LookupReturns(Harness.Exact(releases));
        await h.Begin();
        return h;
    }

    private static void AssertConfident(Harness h, string releaseId)
    {
        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Equal(releaseId, h.Applied().ReleaseId);
    }

    private static void AssertNeedsName(Harness h, params string[] candidates)
    {
        var naming = h.NamingOf();
        Assert.Equal(NamingStatus.NeedsName, naming.Status);
        Assert.Null(naming.AppliedResult);
        Assert.Equal(candidates.Order(), naming.Candidates.Select(c => c.ReleaseId).Order());
    }

    // @spec NAME-093, NAME-021, NAME-026
    [Fact]
    public async Task A_box_set_holding_the_same_disc_is_left_out_and_the_single_disc_release_names_the_disc()
    {
        var h = new Harness();
        h.PutDisc(Harness.Description(Enumerable.Repeat(200d, 15).ToArray()), parts: Harness.AudioPart(15));
        h.CoverArt.ForRelease["single"] = FakeCoverArt.Cover(new byte[] { 7 });
        h.CoverArt.ForRelease["box"] = FakeCoverArt.Cover(new byte[] { 8 });
        // The set is dated earlier, so it would be the one used if it stayed in.
        h.MusicBrainz.LookupReturns(Harness.Exact(Box(), Single("single")));

        await h.Begin();

        AssertConfident(h, "single");
        var applied = h.Applied();
        Assert.Equal("Red Dirt Road", applied.AlbumTitle);
        Assert.Equal(2003, applied.Year);
        Assert.Equal(new byte[] { 7 }, applied.FrontCover);
        Assert.Equal(1, applied.DiscCount);
        Assert.Contains(h.Diagnostics.Lines, l => l.Message.Contains("box") && l.Message.Contains("Original Album Classics"));
    }

    // @spec NAME-093
    [Fact]
    public async Task A_multi_disc_release_of_the_same_title_is_left_out_of_the_choice_of_release_too()
    {
        var h = await Name(Box("deluxe", "Red Dirt Road"), Single("single"));

        AssertConfident(h, "single");
    }

    // @spec NAME-093, NAME-025
    [Fact]
    public async Task Case_punctuation_diacritics_and_ampersands_do_not_keep_a_box_set_in()
    {
        var single = Titles.ToArray();
        single[0] = "Red Dirt Road & Back";
        var boxed = Titles.Select(t => t.ToUpperInvariant()).ToArray();
        boxed[0] = "red-dirt road, and back!";
        boxed[1] = "You cant take the honky-tonk out of the girl";
        boxed[8] = "Senorita";

        var h = await Name(Single("single", titles: single), Box(artist: "BROOKS AND DUNN", titles: boxed));

        AssertConfident(h, "single");
    }

    // @spec NAME-094, NAME-022
    [Theory]
    [InlineData("artist")]
    [InlineData("title")]
    [InlineData("order")]
    [InlineData("count")]
    public async Task A_multi_disc_release_that_differs_stays_in_the_comparison(string difference)
    {
        var titles = Titles.ToList();
        var artist = Artist;
        switch (difference)
        {
            case "artist":
                artist = "Somebody Else";
                break;
            case "title":
                titles[6] = "Another Song";
                break;
            case "order":
                (titles[2], titles[3]) = (titles[3], titles[2]);
                break;
            default:
                titles.RemoveAt(14);
                break;
        }

        var h = await Name(Single("single"), Box(artist: artist, titles: titles));

        AssertNeedsName(h, "single", "box");
    }

    // @spec NAME-095
    [Fact]
    public async Task With_no_single_disc_release_listed_no_box_set_is_left_out()
    {
        var h = await Name(Box("one", "First Collection"), Box("two", "Second Collection"));

        AssertNeedsName(h, "one", "two");
    }

    // @spec NAME-095, NAME-021
    [Fact]
    public async Task A_lone_box_set_is_still_confident()
    {
        var h = await Name(Box());

        AssertConfident(h, "box");
        Assert.Equal(3, h.Applied().DiscNumber);
        Assert.Equal(5, h.Applied().DiscCount);
    }

    // @spec NAME-093, NAME-022
    [Fact]
    public async Task Two_single_disc_albums_remain_candidates_once_the_box_set_is_left_out()
    {
        var other = Titles.Reverse().ToArray();

        var h = await Name(Box(), Single("single"), Single("other", "Another Album", titles: other));

        AssertNeedsName(h, "single", "other");
    }

    // @spec NAME-093
    [Fact]
    public async Task The_disc_compared_is_the_one_holding_the_disc_id_not_the_first_of_the_set()
    {
        // Disc 1 of the set has the single's titles; the looked-up disc is number 3 and differs.
        var box = Box(titles: Titles.Reverse().ToArray());
        var media = box.Media.ToArray();
        media[0] = Disc(1, Titles, matched: false);

        var h = await Name(Single("single"), box with { Media = media });

        AssertNeedsName(h, "single", "box");
    }

    // @spec NAME-093, NAME-014
    [Fact]
    public async Task A_box_set_does_not_cost_a_disc_named_from_its_text_its_year_and_cover()
    {
        var h = new Harness();
        h.PutDisc(Harness.Description(text: Harness.CompleteText()));
        string[] titles = { "One", "Two", "Three" };
        h.MusicBrainz.LookupReturns(Harness.Exact(
            Box(titles: titles), Single("single", "Disc Album", titles: titles)));

        await h.Begin();

        Assert.Equal(2003, h.Applied().Year);
        Assert.Equal("single", h.Applied().ReleaseId);
    }

    // What MusicBrainz sends for a disc-ID lookup: every medium of each release, with its disc IDs.
    private static string LookupJson(string discId)
    {
        object Medium(int position, IEnumerable<string> titles, params string[] discIds) => new Dictionary<string, object>
        {
            ["position"] = position,
            ["format"] = "CD",
            ["track-count"] = titles.Count(),
            ["discs"] = discIds.Select(id => new { id }).ToArray(),
            ["tracks"] = titles.Select((t, i) => new { position = i + 1, number = $"{i + 1}", title = t, length = 200000 }).ToArray(),
        };

        object Release(string id, string title, string date, params object[] media) => new Dictionary<string, object>
        {
            ["id"] = id,
            ["title"] = title,
            ["date"] = date,
            ["artist-credit"] = new[] { new { name = Artist, joinphrase = "", artist = new { id = "a1", name = Artist } } },
            ["release-group"] = new { id = "rg-" + id },
            ["cover-art-archive"] = new { front = false },
            ["media"] = media,
        };

        var box = Enumerable.Range(1, 5)
            .Select(n => n == 3
                ? Medium(n, Titles, "another-pressing-AAAAAAAAAAA-", discId)
                : Medium(n, Titles.Select(t => $"Disc {n} {t}").ToArray(), $"box-disc-{n}-AAAAAAAAAAAAAAAAAA-"))
            .ToArray();

        return JsonSerializer.Serialize(new
        {
            id = discId,
            releases = new[]
            {
                Release("box", "Original Album Classics", "2011", box),
                Release("single", "Red Dirt Road", "2003-07-15", Medium(1, Titles, discId)),
            },
        });
    }

    // @spec NAME-093, NAME-021
    [Fact]
    public async Task A_box_set_in_a_real_MusicBrainz_answer_is_left_out()
    {
        var h = new Harness();
        h.PutDisc(Harness.Description(Enumerable.Repeat(200d, 15).ToArray()), parts: Harness.AudioPart(15));
        var transport = new FakeHttpTransport(h.Clock);
        transport.Json(a => a.AbsolutePath.Contains("/ws/2/discid/"), LookupJson(Harness.Disc.Value));
        var gate = new OnlineGate(transport, h.Clock, new FakeSystemInfo());
        var naming = new NamingService(
            new MusicBrainzClient(gate), h.CoverArt, h.Records, h.Library, h.TagReader, h.TagWriter,
            h.Scaler, h.Clock, h.Diagnostics);

        await naming.BeginAsync(Harness.Disc, PartKind.AudioTracks, CancellationToken.None);
        await h.Clock.RunUntilAsync(naming.WhenIdleAsync(), TimeSpan.FromMinutes(1));

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Equal("single", h.Applied().ReleaseId);
        Assert.Equal("Red Dirt Road", h.Applied().AlbumTitle);
    }

    // The answer MusicBrainz gave on 2026-12-21 for a disc listed both as its own album and
    // inside a five-disc set, saved unchanged apart from the disc ID.
    // @spec NAME-093, NAME-021
    [Fact]
    public async Task The_saved_answer_for_a_disc_also_in_a_five_disc_set_names_it_from_its_own_album()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Naming", "Fixtures", "discid-red-dirt-road.json"))
            .Replace("9EVPRQAqGu3DJGe4yIW3aG8hQbk-", Harness.Disc.Value);
        var h = new Harness();
        h.PutDisc(Harness.Description(Enumerable.Repeat(200d, 15).ToArray()), parts: Harness.AudioPart(15));
        var transport = new FakeHttpTransport(h.Clock);
        transport.Json(a => a.AbsolutePath.Contains("/ws/2/discid/"), json);
        var gate = new OnlineGate(transport, h.Clock, new FakeSystemInfo());
        var naming = new NamingService(
            new MusicBrainzClient(gate), h.CoverArt, h.Records, h.Library, h.TagReader, h.TagWriter,
            h.Scaler, h.Clock, h.Diagnostics);

        await naming.BeginAsync(Harness.Disc, PartKind.AudioTracks, CancellationToken.None);
        await h.Clock.RunUntilAsync(naming.WhenIdleAsync(), TimeSpan.FromMinutes(1));

        Assert.Equal(NamingStatus.Confident, h.NamingOf().Status);
        Assert.Equal("cdeb916b-5895-45a3-a709-b30ace054a71", h.Applied().ReleaseId);
        Assert.Equal("Red Dirt Road", h.Applied().AlbumTitle);
        Assert.Equal("Brooks & Dunn", h.Applied().AlbumArtist);
    }
}
