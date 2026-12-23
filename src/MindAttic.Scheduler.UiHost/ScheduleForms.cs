using MindAttic.Scheduler.Contract;
using MindAttic.Scheduler.Core;
using MindAttic.Scheduler.Core.Ui;

namespace MindAttic.Scheduler.UiHost;

/// <summary>The contract's schedule form to and from <see cref="ScheduleEditorViewModel"/>, which owns the rules.</summary>
public static class ScheduleForms
{
    // Past any real interval (a year of minutes), and small enough that hours to minutes can't overflow.
    private const long MaxEvery = 525_600;

    /// <summary>An editor over <paramref name="entries"/> with the form's values typed in.</summary>
    public static ScheduleEditorViewModel Edit(IReadOnlyList<ScheduleEntry> entries, ScheduleForm form) => new(entries)
    {
        EveryValue = (int)Math.Clamp(form.EveryValue, 0, MaxEvery),
        EveryUnit = form.EveryUnit == ScheduleFormEveryUnit.Hours ? "Hours" : "Minutes",
        DailyTime = form.DailyTime,
        Mon = form.Days.Contains(ScheduleFormDaysItem.Mon),
        Tue = form.Days.Contains(ScheduleFormDaysItem.Tue),
        Wed = form.Days.Contains(ScheduleFormDaysItem.Wed),
        Thu = form.Days.Contains(ScheduleFormDaysItem.Thu),
        Fri = form.Days.Contains(ScheduleFormDaysItem.Fri),
        Sat = form.Days.Contains(ScheduleFormDaysItem.Sat),
        Sun = form.Days.Contains(ScheduleFormDaysItem.Sun),
        Kind = form.Kind switch
        {
            ScheduleFormKind.Every => ScheduleKind.Every,
            ScheduleFormKind.Overnight => ScheduleKind.Overnight,
            ScheduleFormKind.AtLogon => ScheduleKind.AtLogon,
            _ => ScheduleKind.Daily,
        },
    };

    public static ScheduleText Describe(ScheduleEditorViewModel editor) =>
        new(ToForm(editor), editor.CronText, editor.CronError, editor.PreviewHuman);

    private static ScheduleForm ToForm(ScheduleEditorViewModel editor)
    {
        var days = new List<ScheduleFormDaysItem>();
        if (editor.Mon) days.Add(ScheduleFormDaysItem.Mon);
        if (editor.Tue) days.Add(ScheduleFormDaysItem.Tue);
        if (editor.Wed) days.Add(ScheduleFormDaysItem.Wed);
        if (editor.Thu) days.Add(ScheduleFormDaysItem.Thu);
        if (editor.Fri) days.Add(ScheduleFormDaysItem.Fri);
        if (editor.Sat) days.Add(ScheduleFormDaysItem.Sat);
        if (editor.Sun) days.Add(ScheduleFormDaysItem.Sun);
        var kind = editor.Kind switch
        {
            ScheduleKind.Every => ScheduleFormKind.Every,
            ScheduleKind.Overnight => ScheduleFormKind.Overnight,
            ScheduleKind.AtLogon => ScheduleFormKind.AtLogon,
            _ => ScheduleFormKind.Daily,
        };
        var unit = editor.EveryUnit == "Hours" ? ScheduleFormEveryUnit.Hours : ScheduleFormEveryUnit.Minutes;
        return new ScheduleForm(kind, editor.EveryValue, unit, editor.DailyTime, days);
    }
}
