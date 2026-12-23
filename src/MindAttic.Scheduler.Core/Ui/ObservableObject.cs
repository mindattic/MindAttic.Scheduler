using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MindAttic.Scheduler.Core.Ui;

/// <summary>The view models' base (M.SCHD-T271), the WPF-free counterpart of MindAttic.Components.Wpf's.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Stores <paramref name="value"/> and raises PropertyChanged; false (and no event) when it is unchanged.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
