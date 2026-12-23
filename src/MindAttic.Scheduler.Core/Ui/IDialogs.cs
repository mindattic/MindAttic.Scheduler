namespace MindAttic.Scheduler.Core.Ui;

/// <summary>The windows <see cref="MainViewModel"/> opens (M.SCHD-T271), each shown however the host shows them.</summary>
public interface IDialogs
{
    /// <summary>Shows the schedule editor; true once OK has filled <see cref="ScheduleEditorViewModel.Result"/>.</summary>
    Task<bool> EditScheduleAsync(ScheduleEditorViewModel editor);

    /// <summary>Shows the Optimize preview; true once Apply has saved and installed the plan.</summary>
    Task<bool> PreviewOptimizeAsync(OptimizePreviewViewModel preview);

    /// <summary>Brings the Last night view forward, or opens one over a new view model when none is open.</summary>
    void ShowLastNight(Func<LastNightViewModel> create);
}
