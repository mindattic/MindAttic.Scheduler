import { defineContract, t } from "@mindattic/electron-bridge/contract";

// Every call, state path and event of the jobs dashboard, served by MindAttic.Scheduler.UiHost over the view models in
// MindAttic.Scheduler.Core/Ui (docs/electron/CONTRACT.md). An `error` in a result is text to show the user; an unknown
// or read-only job and a call made at the wrong time are typed JSON-RPC errors.

/** scheduler.ps1 and install.ps1 take seconds, more on a busy machine, and one runs at a time. */
const SCRIPT_TIMEOUT_MS = 300_000;

const Outcome = t.object({ error: t.nullable(t.string()).describe("Why it failed; null when it worked.") }).named("Outcome");

const JobParams = { id: t.string().describe("JobItem.id.") };

const JobItem = t
  .object({
    id: t.string().describe("The Task Scheduler path: unique, where two owners may use one name."),
    name: t.string(),
    description: t.string(),
    schedule: t.string().describe("The schedule in plain English."),
    enabled: t.boolean(),
    state: t.string().describe("Task Scheduler's state, e.g. Ready."),
    source: t.string().describe('"Manifest", or "Runtime (<owner>)".'),
    canEditSchedule: t.boolean().describe("A jobs.json job; a runtime job's schedule belongs to the app that made it."),
    nextRun: t.string().describe('Local "yyyy-MM-dd HH:mm", or "-".'),
    lastRun: t.string().describe('Local "yyyy-MM-dd HH:mm", or "-".'),
    lastResult: t.string().describe('"succeeded", "failed (exit N)", "running" or "abandoned"; blank with no known run.'),
    usualDuration: t.string().describe('The average of the last successful runs, e.g. "12m 30s"; blank with none.'),
    busy: t.boolean().describe("Being enabled or disabled now."),
    error: t.nullable(t.string()).describe("Why the last enable or disable failed."),
  })
  .named("JobItem");

const ScheduleForm = t
  .object({
    kind: t.enum(["every", "daily", "overnight", "atLogon"]).describe("overnight: at the slot the arranger picks."),
    everyValue: t.integer().describe("For every: how many units, from 1."),
    everyUnit: t.enum(["minutes", "hours"]),
    dailyTime: t.string().describe("For daily: 24-hour HH:mm."),
    days: t.array(t.enum(["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"])).describe("For daily and overnight."),
  })
  .named("ScheduleForm");

const ScheduleText = t
  .object({
    form: ScheduleForm,
    cron: t.string().describe("Blank when the schedule has no cron equivalent."),
    cronError: t.string().describe("Why the typed cron can't be used; blank when it can. The form is then unchanged."),
    preview: t.string().describe("The schedule in plain English."),
  })
  .named("ScheduleText");

const OptimizePlan = t
  .object({
    summary: t.string().describe("Whether everything finishes in the window, and when."),
    fits: t.boolean(),
    gapText: t.string(),
    databaseNote: t.string().describe("Why measured durations weren't used; blank when they were."),
    pinned: t.array(t.string()).describe("The fixed-time jobs the plan went around, as text."),
    slots: t.array(
      t
        .object({
          name: t.string(),
          currentStart: t.string().describe('HH:mm, or "—" with no slot yet.'),
          proposedStart: t.string(),
          moves: t.boolean(),
          duration: t.string(),
          durationSource: t.string(),
          predictedEnd: t.string(),
          overruns: t.boolean(),
        })
        .named("OptimizeSlot"),
    ),
  })
  .named("OptimizePlan");

