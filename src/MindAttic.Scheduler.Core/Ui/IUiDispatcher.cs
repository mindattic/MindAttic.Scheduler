namespace MindAttic.Scheduler.Core.Ui;

/// <summary>
/// The thread (or queue) the view models change their state on (M.SCHD-T271): the WPF dispatcher in the
/// dashboard, a serial queue in a headless host. The view models load on background threads and pass
/// every result back through this, so property and collection changes never overlap.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>Runs <paramref name="action"/> there, at once when already on it; the task faults if it throws.</summary>
    Task InvokeAsync(Action action);
}
