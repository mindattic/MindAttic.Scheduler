using System.Windows.Threading;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.Wpf;

/// <summary>Runs the view models' state changes on the WPF dispatcher (M.SCHD-T271).</summary>
public sealed class WpfUiDispatcher(Dispatcher dispatcher) : IUiDispatcher
{
    public Task InvokeAsync(Action action)
    {
        if (!dispatcher.CheckAccess()) return dispatcher.InvokeAsync(action).Task;
        action();
        return Task.CompletedTask;
    }
}
