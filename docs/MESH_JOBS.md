# Mesh jobs: every node runs the Scheduler (M.SCHD-T150)

The Orchestrator mesh (MindAttic.Orchestrator `docs/MESH_ARCHITECTURE.md`, `docs/MESH.md`) is a set of machines sharing
one mesh database. The Scheduler is installed on every node from the same `jobs.json`, so each machine runs its own upkeep,
and each job says, with its **scope**, which nodes do the work at each firing.

## Scopes

| `scope` | Runs on | Examples |
|---|---|---|
| `machine` (default; also when `scope` is missing) | every node, each its own copy | Orchestrator.Daemon, UnstuckTaskbar, Lghub.LeakGuard, Sql.BackupLocalNightly, Scheduler.Arrange |
| `pinned` + `"pin": "<machine>"` | only the named machine; the job's data lives there | IdiotProof.*, Prose.GLMZ.Wiki.Sync, JellyFinPoster.Refresh, Automata.Tick, Convergence.Nightly (pinned to `snowcrash`) |
| `mesh` | exactly one node per firing: the one granted the job's lease | Orchestrator.Mesh.Backup / LogPull / RestoreTest, Tickets.Reconcile, MindAttic.Docs.Wiki.Sync |

```json
{ "name": "Prose.GLMZ.Wiki.Sync", "scope": "pinned", "pin": "snowcrash", ... }
{ "name": "Tickets.Reconcile", "scope": "mesh", ... }
```

