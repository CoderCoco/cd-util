using CdUtil.Core.Contracts;
using static CdUtil.Tests.FileDiscCopy.CopyWorld;

namespace CdUtil.Tests.FileDiscCopy;

/// <summary>What is copied, where the working file goes, how the copy is proved, and pausing.</summary>
public sealed class CopyingTests
{
    // @spec COPY-001
    [Fact]
    public async Task Copies_every_audio_file_in_path_order_and_reads_nothing_else()
    {
        var w = new CopyWorld();
        w.AddFolder("B");
        w.AddAudio(@"B\y.ogg");
        w.AddOther("cover.jpg");
        w.AddAudio("02 Song.flac");
        w.AddStub("Track01.cda");
        w.AddFolder("A");
        w.AddAudio(@"A\x.m4a");
        w.AddOther(@"A\notes.txt");
        w.AddOther("list.m3u");
        w.AddAudio("01 Intro.mp3");
        w.SeedRecord();

        await w.ReadAsync();

        Assert.Equal(new[] { "01 Intro.mp3", "02 Song.flac", @"A\x.m4a", @"B\y.ogg" }, w.Drive.PathsRead());
    }

    // @spec COPY-001
    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    [InlineData("wav")]
    [InlineData("m4a")]
    [InlineData("aac")]
    [InlineData("ogg")]
    [InlineData("opus")]
    [InlineData("wma")]
    [InlineData("aiff")]
    [InlineData("aif")]
    [InlineData("ape")]
    [InlineData("wv")]
    [InlineData("MP3")]
    public async Task Copies_a_file_with_each_audio_extension(string extension)
    {
        var w = new CopyWorld();
        var path = "song." + extension;
        w.AddAudio(path);
        w.SeedRecord();

        await w.ReadAsync();

        Assert.True(w.WorkingFolderHoldsCopyOf(path));
    }

    // @spec COPY-002
    [Fact]
    public async Task Hands_the_library_every_file_with_its_bytes_unchanged()
    {
        var w = new CopyWorld();
        w.AddAudio("full.mp3", Big, FullyTagged());
        w.AddAudio("no-year.flac", Small, Tagged("T", "Al", "Ar"));
        w.AddAudio("untagged.wma");
        w.SeedRecord();

        await w.ReadAndSettleAsync();

        foreach (var path in w.AudioPaths)
        {
            var call = Assert.Single(w.Library.CallsFor(path));
            Assert.Equal(w.Source(path), call.LocalContent);
        }
    }

    // @spec COPY-010
    [Fact]
    public async Task Copies_each_file_into_the_discs_working_folder_before_placing_it()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.SeedRecord();

        await w.ReadAsync();

        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
        Assert.Empty(w.Library.Calls);

        await w.SettleAsync();

        var call = Assert.Single(w.Library.Calls);
        Assert.StartsWith(w.DiscFolder + @"\", call.Request.LocalFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(w.Source("a.mp3"), call.LocalContent);
    }

    // @spec COPY-011
    [Fact]
    public async Task Checkpoints_the_byte_position_at_least_every_5_seconds()
    {
        const int size = 16 * 1024 * 1024;
        var w = new CopyWorld();
        w.AddAudio("long.flac", size);
        w.SeedRecord();
        CopyWorld? crashed = null;
        long mustHaveReached = 0;
        w.Drive.BeforeRead = (_, offset, _) =>
        {
            if (crashed == null && offset >= size * 3 / 4)
            {
                var cutOff = w.Clock.Now - TimeSpan.FromSeconds(6);
                mustHaveReached = w.Drive.Reads.Where(r => r.ReturnedAt <= cutOff).Max(r => r.End);
                crashed = w.Fork();
            }

            w.Clock.Advance(TimeSpan.FromSeconds(1));
        };

        await w.ReadAsync();
        Assert.NotNull(crashed);
        await crashed!.ReadAsync();

        var resumedAt = crashed.Drive.ReadsOf("long.flac")[0].Offset;
        Assert.True(mustHaveReached > 0);
        Assert.True(resumedAt >= mustHaveReached, $"resumed at {resumedAt}, expected at least {mustHaveReached}");
        Assert.True(crashed.WorkingFolderHoldsCopyOf("long.flac"));
    }

