using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>A file with no names of its own whose part has since been named.</summary>
public sealed class NamedByDiscRecordTests
{
    private const string Path = @"Mixes\07 whatever.mp3";

    private static readonly GivenName Given = new(3, "Given Title");

    private static CopyWorld OneUnnamedFile()
    {
        var w = new CopyWorld();
        w.AddAudio(Path);
        w.SeedRecord();
        return w;
    }

    /// <summary>What Naming leaves in the disc record when a result is applied to the files part.</summary>
    private static Task ApplyName(CopyWorld w, int? discNumber = null, int? discCount = null, GivenName? given = null)
    {
        var result = new NamingResult(
            "Named Artist", "Named Album", 1994, discNumber, discCount,
            new[] { new NamedTrack(3, "Given Title", null) }, null, NamingSource.ByPerson, "r1");
        return w.Record.UpdateAsync(
            Disc,
            entry => entry with
            {
                Parts = entry.Parts.Select(part => part with
                {
                    Naming = part.Naming with { Status = NamingStatus.ByPerson, AppliedResult = result },
                    Items = part.Items.Select(i => i with { Given = given }).ToList(),
                }).ToList(),
            },
            CancellationToken.None);
    }

    /// <summary>How many placements had been requested each time a copy was handed to Naming.</summary>
    private static List<int> WatchTagging(CopyWorld w)
    {
        var requestsAtTagging = new List<int>();
        w.Naming.OnTagCopied = (_, _) => requestsAtTagging.Add(w.Library.Calls.Count);
        return requestsAtTagging;
    }

    private static void AssertTaggedThenPlacedByName(CopyWorld w, List<int> requestsAtTagging)
    {
        var request = Assert.Single(w.Library.Calls).Request;
        Assert.Equal(new CopiedFileNames("Named Artist", "Named Album", 3, "Given Title", null), request.Names);
        var tagged = Assert.Single(w.Naming.CopiedTagCalls);
        Assert.Equal((request.LocalFilePath, Disc, Path), tagged);
        Assert.StartsWith(w.DiscFolder + @"\", tagged.LocalFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new[] { 0 }, requestsAtTagging);
    }

    // @spec COPY-062, COPY-063, NAME-061
    [Fact]
    public async Task A_file_named_between_being_copied_and_being_placed_is_tagged_and_then_placed_by_that_name()
    {
        var w = OneUnnamedFile();
        var order = WatchTagging(w);
        await w.ReadAsync();
        await ApplyName(w, given: Given);

        await w.SettleAsync();

        AssertTaggedThenPlacedByName(w, order);
        Assert.Equal(ItemState.Placed, w.State(Path));
        Assert.Equal(LibraryTree.Mp3, Assert.Single(w.Item(Path).LibraryFiles).Tree);
    }

    // @spec COPY-062, COPY-063, NAME-061
    [Fact]
    public async Task A_file_held_for_the_save_drive_and_named_meanwhile_is_placed_by_that_name()
    {
        var w = OneUnnamedFile();
        w.Library.Respond = (_, attempt) =>
            attempt == 1 ? Fakes.FakeLibrary.Error(LibraryErrorKind.SaveGone) : null;
        await w.ReadAndSettleAsync();
        Assert.Null(Assert.Single(w.Library.Calls).Request.Names);
        await ApplyName(w, given: Given);
        var order = WatchTagging(w);
        w.Library.Calls.Clear();

        w.Library.RaiseSaveFolderReachable(Save);
        await w.SettleAsync();

        AssertTaggedThenPlacedByName(w, order);
    }

    // @spec COPY-062
    [Fact]
    public async Task A_file_of_a_multi_disc_name_goes_in_the_same_disc_folder_as_the_files_renamed_with_it()
    {
        var w = OneUnnamedFile();
        await w.ReadAsync();
        await ApplyName(w, discNumber: 2, discCount: 2, given: Given);

        await w.SettleAsync();

        var names = Assert.Single(w.Library.Calls).Request.Names;
        Assert.NotNull(names);
        Assert.Equal(2, names.DiscFolderNumber);
    }

    // @spec COPY-064, COPY-062, COPY-063
    [Fact]
    public async Task After_a_restart_a_read_file_with_a_given_name_is_tagged_and_placed_by_it()
    {
        var w = OneUnnamedFile();
        await w.ReadAsync();
        await ApplyName(w, given: Given);
        var next = w.Fork();
        var order = WatchTagging(next);

        await next.Copier.QueueUnplacedAsync(CancellationToken.None);
        await next.SettleAsync();

        AssertTaggedThenPlacedByName(next, order);
        Assert.Equal(ItemState.Placed, next.State(Path));
    }

    // @spec COPY-064
    [Fact]
    public async Task After_a_restart_the_given_name_still_applies_to_a_copy_Naming_had_already_tagged()
    {
        var w = OneUnnamedFile();
        await w.ReadAsync();
        await ApplyName(w, given: Given);

        // Naming writes the name into the working copy, which from then on reads as having names
        // (and keeps a track number of its own); the save drive goes before it can be placed.
        w.Naming.OnTagCopied = (local, _) =>
        {
            var tagged = w.Fs.Peek(local)!.Concat(new byte[] { 1, 2, 3 }).ToArray();
            using (var stream = w.Fs.OpenWrite(local, WriteMode.Create))
            {
                stream.Write(tagged);
            }
        };
        w.Library.Respond = (_, _) => Fakes.FakeLibrary.Error(LibraryErrorKind.SaveGone);
        await w.SettleAsync();
        var held = Assert.Single(w.Library.Calls);
        Assert.Single(w.Naming.CopiedTagCalls);

        var next = w.Fork();
        next.Tags.Register(Path, held.LocalContent!, Tagged("Given Title", "Named Album", "Named Artist", track: 9));
        await next.Copier.QueueUnplacedAsync(CancellationToken.None);
        await next.SettleAsync();

        var request = Assert.Single(next.Library.Calls).Request;
        Assert.Equal(new CopiedFileNames("Named Artist", "Named Album", 3, "Given Title", null), request.Names);
    }

    // @spec COPY-041
    [Fact]
    public async Task A_file_with_no_given_name_keeps_its_place_under_Discs_even_when_the_part_is_named()
    {
        var w = OneUnnamedFile();
        await w.ReadAsync();
        await ApplyName(w, given: null);

        await w.SettleAsync();

        Assert.Null(Assert.Single(w.Library.Calls).Request.Names);
        Assert.Empty(w.Naming.CopiedTagCalls);
    }
}