A `pin` alone means `pinned`. A machine is named as the mesh names it: the `Machine` of
`%APPDATA%\MindAttic\Mesh\database.json`, else the computer's name in lower case (`snowcrash` for the main rig).
A scope the reader doesn't know, or `pinned` with no `pin`, runs as a machine job and notes the problem: a typo never
stops a job (install.ps1 is the manifest's validator and rejects both).

## Pinned jobs: registered everywhere, skipped off the pin

Every node registers every job, and `run` skips a pinned job on any machine but its pin. The choice, over not registering
it there:

- one `jobs.json` and one install on every node: nothing per-machine to keep in step;
- moving a pin (the data moved, or the pinned machine is gone for good) is one `jobs.json` edit that takes effect at the
  next firing on every node, with no reinstall anywhere, since `run` reads the scope when the job fires;
- Task Scheduler and the dashboard on every node show the job, so "pinned to snowcrash" is visible where it doesn't run.

The cost is a firing that exits at once on the other nodes (exit 0, not recorded as a run, one line in `mesh-jobs.log`).

The exception is a job install.ps1 doesn't run through the wrapper: a `keepRunning` daemon (Prose.GLMZ.Wiki.Sync) or a
GUI-subsystem program. Nothing could skip it at firing time, so install.ps1 registers it **disabled** on every machine
but its pin. For the same reason a mesh job must run through the wrapper: install.ps1 refuses a mesh job that is a
daemon, a GUI program, or on a node with no wrapper installed.

## Mesh jobs: one fenced lease per firing

A mesh job's firing goes to whichever node first takes its lease, a row of the Orchestrator's `mesh_claims` table keyed
`SCHED_JOB:<JOB NAME>` (upper case; the key column is 64 characters, so a job name has 54). It is fenced exactly as the
ticket claims are (`Mesh/MeshClaims.cs`, mesh schema v4):

- one conditional `UPDATE` on the database's own clock grants it, so two nodes firing at once can't both win and no node's
  clock matters;
- every grant bumps the row's generation, whose high 32 bits are the restore epoch (`mesh_meta.restore_epoch`): renewing
  and finishing name the generation held, so a node whose lease was re-granted elsewhere, or granted before a restore, is
  fenced and touches nothing;
- a claim whose answer was lost is sent again under the same `request_id`, which the database takes as the same grant.

On top of the ticket rule a firing is remembered. Once a node is granted the job, no node is granted it again for the
**firing window**, so the other nodes' copies of the same firing skip even after the winner finished. While running,
the winner renews every third of the lease; when the command ends it marks the row finished (`expires = renewed`, holder
kept), so a skip can say where it ran:

```
2026-12-03 02:00:04 -05:00 Orchestrator.Mesh.Backup ran on snowcrash at 02:00; skipped here
2026-12-03 02:00:03 -05:00 Tickets.Reconcile is running on laptop (since 02:00); skipped here
2026-12-03 02:00:41 -05:00 Orchestrator.Mesh.Backup already ran here at 02:00 this firing; skipped
```

If the winner dies mid-run it stops renewing: once the lease and the grace have passed (counted from the later of the
expiry and the mesh's `recovered_at`, as for tickets), the next firing, or a retry of this one past the window, runs on
another node.

If the shared database can't be reached, `run` asks again up to the retry count, then skips this firing and exits **75**,
so Task Scheduler shows a firing that may have run nowhere. A node with no mesh config is a mesh of one: its mesh jobs
just run.

Skips and lease trouble are written to stderr and `%LOCALAPPDATA%\MindAttic\Scheduler\mesh-jobs.log`; a skip isn't
recorded in the run log, so durations and last results stay those of real runs.

## Settings (MindAttic Vault, Scheduler tab, per machine)

`%LOCALAPPDATA%\MindAttic\Scheduler\settings.json`, seeded with these defaults on first use:

| Setting | Default | Meaning |
|---|---|---|
| `MeshLeaseMinutes` | 10 | How long a running node holds the lease before it must renew (renewed every third of it). |
| `MeshGraceMinutes` | 5 | After a lapsed lease (or an outage), how long before another node may take the job. |
| `MeshFiringWindowMinutes` | 10 | After a grant, how long no node is granted the job again. A job with an `every` interval uses at most half its shortest interval, so its next firing on the same machine is never taken for the same one (M.SCHD-T157). |
| `MeshClaimRetries` | 3 | More attempts when the shared database is unreachable (also the lost-answer resends). |
| `MeshClaimRetryDelaySeconds` | 30 | Wait between those attempts. |
| `MeshConnectTimeoutSeconds` | 5 | One connect to the shared database. |

## Connection

The lease reads the Orchestrator's `%APPDATA%\MindAttic\Mesh\database.json` (`SqlServer`, `Machine`;
`MINDATTIC_MESH_SQLSERVER` overrides the connection). setup-node writes that file with the server certificate pinned
(`server-cert.pem`, `TrustServerCertificate=False`) and the login's password sealed beside it in `sql-login.json`
(`Login`, `Protected` = DPAPI for this Windows user, M.SCHD-T154): a connection string with a `User ID` and no `Password`
gets the password in memory when the sealed login is that user, and one that already holds its password is used as
written. The Scheduler never prints it, logs it, or keeps a copy.

## Schema

No new table and no DDL. The lease is a `mesh_claims` row, and `mesh_claims`, `mesh_state` and `mesh_meta` are the
Orchestrator's mesh schema v4, already on the shared server and every node. The Scheduler never creates or alters them.

On the Orchestrator side (M.SCHD-T153: M.ORCH-T2675, M.ORCH-T2676), the daemon's lease pass (`MeshLeases.Pass`) and the
peers view (`MeshPeers.Read`) skip `SCHED_JOB:` keys as they skip `DUMP_COMMIT:`, and setup-node (so the node installer)
deploys the Scheduler on every node and runs its install.ps1. On a node running an Orchestrator older than that, the
daemon leaves a mesh job lease alone for its first 200 minutes (20 leases) only.

## Rollout

1. M.SCHD-T151: the scope model, the lease, `run` honouring scope, these settings, this note, tests.
2. M.SCHD-T152: `scope`/`pin` on every job in `jobs.json`, and install.ps1 validating and enforcing them.
3. M.SCHD-T153: the Orchestrator changes above.
4. Each node picks the Scheduler up at its next setup-node run.