const LastNightReport = t
  .object({
    night: t.string().describe("yyyy-MM-dd."),
    nightText: t.string().describe('"Night of Thu 2026-11-19 (00:00 to 08:00)".'),
    canGoNext: t.boolean().describe("False on the latest night."),
    status: t.string().describe("A one-line summary, or why the night or its run history couldn't be read."),
    rows: t.array(
      t
        .object({
          name: t.string(),
          planned: t.string(),
          actualStart: t.string(),
          actualEnd: t.string(),
          lockWait: t.string(),
          outcome: t.string(),
          isProblem: t.boolean().describe("Missed, failed, abandoned or overran."),
        })
        .named("LastNightRow"),
    ),
  })
  .named("LastNightReport");

/** The one contract both sides are typed by: the renderer's host hooks and the backend's methods. */
export default defineContract({
  name: "MindAtticScheduler",
  namespace: "MindAttic.Scheduler.Contract",
  methods: {
    "scheduler.jobs.refresh": {
      params: t.object({}),
      result: t.object({ started: t.boolean().describe("False when a refresh was already running.") }),
      description: "Starts re-reading every job and its run history; scheduler.status.refreshing turns false when the list is in.",
    },
    "scheduler.job.setEnabled": {
      params: t.object({ ...JobParams, enabled: t.boolean() }),
      result: Outcome,
      timeoutMs: SCRIPT_TIMEOUT_MS,
      description: "Enables or disables a job (a manifest job through jobs.json and install.ps1). The error is on the job's row too.",
    },
    "scheduler.schedule.load": {
      params: t.object(JobParams),
      result: t.object({
        name: t.string(),
        schedule: ScheduleText,
        otherEntriesNote: t.string().describe("Says a job's further schedule entries are kept as they are; blank with none."),
      }),
      description: "What the schedule editor opens with: the job's first schedule entry.",
    },
    "scheduler.schedule.describe": {
      params: t.object({ form: ScheduleForm, cron: t.nullable(t.string()).describe("What was typed in the cron box; null after a form change.") }),
      result: ScheduleText,
      description: "Keeps the editor's form, cron text and preview in step as either is edited. Saves nothing.",
    },
    "scheduler.schedule.save": {
      params: t.object({ ...JobParams, form: ScheduleForm }),
      result: Outcome,
      timeoutMs: SCRIPT_TIMEOUT_MS,
      description: "Checks the form, writes jobs.json, runs install.ps1 and refreshes. On an error nothing has changed; the editor stays open.",
    },
    "scheduler.optimize.plan": {
      params: t.object({}),
      result: t.object({ plan: t.nullable(OptimizePlan), error: t.nullable(t.string()) }),
      timeoutMs: SCRIPT_TIMEOUT_MS,
      description: "Plans the night from scratch and holds the plan for scheduler.optimize.apply; raises event.dialog. Changes no job.",
    },
    "scheduler.optimize.apply": {
      params: t.object({}),
      result: Outcome,
      timeoutMs: SCRIPT_TIMEOUT_MS,
      description: "Saves the held plan, runs install.ps1 and refreshes. After an error the plan is still held, to try again.",
    },
    "scheduler.lastNight.load": {
      params: t.object({ night: t.nullable(t.string()).describe("yyyy-MM-dd; null, or a later night than the latest, means the latest.") }),
      result: LastNightReport,
      timeoutMs: SCRIPT_TIMEOUT_MS,
      description: "Each overnight job's planned slot next to what ran that night.",
    },
  },
  state: {
    "scheduler.jobs": t.object({ items: t.array(JobItem).describe("By name.") }),
    "scheduler.status": t.object({
      source: t.string().describe('Where the jobs come from, e.g. "Local Task Scheduler".'),
      historyStatus: t.string().describe("Where the run history comes from, or why it couldn't be read."),
      refreshing: t.boolean(),
      planning: t.boolean().describe("scheduler.optimize.plan is working."),
      error: t.nullable(t.string()).describe("Why the last refresh or plan failed."),
    }),
  },
  events: {
    dialog: t
      .object({ dialog: t.enum(["schedule", "optimize", "lastNight"]) })
      .describe("The host has a dialog to show. Only optimize is raised today, once a plan is held."),
  },
});
