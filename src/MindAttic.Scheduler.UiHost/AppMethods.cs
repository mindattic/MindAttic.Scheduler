using System.ComponentModel;
using System.Globalization;
using MindAttic.Components.Electron.Host;
using MindAttic.Scheduler.Contract;
using MindAttic.Scheduler.Core;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.UiHost;

/// <summary>The contract's methods (contract.ts in the Electron app): what the WPF dashboard's commands do, over the same
/// view models.</summary>
public sealed class AppMethods(JobsModel model) : IMindAtticSchedulerMethods
{
    public async Task<SchedulerJobsRefreshResult> SchedulerJobsRefreshAsync(SchedulerJobsRefreshParams parameters, CancellationToken cancellationToken) =>
        new(await model.Ui.InvokeAsync(() =>
        {
            if (model.Main.IsRefreshing) return false;
            model.Main.Refresh();
            return true;
        }));

    public Task<Outcome> SchedulerJobSetEnabledAsync(SchedulerJobSetEnabledParams parameters, CancellationToken cancellationToken) =>
        model.Ui.InvokeAsync(() =>
        {
            var row = model.Row(parameters.Id);
            if (row.Enabled == parameters.Enabled) return new Outcome(null);

            // The setter runs the scripts before it returns, so its busy state is published from inside it.
            void PublishBusy(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(JobRowViewModel.IsBusy) && row.IsBusy) model.Publish();
            }
            row.PropertyChanged += PublishBusy;
            try { row.Enabled = parameters.Enabled; }
            finally { row.PropertyChanged -= PublishBusy; }
            return new Outcome(row.Error);
        });

    public Task<SchedulerScheduleLoadResult> SchedulerScheduleLoadAsync(SchedulerScheduleLoadParams parameters, CancellationToken cancellationToken) =>
        model.Ui.InvokeAsync(() =>
        {
            var row = model.EditableRow(parameters.Id);
            var editor = new ScheduleEditorViewModel(row.Status.ScheduleRaw);
            return new SchedulerScheduleLoadResult(row.Name, ScheduleForms.Describe(editor), editor.OtherEntriesNote);
        });

    public Task<ScheduleText> SchedulerScheduleDescribeAsync(SchedulerScheduleDescribeParams parameters, CancellationToken cancellationToken)
    {
        var editor = ScheduleForms.Edit([], parameters.Form);
        if (parameters.Cron is { } cron) editor.CronText = cron;
        return Task.FromResult(ScheduleForms.Describe(editor));
    }

    public Task<Outcome> SchedulerScheduleSaveAsync(SchedulerScheduleSaveParams parameters, CancellationToken cancellationToken) =>
        model.Ui.InvokeAsync(() =>
        {
            var row = model.EditableRow(parameters.Id);
            var editor = ScheduleForms.Edit(row.Status.ScheduleRaw, parameters.Form);
            if (!editor.TrySave()) return new Outcome(editor.SaveError);
            try { model.Provider.SetSchedule(row.Status, editor.Result!); }
            catch (Exception ex) { return new Outcome(ex.Message); }
            model.Main.Refresh();
            return new Outcome(null);
        });

    public async Task<SchedulerOptimizePlanResult> SchedulerOptimizePlanAsync(SchedulerOptimizePlanParams parameters, CancellationToken cancellationToken)
    {
        await await model.Ui.InvokeAsync(() =>
        {
            var command = (AsyncRelayCommand)model.Main.OptimizeCommand;
            if (!command.CanExecute(null)) throw Busy("The night is already being planned.");
            if (model.Dialogs.Preview is { IsApplying: true }) throw Busy("The last plan is still being applied.");
            model.Dialogs.Preview = null;
            return command.ExecuteAsync();
        });
        return await model.Ui.InvokeAsync(() => model.Dialogs.Preview is { } preview
            ? new SchedulerOptimizePlanResult(ToPlan(preview), null)
            : new SchedulerOptimizePlanResult(null, model.Main.Error ?? "Optimize failed."));
    }

    public async Task<Outcome> SchedulerOptimizeApplyAsync(SchedulerOptimizeApplyParams parameters, CancellationToken cancellationToken)
    {
        var (preview, applying) = await model.Ui.InvokeAsync(() =>
        {
            var held = model.Dialogs.Preview
                ?? throw new HostMethodException(JsonRpcErrorCodes.NotFound, "There is no plan to apply. Run Optimize again.");
            var command = (AsyncRelayCommand)held.ApplyCommand;
            if (!command.CanExecute(null)) throw Busy("The plan is already being applied.");
            return (held, command.ExecuteAsync());
        });
        await applying;
        return await model.Ui.InvokeAsync(() =>
        {
            if (preview.HasApplyError) return new Outcome(preview.ApplyError);
            if (model.Dialogs.Preview == preview) model.Dialogs.Preview = null;
            model.Main.Refresh();
            return new Outcome(null);
        });
    }

    public async Task<LastNightReport> SchedulerLastNightLoadAsync(SchedulerLastNightLoadParams parameters, CancellationToken cancellationToken)
    {
        var night = NightReport.DefaultNight(DateTimeOffset.Now);
        if (parameters.Night is { } text)
        {
            if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asked))
                throw new HostMethodException(JsonRpcErrorCodes.InvalidParams, $"'{text}' is not a yyyy-MM-dd night.", new { fields = new[] { "night" } });
            if (asked < night) night = asked;
        }

        var view = await model.Ui.InvokeAsync(() => new LastNightViewModel(model.Ui, night));
        await view.Loading;
        return new LastNightReport(
            view.Night.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), view.NightText, view.CanGoNext, view.Status,
            [.. view.Rows.Select(r => new LastNightRow(r.Name, r.Planned, r.ActualStart, r.ActualEnd, r.LockWait, r.Outcome, r.IsProblem))]);
    }

    private static HostMethodException Busy(string message) => new(JsonRpcErrorCodes.Busy, message);

    private static OptimizePlan ToPlan(OptimizePreviewViewModel preview) => new(
        preview.Summary, preview.Fits, preview.GapText, preview.DatabaseNote, preview.Pinned,
        [.. preview.Slots.Select(s => new OptimizeSlot(
            s.Name, s.CurrentStart, s.ProposedStart, s.Moves, s.Duration, s.Source, s.PredictedEnd, s.Overruns))]);
}
