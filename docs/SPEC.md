---
layer: spec
status: living
---
# MindAttic.Scheduler — Product specification

> The complete product, written down before it is built (owner, 2026-11-30, MAT-T360). Every epic, feature and
> story the finished product will have is listed here, built or not. The ticket tree mirrors this file one to one:
> every ID below is a ticket. Nothing gets built unless it is here, and anything taken out of here is closed wont-do
> in the tree. `docs/RELEASE.md` says which part of this the current milestone delivers.

## 1. Product definition
**In the ecosystem** (`docs/ECOSYSTEM.md` at the workspace root): Platform: owns **scheduled jobs** (every recurring job is declared in its manifest and nowhere else).

MindAttic.Scheduler is the one home for every scheduled job on the owner's PC. Each job is a line in `jobs.json`;
`install.ps1` makes Windows Task Scheduler match it; a run wrapper records every run in a SQL run log; overnight
jobs arrange themselves; apps add their own runtime jobs; a WPF dashboard shows and edits them all. It also keeps
the local databases safe: a nightly local SQL backup and a DbSync engine that copies every local database to a
remote SQL server. The finished product runs every job from current R: deploys, with no Azure leftovers, and copies
the databases off-site every night. An Electron edition of the dashboard is approved and will replace the WPF one (E10).

## 2. Scope boundary
### 2.1 In the product
- The manifest, `install.ps1`, quiet headless jobs, daemon restart.
- The run wrapper, run log with spooling, overnight arrangement and lock.
- Runtime jobs for apps and the jobs dashboard.
- The Electron jobs dashboard (`MindAttic.Scheduler.Electron.exe` over `MindAttic.Scheduler.UiHost`), which replaces
  the WPF dashboard after the owner signs off parity.
- Local SQL backup and off-site DbSync.
- The R: run menu.
### 2.2 Never in the product
- Running jobs on Linux or other machines (systemd timer provider, M.SCHD-T57, T59): it schedules one PC.
- An Azure job provider, Azure backups or Entra token code: Azure is decommissioned (MAT-T297).
- A C:-drive temp-cleanup job (M.SCHD-T28): the Orchestrator's disk-cleanup floor (M.ORCH-T1449) owns it.
- Its own cron daemon: Windows Task Scheduler fires the jobs.
- Owning a job's own logic: a job's script or exe lives in its own repo.
- Generic bughunt sweeps as tickets (M.SCHD-T56).
- Deciding GridGame.Nightly: GridGame's charter decides it (M.SCHD-T78).

## 3. Users and roles
- **The owner** edits `jobs.json` or the dashboard and reads last night's runs.
- **Apps** (Psst and others) add and cancel runtime jobs under their own owner folder.
- **Task Scheduler** fires the jobs; **the run log** keeps their history.

## 4. Requirements
Status is **built** (closed ticket, with evidence), **MS-n** (the milestone in §7 that delivers it) or
**unscheduled** (approved, not yet on a milestone).

### E1. Manifest and install — M.SCHD-T97 — built
#### F1.1 One manifest — M.SCHD-T98 — built
- **S1.1.1 Idempotent install** — M.SCHD-T99 — built
  As the owner, I want `install.ps1` to make Task Scheduler match `jobs.json`, so a job is one line to change.
  Acceptance: Given an unchanged manifest, when install runs again, then nothing changes. Evidence: `tests/install.Tests.ps1`.
- **S1.1.2 Retired jobs unregistered** — M.SCHD-T100 — built (M.SCHD-LAW-1).
- **S1.1.3 Manifest without jobs refused** — M.SCHD-T101 — built (M.SCHD-LAW-2).
- **S1.1.4 Quiet jobs** — M.SCHD-T102 — built
  Acceptance: Given any job, when it fires, then no window opens and no password or elevation is needed.
- **S1.1.5 Daemons restart up to 999 times** — M.SCHD-T51 — built. Evidence: b52ac18.

### E2. Run recording and arrangement — M.SCHD-T103 — built
#### F2.1 Run log — M.SCHD-T104 — built
- **S2.1.1 Every run recorded** — M.SCHD-T105 — built
  Acceptance: Given a wrapped job, when it ends, then start, end and exit code are in the run log and Last Run Result is accurate.
- **S2.1.2 Spool when the log is down** — M.SCHD-T106 — built (M.SCHD-LAW-3).
- **S2.1.3 Run log on any SQL Server** — M.SCHD-T107 — built. Evidence: 519732d.
#### F2.2 Overnight arrangement — M.SCHD-T108 — built
- **S2.2.1 Overnight jobs arrange themselves** — M.SCHD-T42 — built. Evidence: 8806562.
- **S2.2.2 One overnight job at a time** — M.SCHD-T109 — built.

