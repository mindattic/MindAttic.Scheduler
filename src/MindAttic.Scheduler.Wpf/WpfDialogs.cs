using System.Windows;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.Wpf;

/// <summary>Opens the dashboard's dialogs as WPF windows over <paramref name="owner"/> (M.SCHD-T271).</summary>
public sealed class WpfDialogs(Window owner) : IDialogs
{
    private LastNightWindow? lastNightWindow;

    public Task<bool> EditScheduleAsync(ScheduleEditorViewModel editor) =>
        Task.FromResult(new ScheduleEditorWindow(editor) { Owner = owner }.ShowDialog() == true);

    public Task<bool> PreviewOptimizeAsync(OptimizePreviewViewModel preview) =>
        Task.FromResult(new OptimizePreviewWindow(preview) { Owner = owner }.ShowDialog() == true);

    public void ShowLastNight(Func<LastNightViewModel> create)
    {
        if (lastNightWindow is { IsLoaded: true })
        {
            lastNightWindow.Activate();
            return;
        }
        lastNightWindow = new LastNightWindow(create()) { Owner = owner };
        lastNightWindow.Closed += (_, _) => lastNightWindow = null;
        lastNightWindow.Show();
    }
}
