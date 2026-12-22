using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>What the view says of each track's saved audio, for playing a spot of it.</summary>
public class SavedAudioTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static readonly LibraryFile[] Files =
    {
        new(LibraryTree.Mp3, @"Music\01.mp3"),
        new(LibraryTree.Flac, @"FLAC\01.flac"),
    };

    private static DiscRecordEntry Saved(DiscRecordEntry entry, Func<DiscItem, DiscItem>? change = null) => entry with
    {
        Parts = entry.Parts.Select(p => p with
        {
            Items = p.Items.Select(i => (change ?? (x => x))(i with { LibraryFiles = Files })).ToList(),
        }).ToList(),
    };

    private static SessionHarness Finished(Func<DiscItem, DiscItem>? change = null, bool gone = false)
    {
        var h = new SessionHarness();
        h.Records.Put(Saved(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()), change));
        if (gone)
        {
            h.SaveFolderGone();
        }

        h.Start();
        return h;
    }

    // @spec SES-195, UI-179, UI-181
    [Fact]
    public void A_finished_track_gives_its_length_files_and_save_folder()
    {
        var audio = Finished().View.Finished.Single().Items[0].Audio!;

        Assert.Equal(TestDisc.TrackSectors, audio.LengthSectors);
        Assert.Equal(Files, audio.Files);
        Assert.Equal(SessionHarness.SavePath, audio.SaveFolderPath);
    }

    // @spec SES-195, UI-181
    [Fact]
    public void With_the_save_drive_away_there_is_no_save_folder()
    {
        var audio = Finished(gone: true).View.Finished.Single().Items[0].Audio!;

        Assert.Null(audio.SaveFolderPath);
        Assert.Equal(Files, audio.Files);
    }

    // @spec SES-195, UI-181
    [Fact]
    public void Files_of_an_earlier_read_are_not_the_saved_audio_of_the_spots()
    {
        var outdated = Finished(i => i with { LibraryFilesOutdated = true }).View.Finished.Single().Items[0];
        var again = Finished(i => i with
        {
            ReadingAgain = new TrackReadAgain(Array.Empty<RecoveredRegion>(), Array.Empty<HardToReadRegion>()),
        }).View.Finished.Single().Items[0];

        Assert.Empty(outdated.Audio!.Files);
        Assert.Empty(again.Audio!.Files);
    }

    // @spec SES-195, UI-179, UI-181
    [Fact]
    public void The_disc_in_the_drive_gives_the_same_and_no_files_before_a_track_is_saved()
    {
        var h = SessionHarness.Reading(Disc);

        var audio = h.View.Now!.Items[0].Audio!;

        Assert.Equal(TestDisc.TrackSectors, audio.LengthSectors);
        Assert.Empty(audio.Files);
        Assert.Equal(SessionHarness.SavePath, audio.SaveFolderPath);
    }
}
