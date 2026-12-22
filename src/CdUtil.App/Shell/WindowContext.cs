using System.Windows.Threading;

namespace CdUtil.App.Shell;

/// <summary>
/// Puts what Session hands the window on the window's thread, behind drawing and the person's input.
/// </summary>
// @spec UI-190, UI-191
public sealed class WindowContext(Dispatcher dispatcher) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) =>
        dispatcher.BeginInvoke(DispatcherPriority.Background, d, state);

    public override SynchronizationContext CreateCopy() => this;
}
