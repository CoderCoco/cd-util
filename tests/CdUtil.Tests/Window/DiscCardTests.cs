using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>What the cards of the lists say and show.</summary>
public class DiscCardTests
{
    private static readonly DateTimeOffset Inserted = new(2026, 12, 21, 15, 42, 0, TimeSpan.Zero);

    private static ItemView Track(int number, TrackVerdictKind? verdict = null, TrackAudio? audio = null) =>
        Views.Track(number, $"Song {number}", ItemDisplayState.PlacedChecked) with
        {
            Verdict = verdict is { } kind ? new TrackVerdict(kind) : null,
            Audio = audio,
        };

    private static FinishedEntry Entry(string id, int day, params ItemView[] items) =>
        new(new DiscIdentity(id), $"Blur – {id}", Inserted.AddDays(day), items);

    private static WindowHarness Showing(params FinishedEntry[] finished)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Finished = finished });
        return h;
    }

    // @spec UI-281
    [Theory]
    [InlineData("Blur – Parklife", "Parklife", "Blur")]
    [InlineData("Blur – Parklife – disc 2 of 2", "Parklife – disc 2 of 2", "Blur")]
    [InlineData("HOLIDAY_PHOTOS", "HOLIDAY_PHOTOS", null)]
    public void A_name_shows_as_album_over_artist(string name, string title, string? artist) =>
        Assert.Equal(new CardName(title, artist), CardName.Of(name));

    // @spec UI-284
    [Fact]
    public void A_finished_disc_is_tagged_by_how_it_compares()
    {
        var h = Showing(
            Entry("verified", 3, Track(1, TrackVerdictKind.Matches), Track(2, TrackVerdictKind.Matches)),
            Entry("differs", 2, Track(1, TrackVerdictKind.Matches), Track(2, TrackVerdictKind.Differs)),
            Entry("settled", 1, Track(1, TrackVerdictKind.Differs) with { SoundsFine = true }),
            Entry("unknown", 0, Track(1)));

        var tags = h.Window.Main.FinishedDiscs.Select(d => d.Tag).ToArray();

        Assert.Equal(new CardTag("Verified", CardTone.Good), tags[0]);
        Assert.Equal(new CardTag("Scratched", CardTone.Attention), tags[1]);
        Assert.Equal(new CardTag("Verified", CardTone.Good), tags[2]);
        Assert.Null(tags[3]);
    }

    // @spec UI-280, UI-284, UI-289
    [Fact]
    public void A_damaged_disc_says_why_in_the_attention_tone_and_gives_its_cover()
    {
        var files = new[] { new LibraryFile(LibraryTree.Flac, "01.flac") };
        var h = Showing(Entry("damaged", 0, Track(1, TrackVerdictKind.Differs, new TrackAudio(100, files, @"I:\"))));

        var disc = Assert.Single(h.Window.Main.DamagedDiscs);

        Assert.Equal(new CardTag("Track 1 does not match other rips", CardTone.Attention), disc.Tag);
        Assert.Equal(@"I:\01.flac", disc.ArtFile);
    }

    // @spec UI-285
    [Fact]
    public void Only_the_newest_finished_disc_is_open()
    {
        var h = Showing(Entry("new", 1, Track(1)), Entry("old", 0, Track(1)));

        Assert.Equal(new[] { true, false }, h.Window.Main.FinishedDiscs.Select(d => d.IsOpen));
    }

    // @spec UI-286
    [Fact]
    public void A_card_stays_as_the_person_left_it_through_filtering()
    {
        var h = Showing(Entry("new", 1, Track(1)), Entry("old", 0, Track(1)));
        h.Window.Main.FinishedDiscs[0].ToggleOpen();
        h.Window.Main.FinishedDiscs[1].ToggleOpen();

        h.Window.Main.FinishedFilterText = "old";
        h.Window.Main.FinishedFilterText = "";

        Assert.Equal(new[] { false, true }, h.Window.Main.FinishedDiscs.Select(d => d.IsOpen));
    }

    // @spec UI-285
    [Fact]
    public void A_newly_finished_disc_opens_without_closing_the_one_already_open()
    {
        var old = Entry("old", 0, Track(1));
        var h = Showing(old);

        h.Show(Views.MainView() with { Finished = new[] { Entry("new", 1, Track(1)), old } });

        Assert.Equal(new[] { true, true }, h.Window.Main.FinishedDiscs.Select(d => d.IsOpen));
    }

    // @spec UI-289, UI-290
    [Fact]
    public void A_finished_discs_cover_is_in_its_lossless_file_where_there_is_one()
    {
        var files = new[] { new LibraryFile(LibraryTree.Mp3, @"Music\01.mp3"), new LibraryFile(LibraryTree.Flac, @"FLAC\01.flac") };
        var h = Showing(
            Entry("here", 2, Track(1), Track(2, audio: new TrackAudio(100, files, @"I:\"))),
            Entry("mp3", 1, Track(1, audio: new TrackAudio(100, files.Take(1).ToArray(), @"I:\Rips"))),
            Entry("away", 0, Track(1, audio: new TrackAudio(100, files, null))));

        Assert.Equal(
            new[] { @"I:\FLAC\01.flac", @"I:\Rips\Music\01.mp3", null },
            h.Window.Main.FinishedDiscs.Select(d => d.ArtFile));
    }

    // @spec UI-287
    [Fact]
    public void A_chip_says_the_times_without_the_play_mark()
    {
        var item = Track(1, audio: new TrackAudio(75 * 300, new[] { new LibraryFile(LibraryTree.Flac, "a.flac") }, @"I:\")) with
        {
            Spots = new[] { new TrackSpot(RingMarkKind.Voted, 75 * 60, 75) },
        };
        var h = Showing(Entry("new", 0, item));
        var disc = h.Window.Main.FinishedDiscs[0];
        disc.SelectedTrack = disc.Tracks[0];

        var clip = Assert.Single(disc.Tracks[0].ClipsUnder);

        Assert.Equal("0:58 – 1:03", clip.TimesText);
    }

    private sealed class Reader : ICoverReader
    {
        public List<string> Read { get; } = new();
        public Dictionary<string, byte[]?> Pictures { get; } = new();
        public TaskCompletionSource? Hold { get; set; }
        public int Reading { get; private set; }
        public int Most { get; private set; }

        public async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            Read.Add(path);
            Most = Math.Max(Most, ++Reading);
            try
            {
                if (Hold is { } hold)
                {
                    await hold.Task;
                }

                return Pictures.TryGetValue(path, out var picture) ? picture : throw new IOException("away");
            }
            finally
            {
                Reading--;
            }
        }
    }

    // @spec UI-292
    [Fact]
    public async Task A_cover_is_read_once_and_a_failure_is_tried_again()
    {
        var reader = new Reader();
        reader.Pictures["art"] = new byte[] { 1 };
        reader.Pictures["bare"] = null;
        var store = new CoverStore(reader);

        Assert.Equal(new byte[] { 1 }, await store.GetAsync("art"));
        Assert.Equal(new byte[] { 1 }, await store.GetAsync("art"));
        Assert.Null(await store.GetAsync("bare"));
        Assert.Null(await store.GetAsync("bare"));
        Assert.Null(await store.GetAsync("gone"));
        Assert.Null(await store.GetAsync("gone"));

        Assert.Equal(new[] { "art", "bare", "gone", "gone" }, reader.Read);
    }

    // @spec UI-291
    [Fact]
    public async Task Covers_are_read_one_at_a_time()
    {
        var reader = new Reader { Hold = new TaskCompletionSource() };
        reader.Pictures["a"] = new byte[] { 1 };
        reader.Pictures["b"] = new byte[] { 2 };
        var store = new CoverStore(reader);

        var first = store.GetAsync("a");
        var second = store.GetAsync("b");
        var again = store.GetAsync("a");
        reader.Hold.SetResult();
        await Task.WhenAll(first, second, again);

        Assert.Equal(1, reader.Most);
        Assert.Equal(new[] { "a", "b" }, reader.Read);
    }
}
