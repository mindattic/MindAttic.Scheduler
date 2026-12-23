using MindAttic.Components.Electron.Host;
using MindAttic.Scheduler.Contract;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.UiHost;

/// <summary>
/// The view models' dialogs, shown by the renderer: each raises event.dialog and answers "not confirmed" at once, so
/// no command waits on a page that may have reloaded. What OK or Apply does is its own call (scheduler.schedule.save,
/// scheduler.optimize.apply).
/// </summary>
public sealed class HostDialogs(IElectronEvents events) : IDialogs
{
    /// <summary>The plan scheduler.optimize.apply applies: the last one made, until it is applied.</summary>
    public OptimizePreviewViewModel? Preview { get; set; }

    public Task<bool> EditScheduleAsync(ScheduleEditorViewModel editor) => Show(DialogEventDialog.Schedule);

    public Task<bool> PreviewOptimizeAsync(OptimizePreviewViewModel preview)
    {
        Preview = preview;
        return Show(DialogEventDialog.Optimize);
    }

    public void ShowLastNight(Func<LastNightViewModel> create) => Show(DialogEventDialog.LastNight);

    private Task<bool> Show(DialogEventDialog dialog)
    {
        events.Publish(MindAtticSchedulerEventNames.Dialog, new DialogEvent(dialog));
        return Task.FromResult(false);
    }
}
