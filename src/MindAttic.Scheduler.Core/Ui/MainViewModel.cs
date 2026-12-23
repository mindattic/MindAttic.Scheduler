using System.Collections.ObjectModel;
using System.Windows.Input;

namespace MindAttic.Scheduler.Core.Ui;

/// <summary>
/// The dashboard's main view model (M.SCHD-T38): the job grid, refresh, and opening the schedule
/// editor; plus (M.SCHD-T42) each job's last result and usual duration from the run log, the
/// Optimize preview, and the Last night view. Every database read runs off the UI thread, and an
/// unreachable database only leaves those columns blank and says so in the status bar. Its public
/// members are called on the UI thread; <see cref="IUiDispatcher"/> brings background results back to it.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly IJobProvider provider;
    private readonly IUiDispatcher ui;
    private readonly IDialogs dialogs;
    private string? error;
    private bool isRefreshing;
    private RelayCommand? refreshCommand;
    private AsyncRelayCommand? editScheduleCommand;
    private AsyncRelayCommand? optimizeCommand;
    private RelayCommand? lastNightCommand;
    private string historyStatus = "";
    private bool isPlanning;
    private int historyGeneration;

    public MainViewModel(IJobProvider provider, IUiDispatcher ui, IDialogs dialogs)
    {
        this.provider = provider;
        this.ui = ui;
        this.dialogs = dialogs;
        Jobs = [];
        Refresh();
    }

    public ObservableCollection<JobRowViewModel> Jobs { get; }
    public string SourceName => provider.DisplayName;

    public string? Error
    {
        get => error;
        private set
        {
            if (!Set(ref error, value)) return;
            Raise(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(Error);

    /// <summary>True while Optimize is planning (reading jobs.json and the run log) before its preview opens.</summary>
    public bool IsPlanning { get => isPlanning; private set => Set(ref isPlanning, value); }

    /// <summary>Where the run history comes from, or why it couldn't be read.</summary>
    public string HistoryStatus { get => historyStatus; private set => Set(ref historyStatus, value); }

    public bool IsRefreshing
    {
        get => isRefreshing;
        private set { if (Set(ref isRefreshing, value)) refreshCommand?.NotifyCanExecuteChanged(); }
    }

    public ICommand RefreshCommand => refreshCommand ??= new RelayCommand(Refresh, () => !IsRefreshing);

    public ICommand EditScheduleCommand => editScheduleCommand ??= new AsyncRelayCommand(ui,
        p => p is JobRowViewModel row ? EditScheduleAsync(row) : Task.CompletedTask,
        onError: ex => Error = ex.Message);

    /// <summary>Plans the night from scratch and shows the plan for the owner to apply or cancel.</summary>
    public ICommand OptimizeCommand => optimizeCommand ??= new AsyncRelayCommand(ui, _ => OptimizeAsync(),
        onError: ex => Error = $"Optimize failed: {Display.Reason(ex)}");

    /// <summary>Opens (or brings forward) the Last night view.</summary>
    public ICommand LastNightCommand => lastNightCommand ??= new RelayCommand(
        () => dialogs.ShowLastNight(() => new LastNightViewModel(ui)));

    /// <summary>Re-reads every job from the provider and rebuilds the grid.</summary>
    public void Refresh() => _ = RefreshAsync();

    /// <summary>
    /// The provider runs scheduler.ps1, which takes seconds, so it runs off the UI thread: the
    /// window shows at once and the grid fills when the list arrives.
    /// </summary>
    private async Task RefreshAsync()
    {
        IsRefreshing = true;
        Error = null;
        try
        {
            var statuses = (await Task.Run(provider.List)).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase);
            await ui.InvokeAsync(() =>
            {
                Jobs.Clear();
                foreach (var status in statuses) Jobs.Add(new JobRowViewModel(status, provider));
            });
        }
        catch (Exception ex) { await ui.InvokeAsync(() => Error = ex.Message); }
        await ui.InvokeAsync(() =>
        {
            IsRefreshing = false;
            _ = LoadHistoryAsync();
        });
    }

    /// <summary>Fills the Last result and Usual duration columns from the run log, off the UI thread.</summary>
    private async Task LoadHistoryAsync()
    {
        var generation = ++historyGeneration;
        HistoryStatus = "Run history: loading…";
        string where = "the run log";
        try
        {
            var (summaries, describe) = await Task.Run(() =>
            {
                var db = SchedulerDb.FromEnvironment();
                where = db.Describe();
                return (new RunLog(db).Summaries(), where);
            });
            await ui.InvokeAsync(() =>
            {
                if (generation != historyGeneration) return;   // a newer refresh owns the grid now.
                foreach (var row in Jobs) row.History = summaries.TryGetValue(row.Name, out var s) ? s : null;
                HistoryStatus = $"Run history: {describe}";
            });
        }
        catch (Exception ex)
        {
            await ui.InvokeAsync(() =>
            {
                if (generation != historyGeneration) return;
                foreach (var row in Jobs) row.History = null;
                HistoryStatus = $"Run history unavailable ({where}): {Display.Reason(ex)}";
            });
        }
    }

    private async Task OptimizeAsync()
    {
        Error = null;
        IsPlanning = true;
        Arranger arranger;
        ArrangeResult result;
        try
        {
            (arranger, result) = await Task.Run(() =>
            {
                var a = new Arranger(db: SchedulerDb.FromEnvironment()) { WindowStart = SchedulerVaultSettings.Load().OvernightStartHour * 60 };
                return (a, a.Plan(optimize: true));
            });
        }
        finally { await ui.InvokeAsync(() => IsPlanning = false); }

        if (await dialogs.PreviewOptimizeAsync(new OptimizePreviewViewModel(ui, arranger, result)))
            await ui.InvokeAsync(Refresh);
    }

    private async Task EditScheduleAsync(JobRowViewModel row)
    {
        var editor = new ScheduleEditorViewModel(row.Status.ScheduleRaw);
        if (!await dialogs.EditScheduleAsync(editor) || editor.Result is not { } schedule) return;

        await ui.InvokeAsync(() =>
        {
            provider.SetSchedule(row.Status, schedule);
            Refresh();
        });
    }
}
