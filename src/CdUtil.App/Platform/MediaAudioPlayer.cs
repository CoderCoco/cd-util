using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.Core.Contracts;
using CUETools.Codecs;
using CUETools.Codecs.FLAKE;

namespace CdUtil.App.Platform;

/// <summary>
/// Plays a stretch of a saved file. Use on the window's thread.
///
/// A short stretch of FLAC, which is what a spot to listen to is, is decoded into memory and played
/// from there: Windows' own player takes about half a second to open a file, longer than some
/// stretches take to get going at all. Anything else goes through that player, which reads MP3 and
/// FLAC: each stretch has a player of its own, closed when it is over, so that nothing is heard of
/// a stretch that was replaced, and it plays a copy of the file, so that the saved one can be
/// replaced while it is heard.
/// </summary>
// @spec UI-179, UI-180, UI-183, UI-268
public sealed class MediaAudioPlayer : IAudioPlayer, IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(16);

    /// <summary>The longest stretch decoded into memory, about 10 MB of it.</summary>
    private static readonly TimeSpan LongestHeld = TimeSpan.FromSeconds(60);

    /// <summary>Time given past the end for the last of the sound to leave the sound card.</summary>
    private static readonly TimeSpan Tail = TimeSpan.FromMilliseconds(100);

    private SoundPlayer? _held;
    private readonly Stopwatch _heldFor = new();
    private TimeSpan _from;

    private MediaPlayer? _player;
    private DispatcherTimer? _timer;
    private TimeSpan _to;

    /// <summary>Copies still to be deleted: the player lets go of one a little after it is closed.</summary>
    private readonly List<string> _copies = new();

    public event EventHandler? Moved;
    public event EventHandler? Ended;
    public event EventHandler<string>? Failed;

    public TimeSpan Position => _held is null
        ? _player?.Position ?? TimeSpan.Zero
        : _from + (_heldFor.Elapsed < _to - _from ? _heldFor.Elapsed : _to - _from);

    public void Play(string path, TimeSpan from, TimeSpan to)
    {
        Stop();
        if (!File.Exists(path))
        {
            Failed?.Invoke(this, "the file is not there");
            return;
        }

        if (PlayHeld(path, from, to))
        {
            return;
        }

        string copy;
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "CdUtil-play");
            Directory.CreateDirectory(folder);
            copy = Path.Combine(folder, Guid.NewGuid().ToString("N") + Path.GetExtension(path));
            File.Copy(path, copy);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Failed?.Invoke(this, error.Message);
            return;
        }

        _copies.Add(copy);
        var player = new MediaPlayer();
        _player = player;
        _to = to;
        player.MediaOpened += (_, _) =>
        {
            if (player != _player)
            {
                return;
            }

            player.Position = from;
            player.Play();
            _timer = new DispatcherTimer(DispatcherPriority.Normal, player.Dispatcher) { Interval = Step };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
        };
        player.MediaEnded += (_, _) =>
        {
            if (player == _player)
            {
                Finish();
            }
        };
        player.MediaFailed += (_, e) =>
        {
            if (player == _player)
            {
                Stop();
                Failed?.Invoke(this, e.ErrorException.Message);
            }
        };
        player.Open(new Uri(copy));
    }

    // @spec UI-636
    private bool PlayHeld(string path, TimeSpan from, TimeSpan to)
    {
        if (!path.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) || to <= from || to - from > LongestHeld)
        {
            return false;
        }

        try
        {
            var player = new SoundPlayer(Wave(path, from, to));
            player.Play();
            _held = player;
        }
        catch (Exception)
        {
            // Whatever cannot be decoded here is left to Windows' player, which says why if it cannot either.
            return false;
        }

        (_from, _to) = (from, to);
        _heldFor.Restart();
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = Step };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        return true;
    }

    /// <summary>The stretch as a wave file in memory. The saved file is closed again before it is heard.</summary>
    // @spec UI-268
    private static MemoryStream Wave(string path, TimeSpan from, TimeSpan to)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new FlakeReader(path, file);
        var format = reader.PCM;
        if (format.BitsPerSample != 16)
        {
            throw new InvalidDataException("The FLAC is not 16-bit audio.");
        }

        var start = Math.Min((long)(from.TotalSeconds * format.SampleRate), reader.Length);
        var wanted = Math.Min((long)((to - from).TotalSeconds * format.SampleRate), reader.Length - start);
        reader.Position = start;

        var bytesPerFrame = format.ChannelCount * 2;
        var wave = new MemoryStream();
        var writer = new BinaryWriter(wave);
        writer.Write("RIFF"u8);
        writer.Write((int)(36 + wanted * bytesPerFrame));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)format.ChannelCount);
        writer.Write(format.SampleRate);
        writer.Write(format.SampleRate * bytesPerFrame);
        writer.Write((short)bytesPerFrame);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write((int)(wanted * bytesPerFrame));

        var buffer = new AudioBuffer(format, 4096);
        while (wanted > 0)
        {
            var read = reader.Read(buffer, (int)Math.Min(buffer.Size, wanted));
            if (read <= 0)
            {
                throw new InvalidDataException("The FLAC holds less audio than its header declares.");
            }

            var bytes = buffer.Bytes;
            for (var i = 0; i < read * bytesPerFrame; i += 2)
            {
                // Half as loud as the file, which is how Windows' player plays it.
                writer.Write((short)((short)(bytes[i] | bytes[i + 1] << 8) / 2));
            }

            wanted -= read;
        }

        wave.Position = 0;
        return wave;
    }

    public void Stop()
    {
        _held?.Stop();
        _held?.Dispose();
        _held = null;
        _heldFor.Reset();
        _timer?.Stop();
        _timer = null;
        _player?.Close();
        _player = null;
        _copies.RemoveAll(Deleted);
    }

    private static bool Deleted(string copy)
    {
        try
        {
            File.Delete(copy);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose() => Stop();

    private void Tick()
    {
        if (_held is null ? Position >= _to : _heldFor.Elapsed >= _to - _from + Tail)
        {
            Finish();
        }
        else
        {
            Moved?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Finish()
    {
        Stop();
        Ended?.Invoke(this, EventArgs.Empty);
    }
}
