using MindAttic.Components.Electron.Host;
using MindAttic.Scheduler.Contract;
using MindAttic.Scheduler.Core;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.UiHost;

/// <summary>
/// The dashboard's <see cref="MainViewModel"/> over this machine's Task Scheduler, and its two state paths. It starts
/// with the host, so the first client's snapshot already has them; every change to the model happens on
/// <see cref="Ui"/>, which publishes after each one.
/// </summary>
public sealed class JobsModel(IJobProvider provider, SerialDispatcher ui, HostDialogs dialogs, IElectronState state) : IHostedService
{
    private MainViewModel? main;

    public SerialDispatcher Ui => ui;
    public HostDialogs Dialogs => dialogs;
    public IJobProvider Provider => provider;
    public MainViewModel Main => main ?? throw new InvalidOperationException("The jobs model hasn't started.");

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ui.AfterAction = Publish;
        return ui.InvokeAsync(() => { main = new MainViewModel(provider, ui, dialogs); });   // starts the first refresh.
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The row of <paramref name="id"/>; call it on <see cref="Ui"/>.</summary>
    public JobRowViewModel Row(string id) =>
        Main.Jobs.FirstOrDefault(row => row.Status.Task == id)
        ?? throw new HostMethodException(JsonRpcErrorCodes.NotFound, $"There is no job {id} now. Refresh the list.");

    /// <summary><see cref="Row"/>, refusing a runtime job: its schedule is set by the app that made it.</summary>
    public JobRowViewModel EditableRow(string id)
    {
        var row = Row(id);
        return row.CanEditSchedule
            ? row
            : throw new HostMethodException(JsonRpcErrorCodes.Refused,
                $"'{row.Name}' is a runtime job owned by '{row.Status.Owner}'; its schedule is set by that app, not from here.");
    }

    /// <summary>Publishes both paths; one that hasn't changed sends nothing. Call it on <see cref="Ui"/>.</summary>
    public void Publish()
    {
        if (main is null) return;
        state.Set(MindAtticSchedulerStatePaths.SchedulerJobs, new SchedulerJobsState([.. main.Jobs.Select(ToItem)]));
        state.Set(MindAtticSchedulerStatePaths.SchedulerStatus, new SchedulerStatusState(
            main.SourceName, main.HistoryStatus, main.IsRefreshing, main.IsPlanning, main.Error));
    }

    private static JobItem ToItem(JobRowViewModel row) => new(
        row.Status.Task, row.Name, row.Description, row.ScheduleHuman, row.Enabled, row.StateText, row.SourceText,
        row.CanEditSchedule, row.NextRun, row.LastRun, row.LastResult, row.UsualDuration, row.IsBusy, row.Error);
}
