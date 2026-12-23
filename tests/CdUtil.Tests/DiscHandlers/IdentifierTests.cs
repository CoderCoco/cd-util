using CdUtil.Core.Contracts;
using CdUtil.Core.DiscHandlers;

namespace CdUtil.Tests.DiscHandlers;

public class IdentifierTests
{
    // Three audio tracks; with the data track, a second session follows the audio one.
    private static TableOfContents Toc(bool dataTrack = false)
    {
        var sessions = new List<TocSession> { new(1, 1, 3, 51000) };
        var tracks = new List<TocTrack>
        {
            new(1, 1, TrackType.Audio, 0, 15000),
            new(2, 1, TrackType.Audio, 15000, 18000),
            new(3, 1, TrackType.Audio, 33000, 18000),
        };
        if (dataTrack)
        {
            sessions.Add(new TocSession(2, 4, 4, 80000));
            tracks.Add(new TocTrack(4, 2, TrackType.Data, 62400, 17600));
        }

        return new TableOfContents(sessions, tracks, Array.Empty<byte>());
    }

    // @spec DISC-070
    [Theory]
    [InlineData(false, "1002a803")]
    [InlineData(true, "1f042a04")]
    public void The_FreeDB_id_counts_every_track_to_the_last_lead_out(bool dataTrack, string expected)
        => Assert.Equal(expected, DiscIdentifiers.FreeDbId(Toc(dataTrack)));

    // @spec DISC-071
    [Theory]
    [InlineData(false, "003-000182b8-000514c9-1002a803")]
    [InlineData(true, "003-0001f400-0006d9e9-1f042a04")]
    public void The_AccurateRip_id_adds_up_the_audio_tracks_and_the_last_lead_out(bool dataTrack, string expected)
        => Assert.Equal(expected, DiscIdentifiers.AccurateRipId(Toc(dataTrack)));

    // @spec DISC-072
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_CUETools_id_is_of_the_audio_tracks_alone(bool dataTrack)
        => Assert.Equal("1Dz6G26C.pJ35Cz6PVYZO9A4dq8-", DiscIdentifiers.CueToolsTocId(Toc(dataTrack)));
}