### E3. Runtime jobs and dashboard — M.SCHD-T110 — built
#### F3.1 Runtime jobs — M.SCHD-T111 — built
- **S3.1.1 App-owned jobs** — M.SCHD-T112 — built
  As an app, I want `scheduler job add|cancel|list|status|enable|disable` under my own folder, so install.ps1 never touches my jobs.
#### F3.2 Jobs dashboard — M.SCHD-T113 — built
- **S3.2.1 Job list and schedule editor** — M.SCHD-T114 — built (M.SCHD-LAW-4).
- **S3.2.2 Optimize preview and last night** — M.SCHD-T115 — built.

### E4. Database copies — M.SCHD-T116 — built
#### F4.1 Local SQL backup — M.SCHD-T117 — built
- **S4.1.1 Every local database backed up nightly** — M.SCHD-T73 — built. Evidence: f5a463a.
#### F4.2 Incremental DB sync to the remote host — M.SCHD-T60 — built
- **S4.2.1 dbsync.json settings** — M.SCHD-T61 — built. Evidence: d4f2887.
- **S4.2.2 Change Tracking setup** — M.SCHD-T63 — built. Evidence: ed7bd99.
- **S4.2.3 One database, one run** — M.SCHD-T69 — built. Evidence: f25d0af.
- **S4.2.4 dbsync CLI** — M.SCHD-T70 — built. Evidence: 6d87f5d.
- **S4.2.5 Bootstrap a missing target** — M.SCHD-T72 — built. Evidence: 548f6e7.
- **S4.2.6 Job registered, disabled until a target exists** — M.SCHD-T71 — built. Evidence: 0d43ffa.
#### F4.3 Server databases backed up, and every database in reach — M.SCHD-T221
- **S4.3.1 Every mindattic-01 database backed up nightly into R:\Backups\Databases, failures reach the owner** — M.SCHD-T305
  Acceptance: Given the nightly job, when any database fails to back up or verify, then the run exits nonzero and Psst alerts the owner; every .bak passed RESTORE VERIFYONLY.
- **S4.3.2 Database CLI: db list, status, backup, sql** — M.SCHD-T306
  Acceptance: Given `mindattic-scheduler db`, then `list` shows every database on mindattic-01, localhost and LocalDB with size and last backup, `backup` forces a verified backup, and `sql` runs a batch, asking before any write unless `--yes`.

### E5. Deploy — M.SCHD-T118 — built
#### F5.1 Run menu — M.SCHD-T119 — built
- **S5.1.1 Deploy to R:** — M.SCHD-T120 — built. Evidence: dc84b95.

### E6. Jobs on current paths — M.SCHD-T79 — MS-61
#### F6.1 Daemon job runs the current Orchestrator — M.SCHD-T80 — MS-61
- **Orchestrator.Daemon runs MindAttic.Orchestrator.Daemon.exe from its current deploy** — M.SCHD-T22 (task)
  Acceptance: Given `install.ps1`, when it runs, then the task runs `MindAttic.Orchestrator.Daemon.exe`, not `MindAttic.Orchestrator.exe --daemon`.
#### F6.2 No C: deploy remains — M.SCHD-T81 — MS-61
- **C:\Apps\MindAttic.Scheduler deleted after nothing runs it** — M.SCHD-T77 (task)

### E7. Manifest is the truth — M.SCHD-T82 — MS-61
#### F7.1 Requested jobs registered — M.SCHD-T83 — MS-61
- **IdiotProof.AllDayMovers registered** — M.SCHD-T45 (task)
#### F7.2 Azure leftovers retired — M.SCHD-T84 — MS-61
- **Remove the Azure jobs (done); AzureJobProvider stub awaits owner-approved delete; EntraTokenCache stays (SchedulerDb and DbSyncSettings use it)** — M.SCHD-T85 (task)

### E8. Database copies are reliable — M.SCHD-T121 — MS-61
#### F8.1 Database sync proven on main — M.SCHD-T122 — MS-61
- **A row written after the start version arrives next run** — M.SCHD-T90 (fix)
- **Vectors in a temporal pair are copied exactly** — M.SCHD-T91 (fix)

