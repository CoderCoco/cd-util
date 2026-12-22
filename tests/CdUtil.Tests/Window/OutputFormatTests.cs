using CdUtil.Core.Contracts;
using CdUtil.Tests.Window.Fakes;

namespace CdUtil.Tests.Window;

/// <summary>The MP3 and FLAC checkboxes.</summary>
public class OutputFormatTests
{
    private static WindowHarness Showing(OutputFormats formats, bool beingRead = false)
    {
        var h = new WindowHarness();
        h.Show(Views.MainView() with { OutputFormats = formats, DiscBeingRead = beingRead });
        return h;
    }

    // @spec UI-028, UI-094
    [Theory]
    [InlineData(OutputFormats.Mp3, true, false)]
    [InlineData(OutputFormats.Flac, false, true)]
    [InlineData(OutputFormats.Both, true, true)]
    public void Each_format_has_a_checkbox_ticked_as_the_setting_says(OutputFormats formats, bool mp3, bool flac)
    {
        var main = Showing(formats).Window.Main;

        Assert.Equal(mp3, main.Mp3Chosen);
        Assert.Equal(flac, main.FlacChosen);
    }

    // @spec UI-094
    [Fact]
    public async Task Ticking_and_clearing_ask_Session_for_the_new_choice()
    {
        var h = Showing(OutputFormats.Both);

        await h.Window.Main.SetMp3Async(false);
        await h.Window.Main.SetFlacAsync(false);
        h.Show(Views.MainView() with { OutputFormats = OutputFormats.Mp3 });
        await h.Window.Main.SetFlacAsync(true);
        h.Show(Views.MainView() with { OutputFormats = OutputFormats.Flac });
        await h.Window.Main.SetMp3Async(true);

        Assert.Equal(
            new[] { OutputFormats.Flac, OutputFormats.Mp3, OutputFormats.Both, OutputFormats.Both },
            h.Session.OutputFormatsRequests);
    }

    // @spec UI-095
    [Theory]
    [InlineData(OutputFormats.Mp3, false, true)]
    [InlineData(OutputFormats.Flac, true, false)]
    [InlineData(OutputFormats.Both, true, true)]
    public async Task The_only_chosen_format_cannot_be_cleared(OutputFormats formats, bool canChangeMp3, bool canChangeFlac)
    {
        var h = Showing(formats);

        Assert.Equal(canChangeMp3, h.Window.Main.CanChangeMp3);
        Assert.Equal(canChangeFlac, h.Window.Main.CanChangeFlac);

        if (!canChangeMp3) await h.Window.Main.SetMp3Async(false);
        if (!canChangeFlac) await h.Window.Main.SetFlacAsync(false);
        Assert.Empty(h.Session.OutputFormatsRequests);
    }

    // @spec UI-096
    [Fact]
    public void While_a_disc_is_read_a_note_says_a_change_takes_effect_from_the_next_disc()
    {
        var idle = Showing(OutputFormats.Both).Window.Main;
        var reading = Showing(OutputFormats.Both, beingRead: true).Window.Main;

        Assert.Null(idle.OutputFormatsNote);
        Assert.Equal(reading.VerifyNote, reading.OutputFormatsNote);
        Assert.False(string.IsNullOrEmpty(reading.OutputFormatsNote));
    }

    // @spec UI-094, UI-095, UI-096
    [Fact]
    public void The_checkboxes_are_announced_when_the_setting_or_reading_changes()
    {
        var h = Showing(OutputFormats.Both);
        var changed = new List<string?>();
        h.Window.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        h.Show(Views.MainView() with { OutputFormats = OutputFormats.Mp3, DiscBeingRead = true });

        foreach (var name in new[] { "FlacChosen", "CanChangeMp3", "OutputFormatsNote" })
        {
            Assert.Contains(name, changed);
        }
    }
}
