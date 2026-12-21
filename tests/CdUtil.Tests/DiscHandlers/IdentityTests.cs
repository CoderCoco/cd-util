using System.Security.Cryptography;
using System.Text;
using CdUtil.Core.Contracts;
using CdUtil.Tests.DiscHandlers.Fakes;

namespace CdUtil.Tests.DiscHandlers;

public class IdentityTests
{
    private static DriveFailure Broken() => new(DriveFailureKind.Failed, 1117, DriveProbeResult.HealthCheckSucceeded);

    // @spec DISC-010
    [Fact]
    public void An_audio_cd_is_identified_by_its_musicbrainz_disc_id() => TestLoop.Run(async () =>
    {
        var identity = await Harness.IdentityOfAsync(Discs.ExampleAudioCd());

        Assert.Equal(Discs.ExampleDiscId, identity.Value);
    });

    // @spec DISC-010
    [Fact]
    public void A_cd_with_a_data_session_is_identified_by_the_disc_id_of_its_audio_session() => TestLoop.Run(async () =>
    {
        var identity = await Harness.IdentityOfAsync(Discs.MixedDisc());

        // First track 1, last track 2, lead-out 40000 + 150, offsets 150 and 18150.
        var offsets = new int[100];
        offsets[0] = 40150;
        offsets[1] = 150;
        offsets[2] = 18150;
        var text = "0102" + string.Concat(offsets.Select(o => o.ToString("X8")));
        var expected = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(text)))
            .Replace('+', '.').Replace('/', '_').Replace('=', '-');
        Assert.Equal(expected, identity.Value);
    });

    // @spec DISC-011
    [Fact]
    public void A_disc_without_audio_tracks_is_identified_by_serial_label_and_audio_files() => TestLoop.Run(async () =>
    {
        var identity = await Harness.IdentityOfAsync(
            Discs.DataDisc("MUSIC", 0x1A2B3C4D, Discs.File("a.mp3", 100), Discs.File("b.mp3", 200)));

        Assert.Equal(Discs.FileDiscHash(0x1A2B3C4D, "MUSIC", "a.mp3\t100", "b.mp3\t200"), identity.Value);
    });

    // @spec DISC-015, DISC-062
    [Fact]
    public void Hashes_audio_files_only_lower_cased_forward_slashed_in_ordinal_order() => TestLoop.Run(async () =>
    {
        var identity = await Harness.IdentityOfAsync(Discs.DataDisc(
            "My Mix \u00e9", 0x0000AB1C,
            Discs.File("Zed.MP3", 3),
            Discs.Folder("a"),
            Discs.File(@"a\X.flac", 2),
            Discs.File("a-x.ogg", 1),
            Discs.File("Caf\u00e9.wav", 4),
            Discs.File("Track01.cda", 44),
            Discs.File("cover.jpg", 999),
            Discs.Folder("folder.mp3")));

        var expected = Discs.FileDiscHash(0x0000AB1C, "My Mix \u00e9", "a-x.ogg\t1", "a/x.flac\t2", "caf\u00e9.wav\t4", "zed.mp3\t3");
        Assert.Equal(expected, identity.Value);
    });

    // @spec DISC-012
    [Fact]
    public void A_capped_file_disc_is_identified_over_the_listing_as_gathered() => TestLoop.Run(async () =>
    {
        var files = Enumerable.Range(0, 5003).Select(i => Discs.File($"file{i:0000}.mp3", 1000 + i)).ToArray();

        var identity = await Harness.IdentityOfAsync(Discs.DataDisc("ARCHIVE", 5, files));

        var lines = files.Take(5000).Select(f => $"{f.RelativePath}\t{f.SizeBytes}").ToArray();
        Assert.Equal(Discs.FileDiscHash(5, "ARCHIVE", lines), identity.Value);
    });

    // @spec DISC-013
    [Theory]
    [InlineData("contents unreadable")]
    [InlineData("volume unreadable")]
    [InlineData("listing unreadable")]
    [InlineData("no volume")]
    public void A_disc_that_cannot_be_identified_has_no_identity_and_no_record(string fault) => TestLoop.Run(async () =>
    {
        var harness = new Harness();
        var disc = Discs.DataDisc("MUSIC", 5, Discs.File("a.mp3", 1));
        if (fault == "contents unreadable") disc.TocFailure = Broken();
        if (fault == "volume unreadable") disc.VolumeFailure = Broken();
        if (fault == "listing unreadable") disc.FilesFailure = Broken();
        if (fault == "no volume") disc.Volume = null;

        var arrived = await harness.DescribeAsync(
            harness.Create(new FakeHandler("First", PartKind.AudioFiles, claims: false)), disc);

        Assert.Null(arrived.Identity);
        Assert.Empty(harness.Store.Created);
    });
}