### E9. Off-site database copies — M.SCHD-T123 — MS-137
#### F9.1 Remote target live — M.SCHD-T124 — MS-137
- **S9.1.1 Remote target configured** — M.SCHD-T125 — MS-137 (owner hands-on: the target and its login in Vault)
  Acceptance: Given the target in `dbsync.json`, when `dbsync --dry-run` runs, then every database reports configured.
- **S9.1.2 First full sync** — M.SCHD-T126 — MS-137 (requires T125)
  Acceptance: Given an empty target, when `dbsync --full` runs, then the schema is created and every table copied; a second run reports Unchanged.
- **S9.1.3 Nightly sync enabled** — M.SCHD-T127 — MS-137 (requires T126)
  Acceptance: Given the job enabled in `jobs.json`, when the night passes, then its run shows in the dashboard's Last-night view.
#### F9.2 Polish and release 1.1 — M.SCHD-T128 — MS-137
- **S9.2.1 Docs match 1.1** — M.SCHD-T129 — MS-137
- **S9.2.2 Owner signs off 1.1** — M.SCHD-T130 — MS-137 (owner hands-on)

### E10. Electron app — M.SCHD-T268 — unscheduled
As the owner, I want the jobs dashboard as an Electron app that works at least as well as the WPF one (MAT-T587), so
no XAML is left (MAT-T732). `MindAttic.Scheduler.Electron.exe` is Electron with a sandboxed React renderer on the
shared kit `@mindattic/electron-*`, over a headless .NET `MindAttic.Scheduler.UiHost` on
`MindAttic.Components.Electron.Host`. The app writes no shell, transport, theme or controls of its own; a control the
kit lacks is added to the kit first. It follows `mindattic-agent-standard/docs/ELECTRON-STANDARD.md`;
`docs/ELECTRON-PORT.md` lists the WPF app's callers, views and contract map.

The screens are the jobs grid with its toolbar and status bar, the schedule editor, the optimize preview and the
last-night report, at parity or better. The WPF status bar's "(Azure mirror: not yet available)" label is not carried
over. The CLI, `jobs.json` and the Task Scheduler jobs do not change.

#### F10.1 Callers and contract — M.SCHD-T318 — unscheduled
Acceptance: Given the WPF app, when the feature is done, then every caller is listed as kept, repointed or shimmed,
and `contract.ts` with its generated C# declares every method, state path and event the WPF UI uses.
- **Caller inventory in `docs/ELECTRON-PORT.md`** — M.SCHD-T319 (task) — built. Evidence: b51df5b.
- **`contract.ts` and the generated C#** — M.SCHD-T320 (task)

#### F10.2 Headless jobs model and UiHost — M.SCHD-T269 — unscheduled
- **S10.2.1 Jobs model runs without WPF** — M.SCHD-T270 — unscheduled
  Acceptance: Given the view models in `MindAttic.Scheduler.Core`, when the solution builds, then Core references no
  WPF and the WPF app still works on top of them. Task: M.SCHD-T271.
- **S10.2.2 UiHost serves the jobs model** — M.SCHD-T273 — unscheduled
  Acceptance: Given a running UiHost, when a client connects, then it reads the jobs state and can call every command
  in the contract. Task: M.SCHD-T275.
- **S10.2.3 The Electron app is in this specification** — M.SCHD-T276 — unscheduled
  Acceptance: Given this file, then E10 names the app's features and stories before the screens are built.
  Task: M.SCHD-T277.

#### F10.3 Electron app scaffold — M.SCHD-T278 — unscheduled
- **S10.3.1 The app starts and connects** — M.SCHD-T279 — unscheduled
  Acceptance: Given the app is started, then it opens the kit shell, starts or reuses the UiHost and renders its state.
  Tasks: M.SCHD-T281 (scaffold, built: af17eca), M.SCHD-T282 (connect to the UiHost).
- **The app carries the Scheduler's icon** — M.SCHD-T325 (task) — built. Evidence: f37f9c5.

#### F10.4 Jobs and schedules — M.SCHD-T283 — unscheduled
- **S10.4.1 Jobs grid** — M.SCHD-T284 — unscheduled
  As the owner, I want the jobs grid with its toolbar and status bar, so I see every job and enable or disable it.
  Task: M.SCHD-T285.
- **S10.4.2 Schedule editor** — M.SCHD-T286 — unscheduled
  Acceptance: Given a job whose schedule can be edited, when I save a valid schedule, then `jobs.json` is updated and
  installed; an invalid one keeps the dialog open with the error. Task: M.SCHD-T287.

