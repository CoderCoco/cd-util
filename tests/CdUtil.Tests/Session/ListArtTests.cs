using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>What the lists are given to show a disc's cover and how far along it is.</summary>
public class ListArtTests
{
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static readonly LibraryFile[] Files =
    {
        new(LibraryTree.Mp3, @"Music\01.mp3"),
        new(LibraryTree.Flac, @"FLAC\01.flac"),
    };

    private static DiscRecordEntry WithFirstSaved(DiscRecordEntry entry) => entry with
    {
        Parts = entry.Parts.Select(p => p with
        {
            Items = p.Items.Select((i, n) => n == 0 ? i with { LibraryFiles = Files } : i).ToList(),
        }).ToList(),
    };

    private static DiscRecordEntry Read() => Disc.Record()
        .Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Read, ItemState.Read)
        .NamingOfAllParts(Names.Confident());

    private static SessionHarness With(DiscRecordEntry entry, bool gone = false)
    {
        var h = new SessionHarness();
        h.Records.Put(entry);
        if (gone)
        {
            h.SaveFolderGone();
        }

        h.Start();
        return h;
    }

    private static string FlacPath => SessionHarness.SavePath.TrimEnd('\\') + @"\FLAC\01.flac";

    // @spec SES-280, SES-281
    [Fact]
    public void A_finishing_entry_gives_its_lossless_file_and_its_count_of_items()
    {
        var entry = Assert.Single(With(WithFirstSaved(Read())).View.Finishing);

        Assert.Equal(FlacPath, entry.ArtFile);
        Assert.Equal(3, entry.ItemsTotal);
        Assert.Equal(2, entry.ItemsRemaining);
    }

    // @spec SES-280
    [Fact]
    public void With_nothing_saved_or_the_save_drive_away_there_is_no_file()
    {
        var nothing = Read();
        nothing = nothing with
        {
            Parts = nothing.Parts.Select(p => p with { Items = p.Items.Select(i => i with { LibraryFiles = Array.Empty<LibraryFile>() }).ToList() }).ToList(),
        };
        Assert.Null(Assert.Single(With(nothing).View.Finishing).ArtFile);
        Assert.Null(Assert.Single(With(WithFirstSaved(Read()), gone: true).View.Finishing).ArtFile);
    }

    // @spec SES-280
    [Fact]
    public void An_unfinished_entry_and_a_problem_give_the_file_too()
    {
        var unfinished = With(WithFirstSaved(Disc.Record()));
        Assert.Equal(FlacPath, Assert.Single(unfinished.View.Unfinished).ArtFile);

        var problem = With(WithFirstSaved(Disc.Record()) with
        {
            Problem = new DiscProblem("Could not write", DateTimeOffset.UnixEpoch, null),
        });
        Assert.Equal(FlacPath, Assert.Single(problem.View.Problems).ArtFile);
    }

    // @spec SES-282
    [Fact]
    public void A_problem_of_a_recorded_disc_gives_its_name()
    {
        var h = With(Read() with { Problem = new DiscProblem("Could not write", DateTimeOffset.UnixEpoch, null) });

        Assert.Equal(Assert.Single(h.View.Finishing).Name, Assert.Single(h.View.Problems).Name);
    }
}
