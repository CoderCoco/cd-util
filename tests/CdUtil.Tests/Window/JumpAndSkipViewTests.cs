using CdUtil.Core.Contracts;
using CdUtil.Core.Window;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

public class JumpAndSkipViewTests
{
    private static WindowHarness Showing(bool canPass, PassRequest? waiting = null, params ItemView[] items)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { Now = Views.Now("Album", items) with { CanPass = canPass, PassWaiting = waiting } });
        return h;
    }

    // @spec UI-638
    [Fact]
    public async Task The_buttons_show_while_offered_and_ask_session()
    {
        var h = Showing(canPass: true);
        Assert.True(h.Window.Main.CanPass);

        await h.Window.Main.JumpAheadAsync();
        await h.Window.Main.SkipTrackAsync();

        Assert.Equal((1, 1), (h.Session.JumpCalls, h.Session.SkipCalls));
        Assert.False(Showing(canPass: false).Window.Main.CanPass);
    }

    // @spec UI-639
    [Theory]
    [InlineData(null, null, true, true)]
    [InlineData(PassRequest.Jump, "Will jump when the drive answers", true, true)]
    [InlineData(PassRequest.Skip, "Will skip when the drive answers", false, false)]
    public void A_waiting_request_is_said_and_a_waiting_skip_disables_both(PassRequest? waiting, string? text, bool jump, bool skip)
    {
        var main = Showing(canPass: true, waiting).Window.Main;

        Assert.Equal(text, main.PassText);
        Assert.Equal((jump, skip), (main.CanJump, main.CanSkip));
    }

    // @spec UI-640
    [Fact]
    public void A_skipped_track_says_so_beside_its_status()
    {
        var item = Views.Track(1, "Song", ItemDisplayState.PlacedNotChecked);

        var h = Showing(canPass: false, items: new[] { item with { Skipped = true } });

        Assert.Equal("placed, not checked, skipped", h.Window.Main.Items[0].StateText);
    }
}
