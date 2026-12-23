---
layer: reference
status: living
ticket: M.SCHD-T275
---
# UiHost contract

What `MindAttic.Scheduler.UiHost.exe` serves to the Electron app: its methods, state paths and events. The source is
`src/MindAttic.Scheduler.Electron/contract.ts`, which documents every field and types both sides; the UiHost build
regenerates `src/MindAttic.Scheduler.UiHost/Contract/` from it. Change `contract.ts` first, then this page.

The host runs the same view models as the WPF dashboard (`src/MindAttic.Scheduler.Core/Ui`) over
`LocalTaskSchedulerProvider`. Changes to them run one at a time, so two edits of `jobs.json` never overlap; a call made
during another's `install.ps1` waits for it.

## Connecting

The transport is the kit's (JSON-RPC 2.0 over an authenticated loopback WebSocket, `MindAttic.Components`
`docs/electron/PROTOCOL.md`). The host writes `uihost.json` (address) and `uihost.token` to
`%LOCALAPPDATA%\MindAttic\Scheduler\`, and one host runs per user. Its log is MindAttic.Log's `Scheduler`.

`MINDATTIC_SCHEDULER_REPO` and `MINDATTIC_SCHEDULER_SQL` work as they do for the WPF dashboard.

## Methods

A method marked "error in the result" returns `{ error }`: text to show the user, or null when it worked. A job is named
by `id`, its Task Scheduler path (`scheduler.jobs` items carry it), because two owners may use one job name.

| Method | Params | Result | What it does |
|---|---|---|---|
| `scheduler.jobs.refresh` | none | `{ started }` | Starts re-reading the jobs, then their run history. `started` is false when a refresh was already running. |
| `scheduler.job.setEnabled` | `{ id, enabled }` | error in the result | Enables or disables a job; a manifest job through `jobs.json` and `install.ps1`. |
| `scheduler.schedule.load` | `{ id }` | `{ name, schedule, otherEntriesNote }` | What the schedule editor opens with. `schedule` is `{ form, cron, cronError, preview }`. |
| `scheduler.schedule.describe` | `{ form, cron }` | `{ form, cron, cronError, preview }` | Keeps the form, the cron text and the preview in step: send `cron: null` after a form change, or the typed text. Saves nothing. |
| `scheduler.schedule.save` | `{ id, form }` | error in the result | Checks the form, writes `jobs.json`, runs `install.ps1` and refreshes. If `install.ps1` fails, `jobs.json` is put back. |
| `scheduler.optimize.plan` | none | `{ plan, error }` | Plans the night from scratch, holds the plan and raises `event.dialog`. Changes no job. |
| `scheduler.optimize.apply` | none | error in the result | Saves the held plan to `arrangement.json`, runs `install.ps1` and refreshes. After an error the plan is still held. |
| `scheduler.lastNight.load` | `{ night }` | `{ night, nightText, canGoNext, status, rows }` | One night's planned slots next to what ran. `night` is `yyyy-MM-dd`; null means the latest. |

The calls that run a script have a 5-minute timeout. Cancelling a call, or its timing out, does not stop a script that
has started.

These come back as JSON-RPC errors instead:

| Code | When |
|---|---|
| 1002 not found | The `id` is no longer in the list, or `optimize.apply` has no held plan. |
| 1004 refused | `schedule.load` or `schedule.save` on a runtime job. |
| 1005 busy | `optimize.plan` or `optimize.apply` while one is already running. |
| -32602 invalid params | A param is missing or malformed, such as a `night` that isn't a date. |

## State

| Path | Shape | Notes |
|---|---|---|
| `scheduler.jobs` | `{ items[] }` | The grid's rows by name: `id`, `name`, `description`, `schedule`, `enabled`, `state`, `source`, `canEditSchedule`, `nextRun`, `lastRun`, `lastResult`, `usualDuration`, `busy`, `error`. Empty until the first refresh ends. |
| `scheduler.status` | `{ source, historyStatus, refreshing, planning, error }` | The status bar and the toolbar's busy states. `error` is the last refresh's or plan's. |

## Events

| Event | Payload | When |
|---|---|---|
| `event.dialog` | `{ dialog }` | The host has a dialog to show. `optimize`: a plan is held, the same one `optimize.plan` returns. `schedule` and `lastNight` are reserved; the renderer opens those itself. |
