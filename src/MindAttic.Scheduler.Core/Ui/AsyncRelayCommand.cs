using System.Windows.Input;   // ICommand is in the base class library, not WPF.

namespace MindAttic.Scheduler.Core.Ui;

/// <summary>
/// An <see cref="ICommand"/> that runs an async delegate (M.SCHD-T271): it can't run again until it finishes,
/// and a failure goes to <paramref name="onError"/>. Both are reported through <paramref name="ui"/>.
/// </summary>
public sealed class AsyncRelayCommand(IUiDispatcher ui, Func<object?, Task> execute, Action<Exception> onError) : ICommand
{
    private bool isRunning;

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !isRunning;
    public void Execute(object? parameter) => _ = ExecuteAsync(parameter);

    /// <summary>Runs the delegate unless a run is in progress; completes when it does.</summary>
    public async Task ExecuteAsync(object? parameter = null)
    {
        if (isRunning) return;
        SetRunning(true);
        Exception? failure = null;
        try { await execute(parameter); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { failure = ex; }
        await ui.InvokeAsync(() =>
        {
            try { if (failure is not null) onError(failure); }
            finally { SetRunning(false); }
        });
    }

    private void SetRunning(bool value)
    {
        isRunning = value;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
