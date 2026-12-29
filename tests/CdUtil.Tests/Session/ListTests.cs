using CdUtil.Core.Contracts;
using CdUtil.Tests.Session.Fakes;

namespace CdUtil.Tests.Session;

public class ListTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static DiscRecordEntry Finished(TestDisc disc, DateTimeOffset? inserted = null, string album = "Parklife") =>
        disc.Record(inserted).AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident("Blur", album));

    // @spec SES-100
    [Fact]
    public void Now_shows_each_tracks_state_and_progress()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        var track = new ItemRef(disc.Id, PartKind.AudioTracks, 1, null);

        Assert.Equal(3, h.View.Now!.Items.Count);
        Assert.All(h.View.Now!.Items, i => Assert.Equal(ItemDisplayState.NotStarted, i.State));

        h.Change(disc, e => e.Items(PartKind.AudioTracks, ItemState.Reading, ItemState.Pending, ItemState.Pending));
        h.Pipeline(p => p.ItemProgress(track, ReadPass.First, 42));
        var item = h.View.Now!.Items.Single(i => i.TrackNumber == 1);
        Assert.Equal(ItemDisplayState.Reading, item.State);
        Assert.Equal(42, item.Percent);

        h.Pipeline(p => p.ItemProgress(track, ReadPass.Second, 10));
        item = h.View.Now!.Items.Single(i => i.TrackNumber == 1);
        Assert.Equal(ItemDisplayState.Checking, item.State);
        Assert.Equal(10, item.Percent);
    }

    // @spec SES-100
    [Fact]
    public void Now_is_shown_with_the_current_waiting_reason()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);

        h.Pipeline(p => p.ReadingPaused(disc.Id, WaitingReason.WaitingForEncoding));

        Assert.Equal(disc.Id, h.View.Now!.Disc);
        Assert.Equal(WaitingReason.WaitingForEncoding, h.View.Status.WaitingReason);
    }

    // @spec SES-101
    [Fact]
    public void Finishing_lists_read_discs_with_the_number_of_items_remaining()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(disc.Record()
            .Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Read, ItemState.Read)
            .NamingOfAllParts(Names.Confident()));

        h.Start();

        var entry = Assert.Single(h.View.Finishing);
        Assert.Equal(disc.Id, entry.Disc);
        Assert.Equal(2, entry.ItemsRemaining);
    }

    // @spec SES-102
    [Fact]
    public void Needs_a_name_gives_count_length_time_inserted_and_partial_text()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var inserted = new DateTimeOffset(2026, 3, 2, 14, 30, 0, TimeSpan.FromHours(1));
        var h = new SessionHarness();
        h.Records.Put(disc.Record(inserted).AllItems(ItemState.Placed).NamingOfAllParts(Names.NeedsName()));
        h.Naming.Suggested[(disc.Id, PartKind.AudioTracks)] = new SuggestedText("Parkl", "Blur");

        h.Start();

        var entry = Assert.Single(h.View.NeedsName);
        Assert.Equal(disc.Id, entry.Disc);
        Assert.Equal(PartKind.AudioTracks, entry.Part);
        Assert.Equal(3, entry.ItemCount);
        Assert.Equal(TimeSpan.FromMinutes(9), entry.TotalLength);
        Assert.Equal(inserted, entry.Inserted);
        Assert.Equal(new SuggestedText("Parkl", "Blur"), entry.PartialOnDiscText);
    }

    // @spec SES-103
    [Fact]
    public void Unfinished_lists_reading_discs_that_are_not_set_aside_and_not_in_the_drive()
    {
        var waiting = TestDisc.AudioCd("disc-waiting");
        var aside = TestDisc.AudioCd("disc-aside");
        var inDrive = TestDisc.AudioCd("disc-in-drive");
        var h = new SessionHarness();
        h.Records.Put(waiting.Record());
        h.Records.Put(aside.Record() with { SetAside = true });
        h.Records.Put(inDrive.Record());
        h.PlaceInDrive(inDrive);

        h.Start();

        Assert.Equal(waiting.Id, Assert.Single(h.View.Unfinished).Disc);
    }

    // @spec SES-104
    [Fact]
    public void Problems_give_time_reason_and_report_and_survive_a_restart()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        var time = h.Clock.Now;
        h.Insert(TestDisc.Unclaimed("disc-X", "Unrecognised disc layout"));
        h.TakeOut();
        h.Insert(disc);
        h.EndReading(disc, DiscReadEnd.Problem, "Could not write the working file");
        h.TakeOut();
        var before = h.View.Problems.OrderBy(p => p.Reason).ToList();

        h.Restart();

        Assert.Equal(before, h.View.Problems.OrderBy(p => p.Reason).ToList());
        Assert.Equal(2, before.Count);
        Assert.All(before, p => Assert.Equal(time, p.Time));
        var path = before.First().ReportPath!;
        Assert.Equal(FakeDiagnostics.TextOf(path), h.Act(() => h.Session.GetReportTextAsync(path, None)));
    }

    // @spec SES-105
    [Fact]
    public void Finished_lists_discs_with_a_placed_item_newest_first_by_name()
    {
        var older = TestDisc.AudioCd("disc-older");
        var newer = TestDisc.AudioCd("disc-newer");
        var nothing = TestDisc.AudioCd("disc-nothing");
        var h = new SessionHarness();
        h.Records.Put(Finished(older, new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero), "Leisure"));
        h.Records.Put(Finished(newer, new DateTimeOffset(2026, 2, 1, 9, 0, 0, TimeSpan.Zero)));
        h.Records.Put(nothing.Record().AllItems(ItemState.Unreadable));

        h.Start();

        Assert.Equal(new[] { newer.Id, older.Id }, h.View.Finished.Select(f => f.Disc));
        Assert.Contains("Blur", h.View.Finished[0].Name);
        Assert.Contains("Parklife", h.View.Finished[0].Name);
        Assert.Contains("Leisure", h.View.Finished[1].Name);
    }

    // @spec SES-105
    [Fact]
    public void Finished_marks_flagged_and_not_checked_tracks()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(Finished(disc).Flagged(PartKind.AudioTracks, 0).NotChecked(PartKind.AudioTracks, 1));

        h.Start();

        var items = h.View.Finished.Single().Items.OrderBy(i => i.TrackNumber).ToList();
        Assert.Equal(
            new[] { ItemDisplayState.Flagged, ItemDisplayState.PlacedNotChecked, ItemDisplayState.PlacedChecked },
            items.Select(i => i.State));
    }

    // @spec SES-105
    [Fact]
    public void Make_report_asks_Diagnostics_for_a_report_on_the_finished_disc()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(Finished(disc));
        h.Start();

        var path = h.Act(() => h.Session.MakeReportAsync(disc.Id, None));

        Assert.Equal(h.Diagnostics.ReportPaths.Single(), path);
        Assert.Equal(disc.Id, h.Diagnostics.Reports.Single().Identity);
        Assert.Empty(h.View.Problems);
    }

    // @spec SES-106
    [Fact]
    public void Forget_this_disc_sets_it_aside_and_keeps_what_is_in_the_library()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(disc.Record().Items(PartKind.AudioTracks, ItemState.Placed, ItemState.Read, ItemState.Reading));
        h.Start();
        var folders = h.Records.Get(disc.Id)!.OwnedLeafFolders;
        var files = h.Records.Get(disc.Id)!.Parts[0].Items[0].LibraryFiles;

        h.Act(() => h.Session.ForgetDiscAsync(disc.Id, None));

        Assert.Equal(disc.Id, Assert.Single(h.Working.Deleted));
        Assert.Contains(disc.Id, h.Library.Released);
        var entry = h.Records.Get(disc.Id)!;
        Assert.True(entry.SetAside);
        Assert.Equal(new[] { ItemState.Placed, ItemState.Pending, ItemState.Pending }, entry.States());
        Assert.Equal(folders, entry.OwnedLeafFolders);
        Assert.Equal(files, entry.Parts[0].Items[0].LibraryFiles);
        Assert.Empty(h.Files.DeletedFiles.Where(f => f.EndsWith(".mp3") || f.EndsWith(".flac")));
        Assert.Empty(h.View.Unfinished);
    }

    // @spec SES-106
    [Fact]
    public void Forget_this_disc_leaves_unreadable_and_failed_items_as_they_are()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(disc.Record().Items(PartKind.AudioTracks, ItemState.Unreadable, ItemState.Failed, ItemState.Read));
        h.Start();

        h.Act(() => h.Session.ForgetDiscAsync(disc.Id, None));

        Assert.Equal(new[] { ItemState.Unreadable, ItemState.Failed, ItemState.Pending }, h.Records.Get(disc.Id)!.States());
    }

    // @spec SES-107
    [Fact]
    public void Wrong_album_opens_the_question_for_a_named_disc_without_the_disc()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(Finished(disc));
        h.Start();

        h.Act(() => h.Session.OpenNamingQuestion(disc.Id, PartKind.AudioTracks));

        Assert.Equal(disc.Id, h.Events.QuestionOnScreen!.Disc);
        Assert.Equal(NamingQuestionOrigin.Other, h.Events.QuestionOnScreen!.Origin);
        Assert.Empty(h.Handlers.MediaArrivedCalls);
    }

    // @spec SES-381
    [Fact]
    public void A_named_finished_disc_can_have_its_songs_edited()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(Finished(disc));
        h.Start();

        Assert.True(h.View.Finished.Single().CanEditSongs);
    }

    // @spec SES-380
    [Fact]
    public void Editing_songs_goes_to_naming_without_the_disc()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = new SessionHarness();
        h.Records.Put(Finished(disc));
        h.Start();
        var songs = new[] { new SongEdit(1, "Mine", null, null) };

        h.Act(() => h.Session.EditSongsAsync(disc.Id, songs, CancellationToken.None));

        var call = Assert.Single(h.Naming.SongEdits);
        Assert.Equal(disc.Id, call.Disc);
        Assert.Equal(songs, call.Songs);
        Assert.Empty(h.Handlers.MediaArrivedCalls);
    }
}
