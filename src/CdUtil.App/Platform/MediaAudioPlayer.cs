using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// Plays a stretch of a saved file through Windows' own player, which reads MP3 and FLAC. Use on
/// the window's thread. Each stretch has a player of its own, closed when it is over, so that
/// nothing is heard of a stretch that was replaced. It plays a copy of the file, so that the saved
/// one can be replaced while it is heard.
/// </summary>
// @spec UI-179, UI-180, UI-183, UI-259
public sealed class MediaAudioPlayer : IAudioPlayer, IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    private MediaPlayer? _player;
    private DispatcherTimer? _timer;
    private TimeSpan _to;

    /// <summary>Copies still to be deleted: the player lets go of one a little after it is closed.</summary>
    private readonly List<string> _copies = new();

    public event EventHandler? Moved;
    public event EventHandler? Ended;
    public event EventHandler<string>? Failed;

    public TimeSpan Position => _player?.Position ?? TimeSpan.Zero;

    public void Play(string path, TimeSpan from, TimeSpan to)
    {
        Stop();
        if (!File.Exists(path))
        {
            Failed?.Invoke(this, "the file is not there");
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

    public void Stop()
    {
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
        if (Position >= _to)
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
