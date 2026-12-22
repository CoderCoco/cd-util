using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Platform;

/// <summary>
/// Plays a stretch of a saved file through Windows' own player, which reads MP3 and FLAC. Use on
/// the window's thread. Each stretch has a player of its own, closed when it is over, so that no
/// file stays open and nothing is heard of a stretch that was replaced.
/// </summary>
// @spec UI-179, UI-180, UI-183
public sealed class MediaAudioPlayer : IAudioPlayer, IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    private MediaPlayer? _player;
    private DispatcherTimer? _timer;
    private TimeSpan _to;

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
        player.Open(new Uri(Path.GetFullPath(path)));
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        _player?.Close();
        _player = null;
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
