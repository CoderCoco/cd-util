using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>Starting an unfinished disc in the drive over.</summary>
public class StartOverTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");
    private static readonly LibraryFile Old = new(LibraryTree.Mp3, @"MP3\Blur\Parklife\01 - Old.mp3");

    /// <summary>A disc being read, part way through: one track placed, one unreadable, one being read.</summary>
    private static SessionHarness PartRead()
    {
        var h = SessionHarness.Reading(Disc);
        h.Change(Disc, e => e.Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Unreadable, ItemState.Reading)
            .Flagged(PartKind.AudioTracks, 0));
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1 ? i with { LibraryFiles = new[] { Old }, Checked = true } : i).ToList(),
            }).ToList(),
        });
        return h;
    }

    private static IEnumerable<DiscItem> ItemsOf(SessionHarness h) => h.Records.Get(Disc.Id)!.Parts.SelectMany(p => p.Items);

    private static void StartOver(SessionHarness h) => h.Act(() => h.Session.StartOverAsync(None));

    // @spec SES-185
    [Fact]
    public void Says_it_is_starting_over_while_the_read_in_progress_has_not_ended()
    {
        var h = PartRead();
        h.Handlers.EndsWhenCancelled = false;
        h.Advance(TimeSpan.FromSeconds(30));
        var since = h.Clock.Now;

        StartOver(h);

        var step = h.View.Now!.Step!;
        Assert.Equal((StepKind.StartingOver, since), (step.Kind, step.Since));
        Assert.Empty(h.Working.Deleted);

        h.EndReading(Disc, DiscReadEnd.Cancelled);

        Assert.NotEqual(StepKind.StartingOver, h.View.Now!.Step?.Kind);
        Assert.Equal(2, h.Handlers.ProcessCalls.Count);
    }

    // @spec SES-352
    [Fact]
    public void Starting_over_drops_the_marked_parts_and_guesses_with_what_they_keep()
    {
        var h = PartRead();
        h.Change(Disc, e => e with
        {
            Parts = e.Parts.Select(p => p with
            {
                Items = p.Items.Select(i => i.TrackNumber == 1
                    ? i with { Guesses = new[] { new PartGuess(1000, 100, 12) }, MarkedParts = new[] { new MarkedPart(3000, 50) } }
                    : i).ToList(),
            }).ToList(),
        });

        StartOver(h);

        Assert.Equal((Disc.Id, 1), Assert.Single(h.Rip.GuessesDropped));
        Assert.All(ItemsOf(h), i => Assert.Null(i.Guesses));
        Assert.All(ItemsOf(h), i => Assert.Null(i.MarkedParts));
    }

    // @spec SES-149
    [Fact]
    public void Start_over_is_offered_while_the_unfinished_disc_in_the_drive_is_being_read()
    {
        var h = SessionHarness.Reading(Disc);

        Assert.Equal(new[] { DiscAction.StartOver }, h.OfferedActions);
    }

    // @spec SES-149
    [Fact]
    public void Start_over_is_offered_for_an_unfinished_disc_left_in_the_drive_after_the_drive_gave_up()
    {
        var h = SessionHarness.Reading(Disc);

        h.EndReading(Disc, DiscReadEnd.GaveUp);

        Assert.Equal(new[] { DiscAction.StartOver }, h.OfferedActions);
    }

    // @spec SES-149
    [Fact]
    public void Start_over_is_not_offered_once_the_disc_has_left_the_drive()
    {
        var h = SessionHarness.Reading(Disc);

        h.TakeOut();

        Assert.DoesNotContain(DiscAction.StartOver, h.OfferedActions);
        StartOver(h);
        Assert.Empty(h.Working.Deleted);
        Assert.Single(h.Handlers.ProcessCalls);
    }

    // @spec SES-149
    [Fact]
    public void Start_over_is_not_offered_for_a_finished_disc()
    {
        var h = new SessionHarness();
        h.Records.Put(Disc.Record().AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()));
        h.Start();
        h.Insert(Disc);

        Assert.DoesNotContain(DiscAction.StartOver, h.OfferedActions);
        StartOver(h);
        Assert.Empty(h.Working.Deleted);
        Assert.Empty(h.Handlers.ProcessCalls);
    }

    // @spec SES-150
    [Fact]
    public void Start_over_without_room_leaves_the_disc_and_its_reading_as_they_were()
    {
        var h = PartRead();
        h.Act(() => h.Session.SetOutputFormatsAsync(OutputFormats.Flac, None));
        h.Act(() => h.Session.SetVerifyAsync(false, None));
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);
        var before = ItemsOf(h).ToList();

        StartOver(h);

        Assert.Equal(new[] { Disc.Id }, h.Library.StartOverChecks);
        Assert.Equal(OutputFormats.Flac, h.Library.RoomFormats.Last());
        Assert.False(h.Handlers.ProcessCalls.Single().Token.IsCancellationRequested);
        Assert.Empty(h.Working.Deleted);
        Assert.Equal(before, ItemsOf(h));
        Assert.Equal(OutputFormats.Both, h.Records.Get(Disc.Id)!.OutputFormats);
        Assert.True(h.Records.Get(Disc.Id)!.VerifyOn);
        Assert.Contains(h.View.Now!.Messages, m => m.StartsWith("Not enough space"));
        Assert.Contains(SoundKind.Problem, h.Events.Sounds);
    }

    // @spec SES-151
    [Fact]
    public void Start_over_stops_the_reading_discards_the_disc_and_reads_it_afresh()
    {
        var h = PartRead();
        var reservations = h.Library.Reserved.Count;

        StartOver(h);

        Assert.True(h.Handlers.ProcessCalls[0].Token.IsCancellationRequested);
        Assert.Equal(new[] { Disc.Id }, h.Working.Deleted);
        Assert.Equal(2, h.Handlers.ProcessCalls.Count);
        Assert.Equal(ReadMode.StartOver, h.Handlers.ProcessCalls[1].Mode);
        Assert.Equal(1, h.Handlers.MaxRunningAtOnce);
        Assert.All(ItemsOf(h), i =>
        {
            Assert.Equal(ItemState.Pending, i.State);
            Assert.False(i.Checked);
            Assert.Empty(i.FlaggedRegions);
        });
        Assert.Equal(DiscState.Reading, h.Records.Get(Disc.Id)!.State);
        Assert.Equal(reservations + 1, h.Library.Reserved.Count);
        Assert.Empty(h.Library.Released);
        Assert.True(h.View.DiscBeingRead);
        Assert.Equal(new[] { DiscAction.StartOver }, h.OfferedActions);
    }

    // @spec SES-151
    [Fact]
    public void Start_over_resets_both_parts_of_a_disc_with_tracks_and_files()
    {
        var both = TestDisc.Both("disc-B");
        var h = SessionHarness.Reading(both);
        h.Change(both, e => e.AllItems(ItemState.Read).Items(PartKind.AudioFiles, ItemState.Failed, ItemState.Reading));

        StartOver(h);

        Assert.All(h.Records.Get(both.Id)!.States(), s => Assert.Equal(ItemState.Pending, s));
    }

    // @spec SES-151
    [Fact]
    public void Start_over_does_nothing_if_the_disc_is_no_longer_unfinished_when_room_has_been_checked()
    {
        var h = PartRead();
        var room = new TaskCompletionSource<RoomCheck>();
        h.Library.HeldStartOverCheck = room;
        StartOver(h);
        h.ReadToEnd(Disc);

        h.Act(() => room.SetResult(new RoomCheck(true, 1, 2)));

        Assert.Empty(h.Working.Deleted);
        Assert.Single(h.Handlers.ProcessCalls);
    }

    // @spec SES-151
    [Fact]
    public void Start_over_chosen_again_while_one_is_under_way_is_ignored()
    {
        var h = PartRead();
        var room = new TaskCompletionSource<RoomCheck>();
        h.Library.HeldStartOverCheck = room;
        StartOver(h);
        StartOver(h);

        h.Act(() => room.SetResult(new RoomCheck(true, 1, 2)));

        Assert.Equal(new[] { Disc.Id }, h.Working.Deleted);
        Assert.Equal(2, h.Handlers.ProcessCalls.Count);
    }

    // @spec SES-151
    [Fact]
    public void A_start_over_that_fails_part_way_does_not_leave_session_stuck_reading()
    {
        var h = PartRead();
        h.Working.DeleteFailure = new IOException("in use");

        Assert.Throws<IOException>(() => StartOver(h));

        Assert.False(h.View.DiscBeingRead);
        Assert.Equal(new[] { DiscAction.StartOver }, h.OfferedActions);
    }

    // @spec SES-152
    [Fact]
    public void Start_over_stores_the_verify_setting_and_output_formats_in_effect()
    {
        var h = PartRead();
        h.Act(() => h.Session.SetOutputFormatsAsync(OutputFormats.Flac, None));
        h.Act(() => h.Session.SetVerifyAsync(false, None));

        StartOver(h);

        Assert.Equal(OutputFormats.Flac, h.Records.Get(Disc.Id)!.OutputFormats);
        Assert.False(h.Records.Get(Disc.Id)!.VerifyOn);
        Assert.Equal(OutputFormats.Flac, h.Library.RoomFormats.Last());
    }

    // @spec SES-153
    [Fact]
    public void Start_over_keeps_the_library_files_and_notes_that_they_are_to_be_replaced()
    {
        var h = PartRead();

        StartOver(h);

        var first = ItemsOf(h).First();
        Assert.Equal(new[] { Old }, first.LibraryFiles);
        Assert.True(first.LibraryFilesOutdated);
        Assert.False(ItemsOf(h).Last().LibraryFilesOutdated);
        Assert.Empty(h.Files.DeletedFiles.Where(f => f.EndsWith(".mp3")));
    }

    // @spec SES-154
    [Theory]
    [InlineData(NamingStatus.LookingUp)]
    [InlineData(NamingStatus.AwaitingAnswer)]
    [InlineData(NamingStatus.ByPerson)]
    public void Start_over_leaves_the_naming_as_it_stands_and_looks_nothing_up(NamingStatus status)
    {
        var h = PartRead();
        var naming = status == NamingStatus.LookingUp ? Names.LookingUp
            : status == NamingStatus.AwaitingAnswer ? Names.Awaiting : Names.ByPerson("Blur", "Parklife");
        h.Change(Disc, e => e.NamingOfAllParts(naming));
        var folders = h.Records.Get(Disc.Id)!.OwnedLeafFolders;
        var begins = h.Naming.BeginCalls.Count;
        var retries = h.Naming.RetryCalls.Count;

        StartOver(h);

        Assert.Equal(begins, h.Naming.BeginCalls.Count);
        Assert.Equal(retries, h.Naming.RetryCalls.Count);
        Assert.Equal(naming, h.Records.Get(Disc.Id)!.NamingOf(PartKind.AudioTracks));
        Assert.Equal(folders, h.Records.Get(Disc.Id)!.OwnedLeafFolders);
    }

    // @spec SES-151, SES-154
    [Fact]
    public void Reading_that_was_started_over_completes_as_a_first_reading_does()
    {
        var h = PartRead();
        h.Named(Disc);
        StartOver(h);

        h.ReadToEnd(Disc);

        Assert.Equal(new[] { SoundKind.Done }, h.Events.Sounds);
        Assert.Equal("Blur – Parklife is read. Next disc.", h.Events.Notifications.Single().Text);
        Assert.Empty(h.Library.Released);
    }
}
