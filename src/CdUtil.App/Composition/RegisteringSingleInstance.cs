using CdUtil.Core.Contracts;

namespace CdUtil.App.Composition;

/// <summary>
/// Runs <paramref name="claimed"/> as soon as this process is known to be the one instance,
/// which is before Session can ask for anything. A refused instance never runs it.
/// </summary>
internal sealed class RegisteringSingleInstance(ISingleInstance inner, Action claimed) : ISingleInstance
{
    public bool TryClaim()
    {
        if (!inner.TryClaim())
        {
            return false;
        }

        claimed();
        return true;
    }

    public void SignalExistingInstance() => inner.SignalExistingInstance();

    public event EventHandler? SecondInstanceStarted
    {
        add => inner.SecondInstanceStarted += value;
        remove => inner.SecondInstanceStarted -= value;
    }
}
