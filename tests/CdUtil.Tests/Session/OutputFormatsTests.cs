using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

/// <summary>Which of MP3 and FLAC are made from audio CDs.</summary>
public class OutputFormatsTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly TestDisc Disc = TestDisc.AudioCd("disc-A");

    private static SessionHarness With(OutputFormats formats)
    {
        var h = new SessionHarness();
        h.Settings.Current = h.Settings.Current! with { OutputFormats = formats };
        return h;
    }

    /// <summary>A finished MP3-only disc with one flagged track, back in the drive, with this setting.</summary>
    private static SessionHarness Reinserted(OutputFormats setting)
    {
        var h = With(setting);
        h.Records.Put((Disc.Record() with { OutputFormats = OutputFormats.Mp3 })
            .AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident()).Flagged(PartKind.AudioTracks, 1));
        h.Start();
        h.Insert(Disc);
        return h;
    }

    // @spec SES-142
    [Fact]
    public void Both_formats_are_chosen_by_default()
    {
        var h = new SessionHarness().FirstRun().Start();

        Assert.Equal(OutputFormats.Both, h.View.OutputFormats);
    }

    // @spec SES-142
    [Theory]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    public void The_chosen_formats_are_remembered_between_runs(OutputFormats chosen)
    {
        var h = SessionHarness.Started();

        h.Act(() => h.Session.SetOutputFormatsAsync(chosen, None));
        h.Restart();

        Assert.Equal(chosen, h.Settings.Current!.OutputFormats);
        Assert.Equal(chosen, h.View.OutputFormats);
    }

    // @spec SES-148
    [Fact]
    public void A_format_change_rechecks_a_disc_held_for_lack_of_space_and_starts_it_when_it_fits()
    {
        var h = With(OutputFormats.Both).Start();
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);
        h.Insert(Disc);
        Assert.Empty(h.Records.Created);
        h.Library.Room = new RoomCheck(true, 90_000_000, 100_000_000);

        h.Act(() => h.Session.SetOutputFormatsAsync(OutputFormats.Mp3, None));

        Assert.Equal(OutputFormats.Mp3, h.Library.RoomFormats.Last());
        Assert.Equal(OutputFormats.Mp3, h.Records.Created.Single().OutputFormats);
    }

    // @spec SES-143
    [Fact]
    public void A_change_that_would_choose_neither_format_is_refused()
    {
        var h = With(OutputFormats.Flac).Start();

        h.ActExpectingRefusal(() => h.Session.SetOutputFormatsAsync(default, None));

        Assert.Equal(OutputFormats.Flac, h.View.OutputFormats);
        Assert.Equal(OutputFormats.Flac, h.Settings.Current!.OutputFormats);
        Assert.Empty(h.Settings.Saved);
    }

    // @spec SES-144
    [Theory]
    [InlineData(OutputFormats.Mp3)]
    [InlineData(OutputFormats.Flac)]
    [InlineData(OutputFormats.Both)]
    public void A_started_disc_takes_the_formats_in_effect(OutputFormats chosen)
    {
        var h = With(chosen).Start();

        h.Insert(Disc);

        Assert.Equal(chosen, h.Records.Created.Single().OutputFormats);
    }

    // @spec SES-145
    [Fact]
    public void A_change_applies_to_discs_started_afterwards_and_not_to_a_disc_already_started()
    {
        var second = TestDisc.AudioCd("disc-B");
        var h = SessionHarness.Reading(Disc);

        h.Act(() => h.Session.SetOutputFormatsAsync(OutputFormats.Mp3, None));
        Assert.Equal(OutputFormats.Both, h.Records.Get(Disc.Id)!.OutputFormats);

        h.Named(Disc);
        h.ReadToEnd(Disc);
        h.TakeOut();
        h.Insert(second);

        Assert.Equal(OutputFormats.Both, h.Records.Get(Disc.Id)!.OutputFormats);
        Assert.Equal(OutputFormats.Mp3, h.Records.Get(second.Id)!.OutputFormats);
    }

    // @spec SES-146, SES-147
    [Fact]
    public void Rip_again_takes_the_formats_in_effect_at_that_moment()
    {
        var h = Reinserted(OutputFormats.Mp3);
        h.Act(() => h.Session.SetOutputFormatsAsync(OutputFormats.Flac, None));
        Assert.Equal(OutputFormats.Mp3, h.Records.Get(Disc.Id)!.OutputFormats);

        h.Act(() => h.Session.RipAgainAsync(None));

        Assert.Equal(OutputFormats.Flac, h.Records.Get(Disc.Id)!.OutputFormats);
        Assert.Equal(OutputFormats.Flac, h.Library.RoomFormats.Last());
        Assert.Single(h.Handlers.ProcessCalls);
    }

    // @spec SES-146
    [Fact]
    public void Rip_again_refused_for_lack_of_room_leaves_the_discs_formats()
    {
        var h = Reinserted(OutputFormats.Both);
        h.Library.Room = new RoomCheck(false, 700_000_000, 100_000_000);

        h.ActExpectingRefusal(() => h.Session.RipAgainAsync(None));

        Assert.Equal(OutputFormats.Mp3, h.Records.Get(Disc.Id)!.OutputFormats);
    }

    // @spec SES-145, SES-147
    [Fact]
    public void Try_those_again_keeps_the_discs_own_formats()
    {
        var h = Reinserted(OutputFormats.Flac);

        h.Act(() => h.Session.TryThoseAgainAsync(None));

        Assert.Equal(OutputFormats.Mp3, h.Records.Get(Disc.Id)!.OutputFormats);
        Assert.Equal(OutputFormats.Mp3, h.Library.RoomFormats.Last());
    }

    // @spec SES-147
    [Fact]
    public void Room_for_a_disc_not_yet_started_is_asked_for_the_settings_formats()
    {
        var h = With(OutputFormats.Mp3).Start();

        h.Insert(Disc);

        Assert.All(h.Library.RoomFormats, f => Assert.Equal(OutputFormats.Mp3, f));
        Assert.NotEmpty(h.Library.RoomFormats);
    }

    // @spec SES-147
    [Fact]
    public void Room_for_a_resumed_set_aside_disc_is_asked_for_its_own_formats()
    {
        var h = With(OutputFormats.Flac);
        h.Records.Put(Disc.Record() with { SetAside = true, OutputFormats = OutputFormats.Mp3 });
        h.Start();

        h.Insert(Disc);

        Assert.Equal(OutputFormats.Mp3, h.Library.RoomFormats.Single());
    }

    // @spec SES-147
    [Fact]
    public void Discs_remaining_is_asked_for_the_settings_formats_and_again_when_they_change()
    {
        var h = With(OutputFormats.Flac).Start();
        Assert.Equal(OutputFormats.Flac, h.Library.SpaceFormats.Last());

        h.Act(() => h.Session.SetOutputFormatsAsync(OutputFormats.Mp3, None));

        Assert.Equal(OutputFormats.Mp3, h.Library.SpaceFormats.Last());
    }
}
