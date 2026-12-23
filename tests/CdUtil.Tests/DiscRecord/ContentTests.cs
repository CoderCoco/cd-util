using System.Text.Json;
using System.Text.Json.Nodes;
using CdUtil.Core.Contracts;
using CdUtil.Tests.DiscRecord.Fakes;

namespace CdUtil.Tests.DiscRecord;

public class ContentTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec REC-028
    [Fact]
    public async Task A_started_disc_gets_an_entry_in_state_reading_with_a_part_per_handler_and_every_item_pending()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        var newDisc = Sample.NewDisc(Sample.DiscA, tracks: 3, files: 2, verifyOn: false);

        var created = await store.CreateAsync(newDisc, None);

        Assert.Equal(Sample.DiscA, created.Identity);
        Assert.Equal(DiscState.Reading, created.State);
        Assert.Equal(new[] { PartKind.AudioTracks, PartKind.AudioFiles }, created.Parts.Select(p => p.Kind));
        var tracks = created.Part(PartKind.AudioTracks);
        Assert.Equal(new int?[] { 1, 2, 3 }, tracks.Items.Select(i => i.TrackNumber));
        Assert.All(tracks.Items, i => Assert.Null(i.DiscPath));
        var files = created.Part(PartKind.AudioFiles);
        Assert.Equal(new[] { @"Rock\01 Song.mp3", @"Rock\02 Song.mp3" }, files.Items.Select(i => i.DiscPath));
        Assert.All(files.Items, i => Assert.Null(i.TrackNumber));
        Assert.All(created.Parts.SelectMany(p => p.Items), item =>
        {
            Assert.Equal(ItemState.Pending, item.State);
            Assert.False(item.Checked);
            Assert.Empty(item.FlaggedRegions);
            Assert.Empty(item.LibraryFiles);
            Assert.False(item.TagsNotWritable);
        });
        Assert.All(created.Parts, p => Assert.Null(p.PendingOperation));
        Assert.False(created.SetAside);
        Assert.Empty(created.OwnedLeafFolders);
        Assert.Null(created.Problem);

        // The entry is on disk from the moment the disc is started.
        var restarted = await world.StartAppAsync();
        Sample.AssertSameContent(created, restarted.Get(Sample.DiscA));
        Sample.AssertSameContent(created, store.Get(Sample.DiscA));
    }

    // @spec REC-010
    [Fact]
    public async Task An_entry_holds_identity_time_description_state_verify_set_aside_parts_save_folder_owned_folders_and_problem()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        var newDisc = new NewDiscRecord(
            Sample.DiscC,
            Sample.Inserted,
            Sample.FileDiscDescription(),
            VerifyOn: true,
            new SaveFolder(@"E:\Music", 0x5A7E0001),
            new[] { new NewDiscPart(PartKind.AudioFiles, new[] { new NewDiscItem(null, @"Rock\01 Song.mp3") }) });
        await store.CreateAsync(newDisc, None);
        var problem = new DiscProblem("The drive stopped answering", Sample.Inserted.AddMinutes(7), World.LocalData + @"\reports\2026-03-14 09-33.txt");
        var owned = new[] { @"MP3\Various Artists\Mix 2009", @"Discs\MIX_2009\Rock" };

        var updated = await store.UpdateAsync(Sample.DiscC, e => e with { SetAside = true, OwnedLeafFolders = owned, Problem = problem }, None);

        var restarted = await world.StartAppAsync();
        var entry = restarted.Get(Sample.DiscC);
        Assert.NotNull(entry);
        Assert.Equal(Sample.DiscC, entry.Identity);
        Assert.Equal(Sample.Inserted, entry.FirstInserted);
        Assert.Equal(Sample.Inserted.Offset, entry.FirstInserted.Offset);
        Sample.AssertSameContent(Sample.FileDiscDescription(), entry.Description);
        Assert.Equal(DiscState.Reading, entry.State);
        Assert.True(entry.VerifyOn);
        Assert.True(entry.SetAside);
        Assert.Equal(PartKind.AudioFiles, Assert.Single(entry.Parts).Kind);
        Assert.Equal(new SaveFolder(@"E:\Music", 0x5A7E0001), entry.SaveFolder);
        Assert.Equal(owned, entry.OwnedLeafFolders);
        Assert.Equal(problem, entry.Problem);
        Sample.AssertSameContent(updated, entry);
    }

    // @spec REC-010
    [Theory]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    [InlineData(OutputFormats.Both)]
    public async Task An_entry_keeps_the_discs_output_formats(OutputFormats formats)
    {
        var world = new World();
        var store = await world.StartAppAsync();

        var created = await store.CreateAsync(Sample.NewDisc(Sample.DiscA) with { OutputFormats = formats }, None);

        Assert.Equal(formats, created.OutputFormats);
        Assert.Equal(formats, (await world.StartAppAsync()).Get(Sample.DiscA)!.OutputFormats);
    }

    // @spec REC-044
    [Fact]
    public async Task An_entry_stored_without_output_formats_reads_as_both()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA) with { OutputFormats = OutputFormats.Flac }, None);
        var path = world.RecordFileOf(Sample.DiscA);
        var root = System.Text.Json.Nodes.JsonNode.Parse(world.Fs.ReadAllBytes(path))!.AsObject();
        Assert.True(root["entry"]!.AsObject().Remove("outputFormats"), "The record file has no output formats.");
        world.Fs.WriteAllBytes(path, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(root));

        var restarted = await world.StartAppAsync();

        Assert.Equal(OutputFormats.Both, restarted.Get(Sample.DiscA)!.OutputFormats);
    }

    // @spec REC-010
    [Fact]
    public async Task An_entry_keeps_the_full_description_of_a_disc_with_audio_tracks_and_verify_off()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 3, verifyOn: false), None);

        var entry = (await world.StartAppAsync()).Get(Sample.DiscA);
        Assert.NotNull(entry);
        Assert.False(entry.VerifyOn);
        Assert.False(entry.SetAside);
        Assert.Null(entry.Problem);
        Sample.AssertSameContent(Sample.Description(3), entry.Description);
        Assert.Equal(new byte[] { 0x00, 0x12, 0x01, 0x03, 0xFF, 0x7F }, entry.Description.TableOfContents.Value!.RawBytes);
        Assert.Equal(new byte[] { 0x80, 0x00, 0x00, 0x00, 0x41, 0x42 }, entry.Description.OnDiscText.Value!.RawPacks);
    }

    // @spec REC-011
    [Fact]
    public async Task A_part_holds_its_kind_items_naming_status_applied_result_candidates_retry_due_and_pending_operation()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 3, files: 2), None);
        var candidates = new[]
        {
            new NamingCandidate("rel-1", "Björk", "Homogenic", 1997, 10),
            new NamingCandidate("rel-2", "Björk", "Homogenic (Japan)", null, 11),
        };
        var tracksNaming = new PartNaming(NamingStatus.ByPerson, Sample.Naming(), candidates, RetryDue: false);
        var filesNaming = new PartNaming(NamingStatus.AwaitingAnswer, null, Array.Empty<NamingCandidate>(), RetryDue: true);
        var pending = new PendingOperation(PendingOperationKind.Rename, Sample.Naming("Homogenic (Remaster)"), new[] { @"MP3\Unknown Artist\Disc 2026-03-14 09-26\02 Track 02.mp3" });

        await store.UpdateAsync(
            Sample.DiscB,
            e => e.WithPart(PartKind.AudioTracks, p => p with { Naming = tracksNaming, PendingOperation = pending })
                .WithPart(PartKind.AudioFiles, p => p with { Naming = filesNaming }),
            None);

        var entry = (await world.StartAppAsync()).Get(Sample.DiscB);
        Assert.NotNull(entry);
        var tracks = entry.Part(PartKind.AudioTracks);
        Assert.Equal(3, tracks.Items.Count);
        Assert.Equal(NamingStatus.ByPerson, tracks.Naming.Status);
        Sample.AssertSameContent(Sample.Naming(), tracks.Naming.AppliedResult);
        Assert.Equal(candidates, tracks.Naming.Candidates);
        Assert.False(tracks.Naming.RetryDue);
        Sample.AssertSameContent(pending, tracks.PendingOperation);
        var files = entry.Part(PartKind.AudioFiles);
        Assert.Equal(2, files.Items.Count);
        Assert.Equal(NamingStatus.AwaitingAnswer, files.Naming.Status);
        Assert.Null(files.Naming.AppliedResult);
        Assert.Empty(files.Naming.Candidates);
        Assert.True(files.Naming.RetryDue);
        Assert.Null(files.PendingOperation);
    }

    // @spec REC-035
    [Fact]
    public async Task A_disc_claimed_by_both_handlers_has_exactly_one_part_of_each_kind()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        var created = await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 2), None);
        await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioFiles, ItemState.Read, ItemState.Pending);

        Assert.Equal(2, created.Parts.Count);
        var entry = (await world.StartAppAsync()).Get(Sample.DiscB);
        Assert.NotNull(entry);
        Assert.Equal(2, entry.Parts.Count);
        Assert.Single(entry.Parts, p => p.Kind == PartKind.AudioTracks);
        Assert.Single(entry.Parts, p => p.Kind == PartKind.AudioFiles);
        Assert.All(entry.Part(PartKind.AudioTracks).Items, i => Assert.NotNull(i.TrackNumber));
        Assert.All(entry.Part(PartKind.AudioFiles).Items, i => Assert.NotNull(i.DiscPath));
    }

    // @spec REC-012
    [Fact]
    public async Task An_item_holds_its_state_checked_flagged_regions_library_paths_and_tags_not_writable()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 1), None);
        var regions = new[]
        {
            new FlaggedRegion(FlaggedRegionKind.Disagreement, 1500, 26, false),
            new FlaggedRegion(FlaggedRegionKind.Unchecked, 3000, 52, false),
            new FlaggedRegion(FlaggedRegionKind.Unreadable, 9000, 75, true),
        };
        var trackFiles = new[]
        {
            new LibraryFile(LibraryTree.Mp3, @"MP3\Björk\Homogenic\01 Hunter.mp3"),
            new LibraryFile(LibraryTree.Flac, @"FLAC\Björk\Homogenic\01 Hunter.flac"),
        };
        var copiedFile = new[] { new LibraryFile(LibraryTree.Other, @"Other\Unknown Artist\MIX_2009\01 Song.wma") };

        await store.UpdateAsync(
            Sample.DiscB,
            e => e.WithPart(PartKind.AudioTracks, p => p with
                {
                    Items = new[]
                    {
                        p.Items[0] with { State = ItemState.Placed, Checked = true, FlaggedRegions = regions, LibraryFiles = trackFiles },
                        p.Items[1],
                    },
                })
                .WithPart(PartKind.AudioFiles, p => p with
                {
                    Items = new[] { p.Items[0] with { State = ItemState.Placed, LibraryFiles = copiedFile, TagsNotWritable = true } },
                }),
            None);

        var entry = (await world.StartAppAsync()).Get(Sample.DiscB);
        Assert.NotNull(entry);
        var first = entry.Part(PartKind.AudioTracks).Items[0];
        Assert.Equal(1, first.TrackNumber);
        Assert.Equal(ItemState.Placed, first.State);
        Assert.True(first.Checked);
        Assert.Equal(regions, first.FlaggedRegions);
        Assert.Equal(trackFiles, first.LibraryFiles);
        Assert.False(first.TagsNotWritable);
        var second = entry.Part(PartKind.AudioTracks).Items[1];
        Assert.Equal(2, second.TrackNumber);
        Assert.Equal(ItemState.Pending, second.State);
        Assert.False(second.Checked);
        Assert.Empty(second.FlaggedRegions);
        Assert.Empty(second.LibraryFiles);
        var file = entry.Part(PartKind.AudioFiles).Items[0];
        Assert.Equal(@"Rock\01 Song.mp3", file.DiscPath);
        Assert.Equal(ItemState.Placed, file.State);
        Assert.Equal(copiedFile, file.LibraryFiles);
        Assert.True(file.TagsNotWritable);
    }

    // @spec RIP-164
    [Fact]
    public async Task A_disagreement_region_keeps_its_voted_reads_and_a_record_without_the_number_loads_it_as_0()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 1), None);
        var region = new FlaggedRegion(FlaggedRegionKind.Disagreement, 1500, 26, false, 10);
        await store.UpdateAsync(
            Sample.DiscB,
            e => e.WithPart(PartKind.AudioTracks, p => p with { Items = new[] { p.Items[0] with { FlaggedRegions = new[] { region } } } }),
            None);

        var saved = (await world.StartAppAsync()).Get(Sample.DiscB);
        Assert.NotNull(saved);
        Assert.Equal(region, Assert.Single(saved.Part(PartKind.AudioTracks).Items[0].FlaggedRegions));

        // As written by a version that did not count the reads.
        var rewritten = 0;
        foreach (var path in world.Fs.AllFiles)
        {
            var text = System.Text.Encoding.UTF8.GetString(world.Fs.ReadAllBytes(path));
            var older = System.Text.RegularExpressions.Regex.Replace(text, @",\s*""votedReads"":\s*10", "");
            if (older == text) continue;
            world.Fs.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(older));
            rewritten++;
        }

        Assert.True(rewritten > 0);
        var old = (await world.StartAppAsync()).Get(Sample.DiscB);
        Assert.NotNull(old);
        Assert.Equal(region with { VotedReads = 0 }, Assert.Single(old.Part(PartKind.AudioTracks).Items[0].FlaggedRegions));
    }

    // @spec REC-013
    [Fact]
    public async Task A_problem_on_a_disc_still_being_read_is_a_reason_on_the_entry_and_the_state_stays_reading()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.SetItemStatesAsync(Sample.DiscA, PartKind.AudioTracks, ItemState.Placed, ItemState.Reading, ItemState.Pending);
        var problem = new DiscProblem("The drive gave up on this disc", Sample.Inserted.AddMinutes(4), null);

        var updated = await store.UpdateAsync(Sample.DiscA, e => e with { Problem = problem }, None);

        Assert.Equal(DiscState.Reading, updated.State);
        Assert.Equal(problem, updated.Problem);
        var entry = (await world.StartAppAsync()).Get(Sample.DiscA);
        Assert.NotNull(entry);
        Assert.Equal(DiscState.Reading, entry.State);
        Assert.Equal(problem, entry.Problem);
    }

    // @spec REC-013
    [Fact]
    public async Task A_finished_disc_with_failed_items_is_finished_and_carries_its_problem()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var problem = new DiscProblem("1 track could not be saved", Sample.Inserted.AddMinutes(9), World.LocalData + @"\reports\r1.txt");

        var updated = await store.UpdateAsync(
            Sample.DiscA,
            e => e.WithItemStates(PartKind.AudioTracks, ItemState.Placed, ItemState.Failed, ItemState.Placed) with { Problem = problem },
            None);

        Assert.Equal(DiscState.Finished, updated.State);
        Assert.Equal(problem, updated.Problem);
        var entry = (await world.StartAppAsync()).Get(Sample.DiscA);
        Assert.NotNull(entry);
        Assert.Equal(DiscState.Finished, entry.State);
        Assert.Equal(problem, entry.Problem);
    }

    // @spec REC-013
    [Fact]
    public async Task Clearing_the_problem_leaves_the_state_as_the_items_give_it()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        await store.UpdateAsync(
            Sample.DiscA,
            e => e.WithItemStates(PartKind.AudioTracks, ItemState.Read, ItemState.Read, ItemState.Placed) with { Problem = new DiscProblem("x", Sample.Inserted, null) },
            None);

        var updated = await store.UpdateAsync(Sample.DiscA, e => e with { Problem = null }, None);

        Assert.Equal(DiscState.Read, updated.State);
        Assert.Null(updated.Problem);
        Assert.Null((await world.StartAppAsync()).Get(Sample.DiscA)!.Problem);
    }

    // @spec REC-014
    [Theory]
    [InlineData(ItemState.Pending)]
    [InlineData(ItemState.Reading)]
    [InlineData(ItemState.Read)]
    [InlineData(ItemState.Placed)]
    [InlineData(ItemState.Unreadable)]
    [InlineData(ItemState.Failed)]
    public async Task An_item_is_kept_in_each_of_the_six_item_states(ItemState state)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 2, files: 1), None);

        var updated = await store.UpdateAsync(
            Sample.DiscA,
            e => e.WithItemStates(PartKind.AudioTracks, ItemState.Pending, state).WithItemStates(PartKind.AudioFiles, state),
            None);

        Assert.Equal(state, updated.Part(PartKind.AudioTracks).Items[1].State);
        var entry = (await world.StartAppAsync()).Get(Sample.DiscA);
        Assert.NotNull(entry);
        Assert.Equal(ItemState.Pending, entry.Part(PartKind.AudioTracks).Items[0].State);
        Assert.Equal(state, entry.Part(PartKind.AudioTracks).Items[1].State);
        Assert.Equal(state, entry.Part(PartKind.AudioFiles).Items[0].State);
    }

    // @spec REC-015
    [Theory]
    [InlineData(NamingStatus.LookingUp)]
    [InlineData(NamingStatus.Confident)]
    [InlineData(NamingStatus.ByPerson)]
    [InlineData(NamingStatus.AwaitingAnswer)]
    [InlineData(NamingStatus.NeedsName)]
    [InlineData(NamingStatus.NotApplicable)]
    public async Task A_part_is_kept_in_each_of_the_six_naming_statuses(NamingStatus status)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: 1, files: 1), None);
        await store.SetNamingStatusAsync(Sample.DiscA, PartKind.AudioTracks, NamingStatus.Confident);

        var updated = await store.SetNamingStatusAsync(Sample.DiscA, PartKind.AudioFiles, status);

        Assert.Equal(status, updated.Part(PartKind.AudioFiles).Naming.Status);
        var entry = (await world.StartAppAsync()).Get(Sample.DiscA);
        Assert.NotNull(entry);
        Assert.Equal(status, entry.Part(PartKind.AudioFiles).Naming.Status);
        Assert.Equal(NamingStatus.Confident, entry.Part(PartKind.AudioTracks).Naming.Status);
    }

    // @spec REC-036
    [Fact]
    public async Task Each_part_of_a_new_entry_is_looking_up_until_naming_reports_another_status_for_that_part()
    {
        var world = new World();
        var store = await world.StartAppAsync();

        var created = await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 2, files: 2), None);

        Assert.All(created.Parts, p => Assert.Equal(NamingStatus.LookingUp, p.Naming.Status));

        // Reading goes on; nothing about naming has been reported yet.
        var afterReading = await store.SetItemStatesAsync(Sample.DiscB, PartKind.AudioTracks, ItemState.Read, ItemState.Reading);
        Assert.All(afterReading.Parts, p => Assert.Equal(NamingStatus.LookingUp, p.Naming.Status));
        Assert.All((await world.StartAppAsync()).Get(Sample.DiscB)!.Parts, p => Assert.Equal(NamingStatus.LookingUp, p.Naming.Status));

        // Naming reports for the audio tracks only.
        var afterNaming = await store.SetNamingStatusAsync(Sample.DiscB, PartKind.AudioTracks, NamingStatus.NeedsName);
        Assert.Equal(NamingStatus.NeedsName, afterNaming.Part(PartKind.AudioTracks).Naming.Status);
        Assert.Equal(NamingStatus.LookingUp, afterNaming.Part(PartKind.AudioFiles).Naming.Status);
    }

    public static TheoryData<ItemState[], ItemState[]> ItemsThatMakeADiscRead => new()
    {
        { new[] { ItemState.Read, ItemState.Read, ItemState.Read }, Array.Empty<ItemState>() },
        { new[] { ItemState.Placed, ItemState.Read, ItemState.Placed }, Array.Empty<ItemState>() },
        { new[] { ItemState.Unreadable, ItemState.Failed, ItemState.Read }, Array.Empty<ItemState>() },
        { new[] { ItemState.Placed, ItemState.Placed, ItemState.Placed }, new[] { ItemState.Read, ItemState.Unreadable } },
        { new[] { ItemState.Read, ItemState.Placed, ItemState.Failed }, new[] { ItemState.Placed, ItemState.Placed } },
    };

    // @spec REC-016
    [Theory]
    [MemberData(nameof(ItemsThatMakeADiscRead))]
    public async Task A_disc_is_read_when_no_item_is_pending_or_reading_and_at_least_one_is_read(ItemState[] tracks, ItemState[] files)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: tracks.Length, files: files.Length), None);

        var updated = await store.UpdateAsync(Sample.DiscA, e => WithStates(e, tracks, files), None);

        Assert.Equal(DiscState.Read, updated.State);
        Assert.Equal(DiscState.Read, store.Get(Sample.DiscA)!.State);
        Assert.Equal(DiscState.Read, (await world.StartAppAsync()).Get(Sample.DiscA)!.State);
    }

    public static TheoryData<ItemState[], ItemState[]> ItemsThatKeepADiscReading => new()
    {
        { new[] { ItemState.Read, ItemState.Read, ItemState.Pending }, Array.Empty<ItemState>() },
        { new[] { ItemState.Read, ItemState.Reading, ItemState.Placed }, Array.Empty<ItemState>() },
        { new[] { ItemState.Placed, ItemState.Unreadable, ItemState.Reading }, Array.Empty<ItemState>() },

        // One part is wholly read while the other part's items are still to come.
        { new[] { ItemState.Read, ItemState.Read, ItemState.Read }, new[] { ItemState.Pending, ItemState.Pending } },
        { new[] { ItemState.Placed, ItemState.Placed, ItemState.Placed }, new[] { ItemState.Placed, ItemState.Reading } },
    };

    // @spec REC-016, REC-017
    [Theory]
    [MemberData(nameof(ItemsThatKeepADiscReading))]
    public async Task A_disc_with_any_item_pending_or_reading_is_neither_read_nor_finished(ItemState[] tracks, ItemState[] files)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: tracks.Length, files: files.Length), None);

        var updated = await store.UpdateAsync(Sample.DiscA, e => WithStates(e, tracks, files), None);

        Assert.Equal(DiscState.Reading, updated.State);
        Assert.Equal(DiscState.Reading, (await world.StartAppAsync()).Get(Sample.DiscA)!.State);
    }

    public static TheoryData<ItemState[], ItemState[]> ItemsThatMakeADiscFinished => new()
    {
        { new[] { ItemState.Placed, ItemState.Placed, ItemState.Placed }, Array.Empty<ItemState>() },
        { new[] { ItemState.Placed, ItemState.Unreadable, ItemState.Failed }, Array.Empty<ItemState>() },
        { new[] { ItemState.Unreadable, ItemState.Unreadable, ItemState.Unreadable }, Array.Empty<ItemState>() },
        { new[] { ItemState.Failed, ItemState.Failed, ItemState.Failed }, Array.Empty<ItemState>() },
        { new[] { ItemState.Placed, ItemState.Placed, ItemState.Failed }, new[] { ItemState.Unreadable, ItemState.Placed } },
    };

    // @spec REC-017
    [Theory]
    [MemberData(nameof(ItemsThatMakeADiscFinished))]
    public async Task A_disc_is_finished_when_every_item_is_placed_unreadable_or_failed(ItemState[] tracks, ItemState[] files)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA, tracks: tracks.Length, files: files.Length), None);

        var updated = await store.UpdateAsync(Sample.DiscA, e => WithStates(e, tracks, files), None);

        Assert.Equal(DiscState.Finished, updated.State);
        Assert.Equal(DiscState.Finished, store.Get(Sample.DiscA)!.State);
        Assert.Equal(DiscState.Finished, (await world.StartAppAsync()).Get(Sample.DiscA)!.State);
    }

    // @spec REC-056
    [Theory]
    [InlineData(ItemState.Placed)]
    [InlineData(ItemState.Read)]
    public async Task A_disc_with_a_stage_of_reading_under_way_is_still_reading(ItemState state)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var tracks = new[] { state, ItemState.Placed, ItemState.Placed };

        var under = await store.UpdateAsync(
            Sample.DiscA, e => WithStates(e, tracks, Array.Empty<ItemState>()) with { Stage = ReadStage.Rounds }, None);

        Assert.Equal(DiscState.Reading, under.State);
        Assert.Equal(DiscState.Reading, (await world.StartAppAsync()).Get(Sample.DiscA)!.State);
    }

    // @spec REC-016, REC-017
    [Fact]
    public async Task The_state_follows_the_items_whatever_state_the_change_itself_put_on_the_entry()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);

        var read = await store.UpdateAsync(
            Sample.DiscA,
            e => e.WithItemStates(PartKind.AudioTracks, ItemState.Read, ItemState.Placed, ItemState.Read) with { State = DiscState.Finished },
            None);
        Assert.Equal(DiscState.Read, read.State);

        var finished = await store.UpdateAsync(
            Sample.DiscA,
            e => e.WithItemStates(PartKind.AudioTracks, ItemState.Placed, ItemState.Placed, ItemState.Unreadable) with { State = DiscState.Reading },
            None);
        Assert.Equal(DiscState.Finished, finished.State);
        Assert.Equal(DiscState.Finished, (await world.StartAppAsync()).Get(Sample.DiscA)!.State);
    }

    // @spec REC-019
    [Theory]
    [InlineData(PendingOperationKind.Rename)]
    [InlineData(PendingOperationKind.Retag)]
    public async Task A_pending_operation_holds_its_kind_the_result_being_applied_and_the_paths_still_to_do(PendingOperationKind kind)
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscA), None);
        var remaining = new[]
        {
            @"MP3\Unknown Artist\Disc 2026-03-14 09-26\02 Track 02.mp3",
            @"FLAC\Unknown Artist\Disc 2026-03-14 09-26\02 Track 02.flac",
            @"FLAC\Unknown Artist\Disc 2026-03-14 09-26\03 Track 03.flac",
        };
        var pending = new PendingOperation(kind, Sample.Naming(), remaining);

        await store.UpdateAsync(Sample.DiscA, e => e.WithPart(PartKind.AudioTracks, p => p with { PendingOperation = pending }), None);

        // A new start has nothing but the record to go on.
        var restarted = await world.StartAppAsync();
        var found = restarted.Get(Sample.DiscA)!.Part(PartKind.AudioTracks).PendingOperation;
        Assert.NotNull(found);
        Assert.Equal(kind, found.Kind);
        Assert.Equal(remaining, found.RemainingLibraryPaths);
        Sample.AssertSameContent(Sample.Naming(), found.Result);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 }, found.Result.FrontCover);

        // As paths are dealt with the list shrinks, and the operation goes when it is done.
        await restarted.UpdateAsync(Sample.DiscA, e => e.WithPart(PartKind.AudioTracks, p => p with { PendingOperation = pending with { RemainingLibraryPaths = remaining.Skip(2).ToList() } }), None);
        Assert.Equal(remaining.Skip(2), (await world.StartAppAsync()).Get(Sample.DiscA)!.Part(PartKind.AudioTracks).PendingOperation!.RemainingLibraryPaths);
        await restarted.UpdateAsync(Sample.DiscA, e => e.WithPart(PartKind.AudioTracks, p => p with { PendingOperation = null }), None);
        Assert.Null((await world.StartAppAsync()).Get(Sample.DiscA)!.Part(PartKind.AudioTracks).PendingOperation);
    }

    // @spec REC-029
    [Fact]
    public async Task Problem_entries_for_discs_with_no_record_are_kept_with_time_reason_report_path_and_identity_if_known()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        var noIdentity = new ProblemEntry(Sample.Inserted, "This disc could not be identified", World.LocalData + @"\reports\a.txt", null);
        var noHandler = new ProblemEntry(Sample.Inserted.AddHours(1), "This disc has nothing the app can copy", World.LocalData + @"\reports\b.txt", Sample.DiscC);
        var newer = new ProblemEntry(Sample.Inserted.AddHours(2), "This disc was handled by a newer version of the app", null, Sample.DiscD);

        await store.AddProblemEntryAsync(noIdentity, None);
        await store.AddProblemEntryAsync(noHandler, None);
        await store.AddProblemEntryAsync(newer, None);

        Assert.Equal(new[] { noIdentity, noHandler, newer }.OrderBy(e => e.Time), store.GetProblemEntries().OrderBy(e => e.Time));
        var restarted = await world.StartAppAsync();
        Assert.Equal(new[] { noIdentity, noHandler, newer }.OrderBy(e => e.Time), restarted.GetProblemEntries().OrderBy(e => e.Time));
        Assert.Null(restarted.Get(Sample.DiscC));
        Assert.Null(restarted.Get(Sample.DiscD));
        Assert.True(world.Fs.FileExists(World.LocalData + @"\problems.json"));
        Assert.All(world.Fs.AllFiles, p => Assert.StartsWith(World.LocalData + @"\", p, StringComparison.OrdinalIgnoreCase));
    }

    // @spec REC-029
    [Fact]
    public async Task A_removed_problem_entry_stays_removed_after_a_restart()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        var first = new ProblemEntry(Sample.Inserted, "This disc could not be identified", null, null);
        var second = new ProblemEntry(Sample.Inserted.AddHours(1), "This disc has nothing the app can copy", World.LocalData + @"\reports\b.txt", Sample.DiscC);
        await store.AddProblemEntryAsync(first, None);
        await store.AddProblemEntryAsync(second, None);

        await store.RemoveProblemEntryAsync(new ProblemEntry(Sample.Inserted, "This disc could not be identified", null, null), None);

        Assert.Equal(new[] { second }, store.GetProblemEntries());
        Assert.Equal(new[] { second }, (await world.StartAppAsync()).GetProblemEntries());
    }

    // @spec REC-029
    [Fact]
    public async Task The_problem_entries_file_is_written_to_a_temporary_file_flushed_and_renamed()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.AddProblemEntryAsync(new ProblemEntry(Sample.Inserted, "This disc could not be identified", null, null), None);
        var opsBefore = world.Fs.Ops.Count;

        await store.AddProblemEntryAsync(new ProblemEntry(Sample.Inserted.AddHours(1), "This disc has nothing the app can copy", null, Sample.DiscC), None);

        var ops = world.Fs.Ops.Skip(opsBefore).ToList();
        var rename = Assert.Single(ops, o => o.Kind == FsOpKind.MoveFile);
        Assert.True(rename.Replace);
        Assert.StartsWith(World.LocalData + @"\", rename.Destination!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Path.GetDirectoryName(rename.Destination), Path.GetDirectoryName(rename.Path), ignoreCase: true);
        Assert.NotEqual(rename.Destination!, rename.Path, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(ops, o => o.Kind is FsOpKind.OpenWrite or FsOpKind.Write or FsOpKind.SetLength && string.Equals(o.Path, rename.Destination, StringComparison.OrdinalIgnoreCase));
        var lastWrite = ops.FindLastIndex(o => o.Kind is FsOpKind.Write or FsOpKind.SetLength);
        var flush = ops.FindLastIndex(o => o.Kind == FsOpKind.FlushToDevice);
        Assert.True(lastWrite >= 0, "Nothing was written.");
        Assert.Equal(rename.Path, ops[lastWrite].Path, ignoreCase: true);
        Assert.True(flush > lastWrite, "The temporary file was not flushed to the device after its last write.");
        Assert.Equal(rename.Path, ops[flush].Path, ignoreCase: true);
        Assert.True(ops.IndexOf(rename) > flush, "The rename came before the flush.");
    }

    // @spec REC-029
    [Theory]
    [InlineData(false)] // the app stops
    [InlineData(true)] // the computer stops
    public async Task A_stop_while_writing_problem_entries_leaves_the_previous_or_the_new_list_in_full(bool powerLoss)
    {
        var first = new ProblemEntry(Sample.Inserted, "This disc could not be identified", World.LocalData + @"\reports\a.txt", null);
        var second = new ProblemEntry(Sample.Inserted.AddHours(1), "This disc has nothing the app can copy", null, Sample.DiscC);

        async Task<(World World, IDiscRecordStore Store)> ArrangeAsync()
        {
            var world = new World();
            var store = await world.StartAppAsync();
            await store.AddProblemEntryAsync(first, None);
            return (world, store);
        }

        var clean = await ArrangeAsync();
        var opsBefore = clean.World.Fs.Ops.Count;
        await clean.Store.AddProblemEntryAsync(second, None);
        var changes = clean.World.Fs.Ops.Count - opsBefore;
        Assert.True(changes > 0, "Adding a problem entry changed nothing on disk.");

        for (var stopAt = 1; stopAt <= changes; stopAt++)
        {
            var (world, store) = await ArrangeAsync();
            world.Fs.StopAtChange(stopAt);

            await StorageTests.StoppedMidwayAsync(() => store.AddProblemEntryAsync(second, None));
            Assert.True(world.Fs.Stopped, $"The write did not reach change {stopAt}.");

            world.Fs.Restart(powerLoss);
            var found = (await world.StartAppAsync()).GetProblemEntries().OrderBy(e => e.Time).ToList();
            Assert.True(
                found.SequenceEqual(new[] { first }) || found.SequenceEqual(new[] { first, second }),
                $"After a stop at change {stopAt} of {changes} the problem entries are neither the previous nor the new list ({found.Count} found).");
        }
    }

    private static DiscRecordEntry WithStates(DiscRecordEntry entry, ItemState[] tracks, ItemState[] files)
    {
        if (tracks.Length > 0)
        {
            entry = entry.WithItemStates(PartKind.AudioTracks, tracks);
        }

        if (files.Length > 0)
        {
            entry = entry.WithItemStates(PartKind.AudioFiles, files);
        }

        return entry;
    }

    // @spec REC-041
    [Fact]
    public async Task A_files_given_track_number_and_title_survive_a_restart_and_later_updates()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 0, files: 2), None);
        await store.UpdateAsync(
            Sample.DiscB,
            e => e.WithPart(PartKind.AudioFiles, p => p with
            {
                Items = new[]
                {
                    p.Items[0] with { Given = new GivenName(7, "Jóga: \"live\"") },
                    p.Items[1] with { Given = new GivenName(null, "Untitled") },
                },
            }),
            None);

        var restarted = await world.StartAppAsync();
        await restarted.SetItemStatesAsync(Sample.DiscB, PartKind.AudioFiles, ItemState.Read, ItemState.Pending);

        var items = (await world.StartAppAsync()).Get(Sample.DiscB)!.Part(PartKind.AudioFiles).Items;
        Assert.Equal(new GivenName(7, "Jóga: \"live\""), items[0].Given);
        Assert.Equal(new GivenName(null, "Untitled"), items[1].Given);
    }

    // @spec REC-042
    [Fact]
    public async Task Whether_a_file_lacked_names_survives_a_restart_and_later_updates()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 0, files: 3), None);
        await store.UpdateAsync(
            Sample.DiscB,
            e => e.WithPart(PartKind.AudioFiles, p => p with
            {
                Items = new[]
                {
                    p.Items[0] with { LackedNames = true },
                    p.Items[1] with { LackedNames = false },
                    p.Items[2],
                },
            }),
            None);

        var restarted = await world.StartAppAsync();
        await restarted.SetItemStatesAsync(Sample.DiscB, PartKind.AudioFiles, ItemState.Read, ItemState.Read, ItemState.Pending);

        var items = (await world.StartAppAsync()).Get(Sample.DiscB)!.Part(PartKind.AudioFiles).Items;
        Assert.Equal(new bool?[] { true, false, null }, items.Select(i => i.LackedNames));
    }

    // @spec REC-042
    [Fact]
    public async Task A_record_written_without_the_lacked_names_mark_loads_with_none()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 0, files: 2), None);
        var path = world.RecordFileOf(Sample.DiscB);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        foreach (var item in root["entry"]!["parts"]![0]!["items"]!.AsArray())
        {
            Assert.True(item!.AsObject().Remove("lackedNames"));
        }

        world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));

        var entry = (await world.StartAppAsync()).Get(Sample.DiscB);

        Assert.NotNull(entry);
        Assert.All(entry.Part(PartKind.AudioFiles).Items, i => Assert.Null(i.LackedNames));
    }

    // @spec REC-041
    [Fact]
    public async Task A_record_written_without_given_names_loads_with_none()
    {
        var world = new World();
        var store = await world.StartAppAsync();
        await store.CreateAsync(Sample.NewDisc(Sample.DiscB, tracks: 0, files: 2), None);
        var path = world.RecordFileOf(Sample.DiscB);
        var root = JsonNode.Parse(world.Fs.ReadAllBytes(path))!;
        foreach (var item in root["entry"]!["parts"]![0]!["items"]!.AsArray())
        {
            item!.AsObject().Remove("given");
        }

        world.Fs.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(root));

        var entry = (await world.StartAppAsync()).Get(Sample.DiscB);

        Assert.NotNull(entry);
        Assert.All(entry.Part(PartKind.AudioFiles).Items, i => Assert.Null(i.Given));
    }
}
