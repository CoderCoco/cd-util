using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace CdUtil.Core.Window;

/// <summary>
/// Change notification for the window's view models. Nothing here is tied to a thread: whoever
/// calls in from another thread does the marshalling.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    /// <summary>
    /// Makes <paramref name="target"/> hold <paramref name="source"/>, touching only the places
    /// that differ so a bound list keeps its selection and scroll position.
    /// </summary>
    private protected static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> source, Func<T, T, bool>? same = null)
    {
        same ??= EqualityComparer<T>.Default.Equals;
        for (var i = 0; i < source.Count; i++)
        {
            if (i >= target.Count)
            {
                target.Add(source[i]);
            }
            else if (!same(target[i], source[i]))
            {
                target[i] = source[i];
            }
        }

        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>
    /// As Sync, but an item that stays is never put in again, however the ones around it come and go:
    /// for items that are costly to draw.
    /// </summary>
    private protected static void SyncKeeping<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!source.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < source.Count; i++)
        {
            var at = target.IndexOf(source[i]);
            if (at < 0)
            {
                target.Insert(i, source[i]);
            }
            else if (at != i)
            {
                target.Move(at, i);
            }
        }
    }
}