    // @spec COPY-012
    [Fact]
    public async Task Reads_the_working_file_back_to_compare_its_hash()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Big);
        w.SeedRecord();

        await w.ReadAsync();

        Assert.Contains(
            w.Fs.OpenReads,
            read => read.Path.StartsWith(w.DiscFolder + @"\", StringComparison.OrdinalIgnoreCase)
                && read.OnDisk.AsSpan().SequenceEqual(w.Source("a.mp3"))
                && read.ReadToEnd);
    }

    // @spec COPY-012, COPY-013
    [Fact]
    public async Task Copies_a_file_again_when_the_working_file_reads_back_differently()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.CorruptReadBack("a.mp3", copies: 1);
        w.SeedRecord();

        await w.ReadAndSettleAsync();

        Assert.Equal(2, w.Drive.CopiesStarted("a.mp3"));
        var call = Assert.Single(w.Library.Calls);
        Assert.Equal(w.Source("a.mp3"), call.LocalContent);
        Assert.Equal(ItemState.Placed, w.State("a.mp3"));
    }

    // @spec COPY-014, COPY-017
    [Fact]
    public async Task Marks_a_file_unreadable_after_its_hash_has_differed_3_times()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.CorruptReadBack("a.mp3", copies: 100);
        w.SeedRecord();

        await w.ReadAsync();

        Assert.Equal(3, w.Drive.CopiesStarted("a.mp3"));
        Assert.Equal(ItemState.Unreadable, w.State("a.mp3"));
        Assert.False(w.WorkingFolderHoldsAnyPartOf("a.mp3"));
        await w.SettleAsync();
        Assert.Empty(w.Library.CallsFor("a.mp3"));
        Assert.Single(w.Library.CallsFor("b.mp3"));
    }

    // @spec COPY-022
    [Fact]
    public async Task Reads_nothing_while_the_working_files_limits_hold_reading_back()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.SeedRecord();
        w.Work.PauseReading();

        var reading = w.StartRead();
        await LetRunAsync();

        Assert.Empty(w.Drive.Reads);
        Assert.False(reading.IsCompleted);

        w.Work.ResumeReading();
        var result = await reading.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(PartReadEnd.PartRead, result.End);
        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
    }

    // @spec COPY-022
    [Fact]
    public async Task Pauses_before_the_next_file_when_the_limit_is_reached_during_a_copy()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.AddAudio("b.mp3");
        w.SeedRecord();
        w.Drive.BeforeRead = (path, _, _) =>
        {
            if (path == "a.mp3" && w.Drive.ReadsOf("a.mp3").Count == 0)
            {
                w.Work.PauseReading();
            }
        };

        var reading = w.StartRead();
        await LetRunAsync();

        Assert.Empty(w.Drive.ReadsOf("b.mp3"));
        Assert.False(reading.IsCompleted);

        w.Work.ResumeReading();
        await reading.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(w.WorkingFolderHoldsCopyOf("b.mp3"));
    }

    // @spec COPY-060
    [Fact]
    public async Task Pauses_between_read_requests_without_waiting_for_the_end_of_the_file()
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3", Big);
        w.SeedRecord();
        w.Drive.BeforeRead = (_, _, _) =>
        {
            if (w.Drive.Reads.Count == 0)
            {
                w.Work.PauseReading();
            }
        };

        var reading = w.StartRead();
        await LetRunAsync();

        Assert.Single(w.Drive.Reads);
        Assert.False(reading.IsCompleted);

        w.Work.ResumeReading();
        await reading.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(w.WorkingFolderHoldsCopyOf("a.mp3"));
    }

    // @spec COPY-022
    [Theory]
    [InlineData(LibraryErrorKind.SaveGone)]
    [InlineData(LibraryErrorKind.SaveFull)]
    public async Task Marks_a_held_working_file_so_that_it_is_left_out_of_the_backlog(LibraryErrorKind kind)
    {
        var w = new CopyWorld();
        w.AddAudio("a.mp3");
        w.SeedRecord();
        w.Library.Respond = (_, attempt) => attempt == 1 ? Fakes.FakeLibrary.Error(kind) : null;

        await w.ReadAndSettleAsync();

        Assert.Equal((w.Ref("a.mp3"), true), w.Work.HeldChanges[^1]);
    }
}
