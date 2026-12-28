using System.IO;
using CdUtil.App.Media;
using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class MediaAudioPlayerTests
{
    // @spec UI-268
    [Fact]
    public void A_file_being_played_can_still_be_replaced()
    {
        using var folder = new TempFolder();
        var saved = Path.Combine(folder.Path, "track.wav");
        var newer = Path.Combine(folder.Path, "track.wav.part");
        File.WriteAllBytes(saved, Wave(seconds: 20));
        File.WriteAllBytes(newer, Wave(seconds: 1));
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var player = new MediaAudioPlayer();
                player.Play(saved, TimeSpan.Zero, TimeSpan.FromSeconds(10));
                Pump(TimeSpan.FromSeconds(1));

                File.Move(newer, saved, overwrite: true);
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
    }

    // @spec UI-636, UI-268
    [Fact]
    public void A_short_stretch_of_flac_is_under_way_at_once_and_runs_to_its_end()
    {
        using var folder = new TempFolder();
        var saved = Path.Combine(folder.Path, "track.flac");
        using (var flac = File.Create(saved))
        {
            new CueToolsFlacEncoder().EncodeAsync(new MemoryStream(new byte[44100 * 4 * 4]), flac, CancellationToken.None).Wait();
        }

        Exception? failure = null;
        var soon = TimeSpan.Zero;
        var moves = 0;
        var ended = false;
        var thread = new Thread(() =>
        {
            try
            {
                using var player = new MediaAudioPlayer();
                player.Moved += (_, _) => moves++;
                player.Ended += (_, _) => ended = true;
                player.Play(saved, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3));
                Pump(TimeSpan.FromMilliseconds(200));
                soon = player.Position;
                File.Delete(saved);
                Pump(TimeSpan.FromSeconds(1.5));
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(failure);
        Assert.InRange(soon, TimeSpan.FromSeconds(2.1), TimeSpan.FromSeconds(2.5));
        Assert.True(moves >= 20, $"moved {moves} times");
        Assert.True(ended);
    }

    private static void Pump(TimeSpan time)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = time };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    /// <summary>Silence, as a wave file.</summary>
    private static byte[] Wave(int seconds)
    {
        var data = seconds * 44100 * 4;
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write("RIFF"u8);
        writer.Write(36 + data);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(44100);
        writer.Write(44100 * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(data);
        writer.Write(new byte[data]);
        return bytes.ToArray();
    }
}
