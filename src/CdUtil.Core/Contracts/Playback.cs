namespace CdUtil.Core.Contracts;

/// <summary>
/// Plays one stretch of one saved audio file at a time through the default audio output. Used
/// on the window's thread, and raises its events there, never for a stretch that has been
/// stopped or replaced. It holds the file open only while playing it. Serves UI-179..183.
/// </summary>
public interface IAudioPlayer
{
    /// <summary>
    /// Stops what is playing and plays <paramref name="path"/> from <paramref name="from"/> to
    /// <paramref name="to"/>. A failure is reported by <see cref="Failed"/>, never thrown, and
    /// may be reported before this returns.
    /// </summary>
    void Play(string path, TimeSpan from, TimeSpan to);

    /// <summary>Stops what is playing; neither <see cref="Ended"/> nor <see cref="Failed"/> follows.</summary>
    void Stop();

    /// <summary>Where in the file playback is.</summary>
    TimeSpan Position { get; }

    /// <summary>Raised several times a second while playing, as <see cref="Position"/> moves on.</summary>
    event EventHandler? Moved;

    /// <summary>Raised when the stretch has been played to its end.</summary>
    event EventHandler? Ended;

    /// <summary>Raised when the stretch cannot be played, with the reason in words.</summary>
    event EventHandler<string>? Failed;
}
