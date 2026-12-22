using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>Noting that a file lacks names, and asking for the name of one read after the part was named.</summary>
public sealed class LackedNamesTests
{
    private const string Path = @"Mixes\07 whatever.mp3";

    private static readonly GivenName Given = new(3, "Given Title");

    private static readonly NamingResult Result = new(
        "Named Artist", "Named Album", 1994, null, null,
        new[] { new NamedTrack(3, "Given Title", null) }, null, NamingSource.ByPerson, "r1");

    private static CopyWorld OneUnnamedFile()
    {
        var w = new CopyWorld();
        w.AddAudio(Path);
        w.SeedRecord();
        return w;
    }

    private static Task ChangeFilesPart(CopyWorld w, Func<DiscPart, DiscPart> change)
        => w.Record.UpdateAsync(
            Disc,
            entry => entry with { Parts = entry.Parts.Select(change).ToList() },
            CancellationToken.None);

    private static Task ApplyResult(CopyWorld w)
        => ChangeFilesPart(w, p => p with
        {
            Naming = p.Naming with { Status = NamingStatus.ByPerson, AppliedResult = Result },
        });

    /// <summary>The fake Naming answers as the real one does: records the name, then returns it.</summary>
    private static void AnswerWithGiven(CopyWorld w)
        => w.Naming.OnNameRequested = async path =>
        {
            await ChangeFilesPart(w, p => p with
            {
                Items = p.Items.Select(i => i.DiscPath == path ? i with { Given = Given } : i).ToList(),
            });
            return Given;
        };

    // @spec COPY-065
    [Fact]
    public async Task Reading_a_file_records_on_its_item_whether_it_lacks_names()
    {
        var w = new CopyWorld();
        w.AddAudio("named.mp3", info: FullyTagged());
        w.AddAudio("title only.mp3", info: Tagged("A Title"));
        w.AddAudio("untagged.mp3");
        w.SeedRecord();

        await w.ReadAsync();

        Assert.False(w.Item("named.mp3").LackedNames);
        Assert.True(w.Item("title only.mp3").LackedNames);
        Assert.True(w.Item("untagged.mp3").LackedNames);
    }

    // @spec COPY-066, COPY-062, COPY-063
    [Fact]
    public async Task A_nameless_file_read_after_the_part_was_named_is_given_a_name_before_it_is_placed()
    {
        var w = OneUnnamedFile();
        await ApplyResult(w);
        AnswerWithGiven(w);

        await w.ReadAndSettleAsync();

        Assert.Equal((Disc, Path), Assert.Single(w.Naming.NameRequests));
        var request = Assert.Single(w.Library.Calls).Request;
        Assert.Equal(new CopiedFileNames("Named Artist", "Named Album", 3, "Given Title", null), request.Names);
        Assert.Equal(Path, Assert.Single(w.Naming.CopiedTagCalls).DiscPath);
    }

    // @spec COPY-066
    [Fact]
    public async Task No_name_is_asked_for_while_the_part_has_no_applied_result()
    {
        var w = OneUnnamedFile();

        await w.ReadAndSettleAsync();

        Assert.Empty(w.Naming.NameRequests);
        Assert.Null(Assert.Single(w.Library.Calls).Request.Names);
    }

    // @spec COPY-066
    [Fact]
    public async Task No_name_is_asked_for_a_file_that_has_names_of_its_own()
    {
        var w = new CopyWorld();
        w.AddAudio(Path, info: FullyTagged());
        w.SeedRecord();
        await ApplyResult(w);

        await w.ReadAndSettleAsync();

        Assert.Empty(w.Naming.NameRequests);
        Assert.Empty(w.Naming.CopiedTagCalls);
        Assert.Equal("The Album", Assert.Single(w.Library.Calls).Request.Names!.Album);
    }

    // @spec COPY-067
    [Fact]
    public async Task The_recorded_given_name_outranks_tags_the_working_copy_has()
    {
        var w = new CopyWorld();
        w.AddAudio(Path, info: Tagged("Other Title", "Other Album", "Other Artist", track: 9));
        w.SeedRecord();
        await w.ReadAsync();
        await ApplyResult(w);
        await ChangeFilesPart(w, p => p with { Items = p.Items.Select(i => i with { Given = Given }).ToList() });

        await w.SettleAsync();

        Assert.Equal(
            new CopiedFileNames("Named Artist", "Named Album", 3, "Given Title", null),
            Assert.Single(w.Library.Calls).Request.Names);
    }

    // @spec COPY-065, COPY-052
    [Fact]
    public async Task A_copy_tagged_since_it_was_read_still_counts_as_lacking_names()
    {
        var w = OneUnnamedFile();
        await w.ReadAsync();
        var next = w.Fork();
        await next.Copier.QueueUnplacedAsync(CancellationToken.None);

        await next.ReadAsync();

        Assert.True(next.Item(Path).LackedNames);
        Assert.Contains(next.Record.Get(Disc)!.Parts, p => p.Naming.Status == NamingStatus.NeedsName);
    }
}
