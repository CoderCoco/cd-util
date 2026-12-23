using System.IO;
using CdUtil.App.Platform;

namespace CdUtil.App.Tests.Platform;

public class MediaAudioPlayerTests
{
    // @spec UI-259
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
