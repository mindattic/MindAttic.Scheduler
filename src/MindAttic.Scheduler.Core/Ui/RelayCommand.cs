using System.Windows.Input;   // ICommand is in the base class library, not WPF.

namespace MindAttic.Scheduler.Core.Ui;

/// <summary>
/// An <see cref="ICommand"/> from a delegate (M.SCHD-T271). Without WPF's CommandManager nothing re-asks
/// CanExecute by itself: call <see cref="NotifyCanExecuteChanged"/> when what the predicate reads changes.
/// </summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => execute();
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
