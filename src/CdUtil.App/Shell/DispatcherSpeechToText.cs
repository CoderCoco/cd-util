using System.Windows.Threading;
using CdUtil.Core.Contracts;

namespace CdUtil.App.Shell;

/// <summary>Raises <see cref="ISpeechToText.AvailabilityChanged"/> on the UI thread.</summary>
public sealed class DispatcherSpeechToText : ISpeechToText
{
    private readonly ISpeechToText _inner;

    public DispatcherSpeechToText(ISpeechToText inner, Dispatcher dispatcher)
    {
        _inner = inner;
        inner.AvailabilityChanged += (_, e) =>
        {
            if (dispatcher.CheckAccess())
            {
                AvailabilityChanged?.Invoke(this, e);
            }
            else
            {
                dispatcher.BeginInvoke(() => AvailabilityChanged?.Invoke(this, e));
            }
        };
    }

    public bool IsAvailable => _inner.IsAvailable;

    public string? UnavailableReason => _inner.UnavailableReason;

    public event EventHandler? AvailabilityChanged;

    public Task<ListenResult> ListenAsync(CancellationToken cancellationToken) => _inner.ListenAsync(cancellationToken);

    public void StopListening() => _inner.StopListening();
}
