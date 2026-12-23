using System.Threading.Channels;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.UiHost;

/// <summary>
/// The view models' thread without a window: actions run one at a time in the order they came, so two edits of
/// jobs.json never overlap. An action started from inside another runs at once, as on a WPF dispatcher.
/// </summary>
public sealed class SerialDispatcher : IUiDispatcher
{
    private readonly Channel<Action> queue = Channel.CreateUnbounded<Action>(new() { SingleReader = true });
    private int runningThread;

    public SerialDispatcher() => _ = Task.Run(RunAsync);

    /// <summary>Called on the queue after each action, whether or not it threw.</summary>
    public Action? AfterAction { get; set; }

    public Task InvokeAsync(Action action)
    {
        if (Volatile.Read(ref runningThread) == Environment.CurrentManagedThreadId)
        {
            action();
            return Task.CompletedTask;
        }

        // Continuations must not run on the queue: they would hold it, and think themselves inside an action.
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Writer.TryWrite(() =>
        {
            try
            {
                try { action(); }
                finally { AfterAction?.Invoke(); }
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        });
        return done.Task;
    }

    /// <summary>Runs <paramref name="read"/> on the queue and returns what it read.</summary>
    public async Task<T> InvokeAsync<T>(Func<T> read)
    {
        T result = default!;
        await InvokeAsync(() => { result = read(); });
        return result;
    }

    private async Task RunAsync()
    {
        await foreach (var action in queue.Reader.ReadAllAsync())
        {
            Volatile.Write(ref runningThread, Environment.CurrentManagedThreadId);
            try { action(); }
            finally { Volatile.Write(ref runningThread, 0); }
        }
    }
}
