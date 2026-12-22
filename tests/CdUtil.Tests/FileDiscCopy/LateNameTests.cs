using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>A name that arrives while a placement is in flight, and fill-in of files placed under a given name.</summary>
public sealed class LateNameTests
{
    private const string Path = @"Mixes\07 whatever.mp3";
    private const string Second = @"Mixes\08 another.mp3";

    private static CopyWorld Unnamed(EmbeddedInfo? info = null, params string[] more)
    {
        var w = new CopyWorld();
        w.AddAudio(Path, info: info);
        foreach (var path in more)
        {
            w.AddAudio(path);
        }

        w.SeedRecord();
        return w;
    }

    /// <summary>
    /// What Naming leaves in the disc record when "Use this name anyway" is applied to the files
    /// part: a result with no year or cover and, when <paramref name="given"/>, a number and
    /// title on every item.
    /// </summary>
    private static Task ApplyName(CopyWorld w, bool given = true)
        => w.Record.UpdateAsync(
            Disc,
            entry => entry with
            {
                Parts = entry.Parts.Select(part =>
                {
                    var order = part.Items.Select(i => i.DiscPath!).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
                    var tracks = order.Select((p, i) => new NamedTrack(i + 1, System.IO.Path.GetFileNameWithoutExtension(p), null)).ToList();
                    var result = new NamingResult(
                        "Typed Artist", "Typed Album", null, null, null, tracks, null, NamingSource.ByPerson, null);
                    return part with
                    {
                        Naming = part.Naming with { Status = NamingStatus.ByPerson, AppliedResult = result },
                        Items = part.Items
                            .Select(i => given
                                ? i with { Given = new GivenName(order.IndexOf(i.DiscPath!) + 1, tracks[order.IndexOf(i.DiscPath!)].Title) }
                                : i)
                            .ToList(),
                    };
                }).ToList(),
            },
            CancellationToken.None);

    /// <summary>The name is applied as the placement request is being answered.</summary>
    private static void NameWhilePlacing(CopyWorld w, bool given = true)
    {
        var applied = false;
        w.Library.OnPlace = _ =>
        {
            if (!applied)
            {
                applied = true;
                ApplyName(w, given).GetAwaiter().GetResult();
            }
        };
    }

    // @spec COPY-068
    [Fact]
    public async Task A_file_named_while_it_was_being_placed_without_names_is_handed_to_Naming_as_a_library_file()
    {
        var w = Unnamed();
        NameWhilePlacing(w);
        var stateAtHandOver = new List<(ItemState State, int LibraryFiles)>();
        w.Naming.OnTagPlaced = path => stateAtHandOver.Add((w.State(path), w.Item(path).LibraryFiles.Count));

        await w.ReadAndSettleAsync();

        Assert.Null(Assert.Single(w.Library.Calls).Request.Names);
        Assert.Equal((Disc, Path), Assert.Single(w.Naming.PlacedTagCalls));
        Assert.Equal((ItemState.Placed, 1), Assert.Single(stateAtHandOver));
    }

    // @spec COPY-068
    [Fact]
    public async Task A_file_placed_with_names_is_not_handed_over_again()
    {
        var w = Unnamed();
        await w.ReadAsync();
        await ApplyName(w);

        await w.SettleAsync();

        Assert.NotNull(Assert.Single(w.Library.Calls).Request.Names);
        Assert.Empty(w.Naming.PlacedTagCalls);
    }

    // @spec COPY-068
    [Fact]
    public async Task A_file_the_result_gave_no_name_is_not_handed_over()
    {
        var w = Unnamed();
        NameWhilePlacing(w, given: false);

        await w.ReadAndSettleAsync();

        Assert.Equal(ItemState.Placed, w.State(Path));
        Assert.Empty(w.Naming.PlacedTagCalls);
    }

    // @spec COPY-069
    [Fact]
    public async Task A_file_placed_under_a_given_name_without_cover_or_year_is_passed_to_fill_in()
    {
        var w = Unnamed();
        await w.ReadAsync();
        await ApplyName(w);

        await w.SettleAsync();

        Assert.Equal(Disc, Assert.Single(w.Naming.FillInCalls));
    }

    // @spec COPY-069
    [Fact]
    public async Task A_disc_where_every_file_is_nameless_is_still_passed_to_fill_in()
    {
        var w = Unnamed(more: Second);
        await w.ReadAsync();
        await ApplyName(w);

        await w.SettleAsync();

        Assert.All(w.Library.Calls, c => Assert.NotNull(c.Request.Names));
        Assert.Equal(2, w.Library.Calls.Count);
        Assert.Equal(Disc, Assert.Single(w.Naming.FillInCalls));
    }

    // @spec COPY-069
    [Fact]
    public async Task Fill_in_of_files_placed_under_a_given_name_does_not_delay_their_placement()
    {
        var w = Unnamed(more: Second);
        w.Naming.FillInResult = new TaskCompletionSource().Task;
        await w.ReadAsync();
        await ApplyName(w);

        await w.SettleAsync();

        Assert.Equal(ItemState.Placed, w.State(Path));
        Assert.Equal(ItemState.Placed, w.State(Second));
        Assert.Single(w.Events.Completed);
        Assert.Single(w.Naming.FillInCalls);
    }

    // @spec COPY-069
    [Fact]
    public async Task A_file_placed_under_a_given_name_that_has_its_own_cover_and_year_is_not_passed_to_fill_in()
    {
        var w = Unnamed(Tagged(year: 1999, cover: true));
        await w.ReadAsync();
        await ApplyName(w);

        await w.SettleAsync();

        Assert.NotNull(Assert.Single(w.Library.Calls).Request.Names);
        Assert.Empty(w.Naming.FillInCalls);
    }
}
