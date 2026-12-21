using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Session;

public class RunningTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    // @spec SES-120
    [Fact]
    public void A_second_instance_signals_the_first_and_does_no_work()
    {
        var h = new SessionHarness();
        h.SingleInstance.IsOnlyInstance = false;
        h.PlaceInDrive(TestDisc.AudioCd("disc-A"));

        h.Start();

        Assert.Equal(1, h.SingleInstance.Signals);
        Assert.Empty(h.Handlers.MediaArrivedCalls);
        Assert.Equal(0, h.Library.StartCalls);
        Assert.Equal(0, h.Rip.QueueUnplacedCalls);
    }

    // @spec SES-120
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Starting_answers_whether_this_instance_is_to_carry_on(bool onlyInstance)
    {
        var h = new SessionHarness();
        h.SingleInstance.IsOnlyInstance = onlyInstance;

        var carryOn = h.Act(() => h.Session.StartAsync(h.Events, None));

        Assert.Equal(onlyInstance, carryOn);
    }

    // @spec SES-120
    [Fact]
    public void The_running_instance_brings_its_window_forward_when_signalled()
    {
        var h = SessionHarness.Started();

        h.Raise(() => h.SingleInstance.RaiseSecondInstanceStarted());

        Assert.Equal(1, h.Events.BroughtToFront);
    }

    // @spec SES-121
    [Fact]
    public void Keeps_the_computer_awake_from_the_start_of_a_disc_until_it_is_finished()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Started();
        Assert.False(h.Sleep.KeepingAwake);

        h.Insert(disc);
        Assert.True(h.Sleep.KeepingAwake);

        h.Named(disc);
        h.ReadToEnd(disc);
        h.TakeOut();
        Assert.True(h.Sleep.KeepingAwake);

        h.CompleteDisc(disc);
        Assert.False(h.Sleep.KeepingAwake);
    }

    // @spec SES-121
    [Fact]
    public void Lets_the_computer_sleep_when_the_only_unfinished_disc_cannot_progress()
    {
        var disc = TestDisc.AudioCd("disc-A");
        var h = SessionHarness.Reading(disc);
        Assert.True(h.Sleep.KeepingAwake);

        h.TakeOut();

        Assert.False(h.Sleep.KeepingAwake);
    }

    // @spec SES-122
    [Fact]
    public void Closes_at_once_without_asking_even_while_reading()
    {
        var h = SessionHarness.Reading(TestDisc.AudioCd("disc-A"));

        var closing = h.Act(() => h.Session.CloseAsync(None));

        Assert.True(closing.IsCompletedSuccessfully);
        Assert.Empty(h.Events.OpenedQuestions);
    }

    // @spec SES-123
    [Fact]
    public void Closing_with_unfinished_work_says_how_much_will_continue_next_time()
    {
        var h = SessionHarness.Reading(TestDisc.AudioCd("disc-A"));

        h.Act(() => h.Session.CloseAsync(None));

        var notification = Assert.Single(h.Events.Notifications);
        Assert.Equal(NotificationKind.UnfinishedAtClose, notification.Kind);
        Assert.Contains(notification.Text, char.IsDigit);
    }

    // @spec SES-123
    [Fact]
    public void Closing_with_nothing_unfinished_shows_no_notification()
    {
        var h = SessionHarness.Started();

        h.Act(() => h.Session.CloseAsync(None));

        Assert.Empty(h.Events.Notifications);
    }

    // @spec SES-123
    [Fact]
    public void Closing_with_two_unfinished_discs_says_two_will_continue_next_time()
    {
        var h = new SessionHarness();
        h.Records.Put(TestDisc.AudioCd("disc-A").Record());
        h.Records.Put(TestDisc.AudioCd("disc-B").Record());
        h.Start();

        h.Act(() => h.Session.CloseAsync(None));

        var notification = Assert.Single(h.Events.Notifications, n => n.Kind == NotificationKind.UnfinishedAtClose);
        Assert.Contains("2", notification.Text);
    }

    // @spec SES-127
    [Fact]
    public void Has_app_start_with_the_settings_in_effect_and_app_stop_logged()
    {
        var h = SessionHarness.Started();

        Assert.Equal(h.Settings.Current, Assert.Single(h.Diagnostics.AppStarts));
        Assert.Equal(0, h.Diagnostics.AppStops);

        h.Act(() => h.Session.CloseAsync(None));

        Assert.Equal(1, h.Diagnostics.AppStops);
    }

    // @spec SES-124
    [Fact]
    public void At_start_finishes_earlier_work_before_accepting_a_disc()
    {
        var h = new SessionHarness();
        h.PlaceInDrive(TestDisc.AudioCd("disc-A"));

        h.Start();

        var accept = h.Log.IndexOf("Handlers.MediaArrived");
        Assert.True(accept >= 0, "The disc was never accepted.");
        foreach (var step in new[] { "Library.Start", "Naming.CompletePending", "Rip.QueueUnplaced", "Copy.QueueUnplaced", "Naming.Retry:AppStart" })
        {
            var at = h.Log.IndexOf(step);
            Assert.True(at >= 0 && at < accept, $"{step} did not come before the disc: {string.Join(", ", h.Log)}");
        }
    }

    // @spec SES-125
    [Fact]
    public void Leaves_renames_for_an_absent_save_folder_until_it_returns_without_holding_up_discs()
    {
        var away = new SaveFolder(@"F:\Music", 0xF00D);
        var old = TestDisc.AudioCd("disc-old");
        var result = Names.Confident().AppliedResult!;
        var h = new SessionHarness();
        var entry = old.Record(saveFolder: away).AllItems(ItemState.Placed).NamingOfAllParts(Names.Confident());
        h.Records.Put(entry with
        {
            Parts = entry.Parts.Select(p => p with
            {
                PendingOperation = new PendingOperation(PendingOperationKind.Rename, result, new[] { @"MP3\Blur\Parklife\01 - Track 1.mp3" }),
            }).ToList(),
        });
        h.Library.Unreachable.Add(away);
        h.PlaceInDrive(TestDisc.AudioCd("disc-new"));

        h.Start();

        Assert.Equal("disc-new", h.Handlers.ProcessCalls.Single().Disc.Value);
        var completions = h.Naming.CompletePendingCalls;

        h.Library.Unreachable.Remove(away);
        h.Raise(() => h.Library.RaiseSaveFolderReachable(away));

        Assert.True(h.Naming.CompletePendingCalls > completions);
    }
}
