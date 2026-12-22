using CdUtil.Core.Contracts;

namespace CdUtil.Tests.Window.Fakes;

/// <summary>A player that makes no sound: it records what it is told and reports what the test says.</summary>
internal sealed class FakeAudioPlayer : IAudioPlayer
{
    public List<(string Path, TimeSpan From, TimeSpan To)> Plays { get; } = new();
    public int Stops { get; private set; }
    public bool Playing { get; private set; }
    public TimeSpan Position { get; private set; }

    /// <summary>When set, playing fails at once with this reason.</summary>
    public string? FailsWith { get; set; }

    public event EventHandler? Moved;
    public event EventHandler? Ended;
    public event EventHandler<string>? Failed;

    public void Play(string path, TimeSpan from, TimeSpan to)
    {
        Plays.Add((path, from, to));
        Position = from;
        Playing = true;
        if (FailsWith is { } reason)
        {
            Fail(reason);
        }
    }

    public void Stop()
    {
        Stops++;
        Playing = false;
    }

    public void MoveTo(double seconds)
    {
        Position = TimeSpan.FromSeconds(seconds);
        Moved?.Invoke(this, EventArgs.Empty);
    }

    public void End()
    {
        Playing = false;
        Ended?.Invoke(this, EventArgs.Empty);
    }

    public void Fail(string reason)
    {
        Playing = false;
        Failed?.Invoke(this, reason);
    }
}
