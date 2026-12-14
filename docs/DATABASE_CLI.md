# The database CLI (`mindattic-scheduler db`)

M.SCHD-T306. One command line for every database MindAttic has: the SQL Server on mindattic-01 (tailnet), this PC's
SQL Server (`localhost`) and LocalDB (`(localdb)\MSSQLLocalDB`). It lists them, says how fresh their backups are,
forces an immediate backup, and runs an emergency T-SQL batch.

It is part of the Scheduler's own CLI, `R:\Apps\MindAttic.Scheduler\mindattic-scheduler.exe` (built from
`src\MindAttic.Scheduler.Cli`).

## Commands

| Command | What it does |
| --- | --- |
| `db list [--server mindattic-01\|local\|localdb] [--json]` | Every database on every server: state, size and the newest backup under `R:\Backups\Databases`. A server that can't be reached is listed as `UNREACHABLE` and the exit code is 1. |
| `db status` | The Scheduler's run-log database and spool, the last result of `Sql.BackupServerNightly`, `Sql.BackupLocalNightly` and `Orchestrator.Mesh.Backup`, then each server: up or down, version, size, and which online databases have no backup in the last 26 hours. Exit 1 when anything is down. |
| `db backup --all` | Backs up every database now: every mindattic-01 database, then every local SQL Server and LocalDB database. |
| `db backup <name>...` | Backs up just those databases now. |
| `db sql <name> "<T-SQL>" [--yes] [--timeout <seconds>] [--json]` | Runs one batch and prints every result set (or JSON). Default timeout 120 seconds. |
| `db migrate`, `db flush` | Unchanged: the Scheduler's own run-log schema and spool. |

A `<name>` is a database name (`Prose`), a Vault Databases entry name (`IdiotProofHistory` means
`IdiotProof_History` on mindattic-01) or `server:database` (`localdb:Prose`, `local:MindAttic.Tickets`,
`mindattic-01:ThinkTank`). A bare name on more than one server means mindattic-01, the live server; the CLI says so
on stderr. Use the `server:` form for a local copy.

## Backups

`db backup` runs the nightly scripts themselves, on the same console: `scripts\Backup-ServerSql.ps1` for mindattic-01
and `scripts\Backup-LocalSql.ps1` for the local servers, each with `-Only` when names are given. So a forced backup is
exactly the nightly one: the same folders, `RESTORE VERIFYONLY ... WITH CHECKSUM` before a file is kept, and the same
retention. A database that fails is named in a `FAILED` line and the exit code is 1. A forced run sends no Psst alert
(the nightly jobs do).

Every database backup is under `R:\Backups\Databases` (M.SCHD-T305):

| Folder | Written by | Layout |
| --- | --- | --- |
| `mindattic-01\` | `Sql.BackupServerNightly`, `db backup` | `<repo>\<yyyyMMdd>\<db>.bak`; `logs\backup-<yyyyMMdd>.log` |
| `local\` | `Sql.BackupLocalNightly`, `db backup` | `localhost\<db>\<db>_<stamp>.bak`, `localdb__MSSQLLocalDB\<db>\...`; `logs\` |
| `mesh\` | `Orchestrator.Mesh.Backup` (MindAttic.Orchestrator) | `tickets-<stamp>.bak`, `mesh-<stamp>.bak`, `log\*.trn`, `mesh-backup.log` |

Each job prunes only its own folder. `MINDATTIC_DB_BACKUP_ROOT` moves the root for the CLI.

## Emergency SQL

A batch that can change anything (`INSERT`, `UPDATE`, `DELETE`, `MERGE`, DDL, `EXEC`, `KILL`, `DBCC`, `SELECT ... INTO`
and the like; comments and string literals are ignored when checking) shows the batch and asks for the database's
name to be typed back before it runs. `--yes` skips the question; without a console (a script, a pipe) a write is
refused unless `--yes` is given. Plain reads run straight away.

```powershell
mindattic-scheduler db sql mindattic-01:Prose "SELECT TOP 10 * FROM sys.dm_exec_requests"
mindattic-scheduler db sql MindAttic.Tickets "KILL 73" --yes
```

## Credentials

Nothing is stored in this repo and no secret is printed. mindattic-01 is reached through the MindAttic Vault Databases
bucket (`%APPDATA%\MindAttic\Databases\providers.json`): the server-level entry `mindattic-01-admin` lists every database
and sizes, and `db sql` uses the database's own entry when the Vault has one (its owner login), else that server-level
login. The local SQL Server and LocalDB use Windows authentication.
