---
layer: plan
status: living
ticket: M.SCHD-T319
---
# Electron port: callers and views

The caller inventory for rewriting the jobs dashboard `src/MindAttic.Scheduler.Wpf` (`MindAttic.Scheduler.Desktop.exe`)
as `src/MindAttic.Scheduler.Electron` (`MindAttic.Scheduler.Electron.exe`, backend `MindAttic.Scheduler.UiHost.exe`),
epic M.SCHD-T268, taken 2026-12-19 under `mindattic-agent-standard/docs/ELECTRON-STANDARD.md` section 6. Every caller
below is **kept** (the UiHost or the kit keeps it working unchanged), **repointed** (changed to name the Electron app,
by the task named) or **shimmed** (a `MindAttic.Scheduler.Desktop.exe` forwarder from
`MindAttic.Components.Electron.Shim`).

Searched: every repo under `D:\Projects\MindAttic` (`bin`, `obj`, `node_modules` left out), the shortcuts under
`R:\Apps`, the Desktop and the Start Menu, Auto.GamePlay's TourGroup, this repo's `jobs.json`, the Launcher's
`%APPDATA%\MindAttic\MindAttic.Launcher\settings.json` and the `%APPDATA%` / `%LOCALAPPDATA%` `MindAttic` folders.

The dashboard is a plain, manually started window (`App.xaml.cs:5`): no daemon, no tray. The jobs themselves run
through `mindattic-scheduler.exe` (the CLI) and Windows Task Scheduler; neither changes in the port, and nothing
outside this repo starts the dashboard except the TourGroup and the MindAttic Apps shortcut.

## Exe name

| Caller | Where | Uses | Verdict |
|---|---|---|---|
| Run menu and deploy | `run.ps1:45` (`Exe = 'MindAttic.Scheduler.Desktop.exe'`), `:46-48` (`Plan` dotnet: the WPF csproj and the CLI csproj) | the exe name; Run Debug and Run Release start it | repointed in this repo, Release feature (M.SCHD-T293/T295): `Exe = 'MindAttic.Scheduler.Electron.exe'`, `.agent/publish.json` with `MindAttic.Scheduler.Wpf.csproj` in `beside`; the CLI stays in the plan |
| Redeploy PreBuild | `run.ps1:54-70` | renames running `mindattic-scheduler.exe` job wrappers aside (`*.old`); never touches the dashboard | kept: names the CLI only, the port does not change it |
| MindAttic Apps folder shortcut | `R:\Apps\MindAttic Apps\MindAttic.Scheduler.lnk` (target `R:\Apps\MindAttic.Scheduler\MindAttic.Scheduler.Desktop.exe`, working folder `R:\Apps\MindAttic.Scheduler`), written by `mindattic-agent-standard/shared/refresh-shortcuts.ps1` from run.ps1's `Exe` | the exe | kept: follows run.ps1's `Exe` on the next refresh |
| TourGroup entry `MindAttic.Scheduler` | `Auto.GamePlay/tours/mindattic.tourgroup.json:778-799` (`kind: "app"`, `exe` at `:785`, `softwareRender: true`, `seconds: 80`, `startupTimeoutSeconds: 60`) | starts the deployed exe from `R:\Apps\MindAttic.Scheduler` | repointed: a proposed task in Auto.GamePlay, filed with this repo's Release feature: `kind: "electron"`, `exe: MindAttic.Scheduler.Electron.exe`, drop `softwareRender`, `stops` unchanged (see Tour ids below) |
| Repo docs | `docs/BIBLE.md:14`, `:28`, `:52`, `:61`, `:88`; `docs/overview.md:37-39`, `:158`; `docs/SPEC.md:17`, `:130`; `docs/RELEASE.md:13`, `:49`; `MindAttic.Scheduler.slnx:4` | the exe and project names | repointed in this repo, Release feature (docs), and the parity-and-retire task M.SCHD-T322 (slnx) |
| MindAttic.Docs mirror | `MindAttic.Docs/MindAttic.Scheduler/index.md:38`, `MindAttic.Docs/MindAttic.Scheduler/docs/BIBLE.md:24`, `:48`, `:57` | copies of this repo's docs | kept: regenerated from this repo's docs |
| Ticket history | `MindAttic.Tickets/data/dump/11-ticket_descriptions-00.sql:45985-46217`, `06-tickets-00.sql:17501-17687` | ticket text naming the WPF project | kept (history) |
| Electron standard order table | `mindattic-agent-standard/docs/ELECTRON-STANDARD.md:180` | the repo name only | kept |
| Launcher entry `MindAttic.Scheduler` | `%APPDATA%\MindAttic\MindAttic.Launcher\settings.json:1214-1225` | repo path, `runCommand: null`; no exe | kept |