#### F10.5 Overnight planning — M.SCHD-T288 — unscheduled
- **S10.5.1 Optimize preview** — M.SCHD-T289 — unscheduled
  Acceptance: Given a preview of the arranged night, when I apply it, then it is saved and installed, and the dialog
  cannot be closed while that runs. Task: M.SCHD-T290.
- **S10.5.2 Last-night report** — M.SCHD-T291 — unscheduled
  Acceptance: Given the run log, when I open Last night, then I see that night's runs with problems marked and can
  step to the previous and next night. Task: M.SCHD-T292.

#### F10.6 Desktop integration — M.SCHD-T321 — unscheduled
Acceptance: Given the WPF app reads no arguments and has no tray or deep links, then the Electron app adds only the
kit's standard single-instance lock, the `mindattic-scheduler` protocol and a `--tour` demo mode that changes no job.

#### F10.7 Build and release beside WPF — M.SCHD-T293 — unscheduled
- **S10.7.1 Electron ships beside WPF** — M.SCHD-T294 — unscheduled
  Acceptance: Given a release, then `R:\Apps\MindAttic.Scheduler\` holds the Electron app and UiHost beside the WPF
  exe and the CLI. Task: M.SCHD-T295.
- **One version for every Scheduler build** — M.SCHD-T326 (task) — built. Evidence: 22c29e8.

#### F10.8 Parity check and default switch — M.SCHD-T296 — unscheduled
- **S10.8.1 Parity recorded** — M.SCHD-T297 — unscheduled
  Acceptance: Given both apps, then a written check of the grid and every dialog is recorded. Task: M.SCHD-T298.
- **S10.8.2 Electron is the default** — M.SCHD-T299 — unscheduled (requires S10.8.1)
  Acceptance: Given the recorded parity check, then the default entry starts the Electron app and the WPF app is still
  installed (until F10.9). Task: M.SCHD-T300.

#### F10.9 Retire the WPF app — M.SCHD-T322 — unscheduled
Acceptance: Given the owner has signed off the parity check, then `src/MindAttic.Scheduler.Wpf`, its tests and its
`MindAttic.Components.Wpf` reference are deleted, and `beside` is removed from `.agent/publish.json`.

### Coordination
- **Scheduler follows the GridGame move** — M.SCHD-T94 — lives in GridGame.Unity's rename feature (GG-T2261).

## 5. Non-functional requirements
- Windows Task Scheduler on the user's Interactive token; no stored password, no elevation, no window.
- Core and CLI `net10.0`; WPF dashboard `net10.0-windows`; NUnit and Pester tests.
- Electron app: sandboxed renderer, talking to the UiHost over an authenticated loopback WebSocket (JSON-RPC 2.0);
  NUnit, `node --test` and Playwright tests.
- Logging never breaks a job; secrets and connection strings only through Vault or `dbsync.json` placeholders.

## 6. Interfaces and dependencies
**Platform repos used, by concern:** credentials and connection settings: MindAttic.Vault; the Orchestrator daemon it keeps running: MindAttic.Orchestrator; off-site database target: the Hetzner server (MindAttic.Agency MS-94); shipping: the run menu.

- Jobs call other repos' exes and scripts: Launcher, Orchestrator, IdiotProof, Prose, Tickets, JellyFinPoster,
  Unstuck, Automata.
- Apps use `scheduler job ...` for runtime jobs.
- DbSync reads the local SQL Server and writes the remote target (the Hetzner server, MAT-T221).

## 7. Release sequence
1. **MS-61** (active): every job runs from current paths, nothing points at retired infrastructure, main is green —
   epics E6, E7, E8.
2. **MS-137**: Scheduler 1.1, off-site database copies — epic E9, ending with polish and release. This is the
   finished product, apart from E10.
3. **Unscheduled**: the Electron app, epic E10. It is approved and on no milestone yet.

## 8. Change log
| Date | Change to scope | Ticket |
|---|---|---|
| 2026-11-30 | Specification written from README, BIBLE, jobs.json, code and the ticket history; DbSync test fixes added to MS-61; MS-137 added as the finishing milestone | MAT-T381 |
| 2026-11-30 | MAT-T462 single-source pass: 4 renamed (E8 Database copies are reliable, features as outcomes); single-feature E8 kept as the reliability outcome that MS-137 builds on; 3 requires added (daemon job waits on M.ORCH-T2360, off-site copies wait on Hetzner MAT-T221 and on T122) | MAT-T464 |
| 2026-12-23 | Electron app added as E10 (M.SCHD-T268, MAT-T587), including the MAT-T732 amendment that deletes the WPF dashboard after parity sign-off | M.SCHD-T277 |