No other repo's code, script or job starts `MindAttic.Scheduler.Desktop.exe`, so no shim is needed: the shortcut
follows run.ps1, and the TourGroup entry is repointed. `jobs.json` has no job for the dashboard (its jobs run the CLI;
`jobs.json:142` mentions "the dashboard" meaning the Orchestrator's, not this one). No Start Menu or Desktop shortcut
names the dashboard.

## Command-line switches

None. `App.xaml:5` starts `MainWindow.xaml` through `StartupUri`; there is no `OnStartup` and no argument is read.
run.ps1's Run Debug passes extra arguments through, but the dashboard ignores them. The Electron app adds only the
standard `--tour` (Desktop integration, M.SCHD-T321).

Two environment variables reach the dashboard through Core and stay with the UiHost: `MINDATTIC_SCHEDULER_REPO`
(`src/MindAttic.Scheduler.Core/SchedulerPaths.cs:10`, `:19-20`, the checkout holding `jobs.json`, `scheduler.ps1` and
`install.ps1`; default `<workspace>\MindAttic.Scheduler`) and `MINDATTIC_SCHEDULER_SQL`, the run-log connection override read by
`SchedulerDb.FromEnvironment` (`SchedulerDb.cs:16`, `:52-57`). Kept: the UiHost reads both the same way.

## Mutex, pipes, protocol, app bus, Vault

| What | Where | Verdict |
|---|---|---|
| Single instance | none: the WPF dashboard has no mutex, two copies can run | the kit's single-instance lock is new; no caller depends on two copies |
| Mutex `Local\MindAttic.Scheduler.Spool` | `src/MindAttic.Scheduler.Core/RunLog.cs:43`, `:201-209`; guards the run-log spool file, taken by the CLI when it writes | kept: Core, unchanged; the UiHost only reads the run log |
| Vault settings app `Scheduler` | `src/MindAttic.Scheduler.Core/SchedulerVaultSettings.cs:11-16`; file `%LOCALAPPDATA%\MindAttic\Scheduler\settings.json` (+ `settings.manifest.json`); loaded by the CLI (`src/MindAttic.Scheduler.Cli/RunCommand.cs:27`), never by the dashboard | kept: not a dashboard setting; the UiHost does not need it |
| Run-log database | `SchedulerDb.FromEnvironment()` (`SchedulerDb.cs:52-53`): env var, else `%APPDATA%\MindAttic\MindAttic.Scheduler\database.json` (`SchedulerPaths.cs:39-40`), else the Vault Databases entry; used at `MainViewModel.cs:107`, `:133`, `LastNightViewModel.cs:108` | kept in the UiHost |
| Local state | `%LOCALAPPDATA%\MindAttic\Scheduler\arrangement.json` (`SchedulerPaths.cs:33`), read by Last night and written by Optimize Apply | kept in the UiHost |
| Scripts | `scheduler.ps1` (list, enable, disable) and `install.ps1` (apply), run by `LocalTaskSchedulerProvider.cs:18-19`, `:73` and `Arranger.cs:111-112` | kept in the UiHost |

No named pipe, no `x://` protocol and no app-bus source. The Electron app gets the kit's single-instance lock and the
protocol `mindattic-scheduler`; neither has an old caller.

## Tour ids

The TourGroup entry (`Auto.GamePlay/tours/mindattic.tourgroup.json:787-798`) names its stops by text, never by
`x:Name` or `AutomationId`:

| Stop | Line | WPF element | Electron requirement |
|---|---|---|---|
| `Refresh` | `:788` | main toolbar **Refresh**, `MainWindow.xaml:28` | a button with accessible name `Refresh` on the jobs page; it re-reads the job list only |
| `~6s` | `:789` | wait | |
| `Last night` | `:790` | **Last night**, `MainWindow.xaml:32` | accessible name `Last night`; opens the Last night view in the same renderer (a page or in-page panel, not a second `BrowserWindow`), so the runner's CDP surface sees the next stops |
| `~5s` | `:791` | wait | |
| `Previous night` (twice) | `:792`, `:794` | **◀ Previous night**, `LastNightWindow.xaml:16` | accessible name exactly `Previous night` (the arrow is decorative, `aria-hidden`) |
| `~5s`, `~4s` | `:793`, `:795` | waits | |
| `Next night` | `:796` | **Next night ▶**, `LastNightWindow.xaml:17` | accessible name exactly `Next night` |
| `~4s` | `:797` | wait | |

While the Last night view is open the jobs page's **Refresh** and the Last night **Refresh** (`LastNightWindow.xaml:18`)
would share a name; the tour clicks `Refresh` before Last night opens, so the jobs page's button must be the one found
first (the Last night view is not in the DOM until it opens). The tour only reads: it never enables, disables, edits,
optimizes or applies, and under `--tour` the UiHost refuses `setEnabled`, `setSchedule` and `optimize.apply`.

No `x:Name` or `AutomationProperties.AutomationId` exists in any of the four windows, and no test or doc names one.
Elements a click reaches keep their WPF texts as accessible names: `Refresh`, `Optimize…`, `Last night`, `Edit…`,
`Previous night`, `Next night`, `Apply`, `Cancel`, `OK`, the radio texts `Repeat every`, `Daily, at a fixed time
(pinned)`, `Overnight (auto-arranged)`, `At logon`, and the day checkboxes `Mon` to `Sun`.

## Code-behind to contract

The mapping proposed before the contract was written. The contract as built is `docs/electron/CONTRACT.md`
(M.SCHD-T275); where a name or shape differs below, that page is right.

| WPF | Contract | Notes |
|---|---|---|
| `MainViewModel.Refresh` / `RefreshAsync` (`MainViewModel.cs:72-95`), `provider.List` | `scheduler.jobs.refresh` | runs `scheduler.ps1` off the UI thread; then loads history |
| `Jobs` rows (`JobRowViewModel.cs:27-34`: name, description, scheduleHuman, state, source, canEditSchedule, nextRun, lastRun) | state `scheduler.jobs` (`items[]`, `refreshing`, `error`) | `FormatLocal` (`:79-80`) and `SourceText` formatting move to the renderer or Core |
| `SourceName` (`MainViewModel.cs:36`) | state `scheduler.jobs` (`source`) | "Local Task Scheduler" |
| `LoadHistoryAsync` (`MainViewModel.cs:98-121`), `JobRowViewModel.History`, `LastResult`, `UsualDuration` (`:37-51`) | state `scheduler.history` (`status`, `byJob{ lastResult, usualDuration }`) | generation check stays in the UiHost; the "(Azure mirror: not yet available)" label (`MainWindow.xaml:13`) is renderer-only |
| `JobRowViewModel.Enabled` setter (`:57-77`), `provider.SetEnabled` | `scheduler.jobs.setEnabled { name, enabled }` | per-row `busy` and `error` in `scheduler.jobs.items[]`; the checkbox snaps back on failure. Changes a real job: refused under `--tour` |
| `EditScheduleCommand` / `OpenScheduleEditor` (`MainViewModel.cs:59-62`, `:156-168`) | renderer opens the editor with the row's `scheduleRaw` (in `scheduler.jobs.items[]`) | |
| `ScheduleEditorViewModel` builder to cron and back (`ScheduleEditorViewModel.cs:31-115`, `CronTranslator.ToHumanText`, `TryParse`) | `scheduler.schedule.describe { entry \| cron }` returning `{ entry, cron, human, cronError, otherEntriesNote }` | the view model moves to Core in the Headless core feature; the renderer keeps only field state |
| `ScheduleEditorViewModel.TrySave` / `Validate` (`:122-138`), `ScheduleEditorWindow.Ok_Click` (`ScheduleEditorWindow.xaml.cs:18-22`) | `scheduler.schedule.validate { entry, otherEntries }` returning `{ saveError \| schedule }` | the dialog stays open on an error |
| `provider.SetSchedule` (`MainViewModel.cs:164`) | `scheduler.jobs.setSchedule { name, schedule }` | patches `jobs.json` then runs `install.ps1`; refreshes; refused under `--tour` |
| `OptimizeCommand` / `OptimizeAsync` (`MainViewModel.cs:65-66`, `:123-142`), `Arranger.Plan(optimize: true)` | `scheduler.optimize.plan` returning the preview, state `scheduler.optimize` (`planning`) | the toolbar "Planning the night…" text reads `planning` |
| `OptimizePreviewViewModel` (`Slots`, `Pinned`, `Fits`, `Summary`, `GapText`, `DatabaseNote`; `OptimizePreviewViewModel.cs:8-74`) | the `scheduler.optimize.plan` result | held by the UiHost until apply or cancel |
| `ApplyCommand` / `ApplyAsync` (`:88-115`), `Arranger.Save` + `Arranger.Install` | `scheduler.optimize.apply`, state `scheduler.optimize` (`applying`, `applyError`), event `optimizeApplied` | refused under `--tour`; the renderer refreshes the jobs on `optimizeApplied` |
| `OptimizePreviewWindow.OnClosing` (`OptimizePreviewWindow.xaml.cs:23-27`) | renderer-only: Cancel and close are disabled while `applying` | install.ps1 must not run unseen |
| `OptimizePreviewWindow.Cancel_Click` (`:20`), `ScheduleEditorWindow.Cancel_Click` (`:24`) | renderer-only: close the dialog; `scheduler.optimize.cancel` drops the held plan | |
| `LastNightCommand` / `OpenLastNight` (`MainViewModel.cs:69`, `:144-154`) | renderer-only: open (or bring forward) the Last night view | |
| `LastNightViewModel.LoadAsync` / `Build` (`LastNightViewModel.cs:76-117`), `NightReport.Build` | `scheduler.night.load { night }`, state `scheduler.night` (`night`, `nightText`, `canGoNext`, `rows[]`, `status`, `loading`) | rows carry `isProblem`; `Summarize` (`:119-128`) moves to Core |
| `PreviousCommand`, `NextCommand`, `RefreshCommand` (`LastNightViewModel.cs:72-74`) | `scheduler.night.load` with `night ± 1` or the same night | `canGoNext` from `NightReport.DefaultNight` |
| Errors (`MainViewModel.Error`, `:38-48`) | state `scheduler.jobs` (`error`) | the red status-bar text |

## Views

| View | XAML lines | Code-behind lines | Notes |
|---|---|---|---|
| `src/MindAttic.Scheduler.Wpf/MainWindow.xaml` | 84 | 15 | the jobs grid (12 columns, enabled checkbox and Edit… per row), toolbar (Refresh, Optimize…, Last night, planning text) and status bar (source, mirror label, history status, error); one Screens task (M.SCHD-T285) |
| `src/MindAttic.Scheduler.Wpf/ScheduleEditorWindow.xaml` | 71 | 25 | "Edit schedule" modal, `Width="420"`, `SizeToContent="Height"`, not resizable, centred on the owner; M.SCHD-T287 |
| `src/MindAttic.Scheduler.Wpf/OptimizePreviewWindow.xaml` | 82 | 28 | "Optimize overnight jobs" modal, 760 x 520, centred on the owner; M.SCHD-T290 |
| `src/MindAttic.Scheduler.Wpf/LastNightWindow.xaml` | 45 | 14 | "Last night", modeless (one at a time), 820 x 480, centred on the owner; M.SCHD-T292 |
| `src/MindAttic.Scheduler.Wpf/App.xaml` | 35 | 6 | resources only (theme, `MaButton` style, `BooleanToVisibilityConverter`); deleted with the WPF project |

Supporting code, in `src/MindAttic.Scheduler.Core/Ui` since M.SCHD-T271 (line numbers here are from before it):
771 lines (`MainViewModel.cs` 169, `ScheduleEditorViewModel.cs` 240,
`LastNightViewModel.cs` 130, `OptimizePreviewViewModel.cs` 116, `JobRowViewModel.cs` 81, `Display.cs` 24,
`ScheduleKind.cs` 11). `Converters/EnumMatchConverter.cs` (14) stays in the WPF project.

MainWindow (`MainWindow.xaml:5`): title `MindAttic Scheduler`, `Width="1180"`, `Height="640"`, no `MinWidth` or
`MinHeight`, resizable, default startup location. That is
`createApp({ window: { title: 'MindAttic Scheduler', width: 1180, height: 640 } })`; the WPF window sets no minimum, so
none is carried over (the grid's fixed columns sum to 1,475 px plus the star Error column, so it scrolls
sideways at the default width as it does today).
