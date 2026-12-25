# Backing up mindattic-01 (Sql.BackupServerNightly)

M.SCHD-T221, MAT-T590, MAT-T850. The `Gadfly*` and KnowYourMech databases on the SQL Server on mindattic-01 (SQL
Server 2025 Express on Linux) are backed up to SnowCrash each night by the Scheduler job `Sql.BackupServerNightly`,
which runs `scripts\Backup-ServerSql.ps1 -Include "Gadfly*,KnowYourMech"`. The other databases moved to localhost
(`Sql.BackupLocalNightly`); their last server backups stay under `mindattic-01\`. Run by hand without `-Include`
(or `mindattic-scheduler db backup --all`), the script takes every online database on the server.

## How it works

- The job connects over the tailnet to the server's key-only `sshd` on port 2222. This is the same sshd the mesh
  backup uses (MindAttic.Orchestrator `docs/MESH_OPERATIONS.md`).
- It authenticates with its own key, `%USERPROFILE%\.ssh\mindattic-db-backup`. That key's entry in the server's
  authorised keys is `restrict,command="/usr/local/sbin/mindattic-db-backup-stream"`, so it can run that one script
  and nothing else. The mesh-backup key and its forced command are not touched.
- The forced command (repo copy: `scripts\server\mindattic-db-backup-stream`; no secrets in it) understands three
  requests:
  - `list`: every online user database. Linux `model_*` artefacts and `*Tests_<date>_*` scratch databases are
    skipped.
  - `backup <db>`: takes a native `BACKUP DATABASE ... WITH INIT, FORMAT, CHECKSUM, COPY_ONLY` to
    `/var/opt/mssql/backup/rig/<db>.bak`, streams it, then deletes the server's copy. Because it is `COPY_ONLY`, the
    server's own log chain (the mesh log backups) is untouched.
  - `counts <db>`: prints `schema.table|rows` for every table.

  It reads the `sa` password the same way `mesh-backup-stream` does, from `/etc/gadfly/env`, and passes it to `sqlcmd`
  in `SQLCMDPASSWORD`. A database name must be plain (`A-Z a-z 0-9 _ . -`) and must be one the server lists.
- Each stream is written to `R:\Backups\Databases\mindattic-01\<repo>\<yyyyMMdd>\<db>.bak.part`. `<repo>` comes from
  `scripts\database-repos.json`; a database no pattern matches goes under its own name.
- The file is checked with `RESTORE VERIFYONLY ... WITH CHECKSUM` on this PC's SQL Server, and only then renamed to
  `.bak`. A failed, too-small (under 512 KB) or unverifiable stream is deleted and counted as a failure, and the run
  carries on with the next database.
- Date folders older than 7 days are pruned. The folder holding a database's newest `.bak` is always kept.
- The exit code is the number of failures, and any failure (a missing key, an unreachable server, a database that did
  not back up or verify) is sent to the owner through Psst. Task Scheduler shows 0 for every job, because conhost
  `--headless` drops the exit code; `mindattic-scheduler runs --job Sql.BackupServerNightly` shows the real result.
  The log is `R:\Backups\Databases\mindattic-01\logs\backup-<yyyyMMdd>.log`.
- Every database backup lives under `R:\Backups\Databases` (M.SCHD-T305): `mindattic-01\` (this job), `local\`
  (Sql.BackupLocalNightly) and `mesh\` (Orchestrator.Mesh.Backup). Each job prunes only its own folder.
- On demand: `mindattic-scheduler db backup <name>` or `--all` (docs/DATABASE_CLI.md).

## Restore test

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Backup-ServerSql.ps1 -Only Formicarium -RestoreTest Formicarium
```

This restores the newest `.bak` on the local SQL Server as `<db>_RestoreTest` and compares every table's row count
with the server's `counts`, then drops the copy. Use a database that is quiet at the time: a live one changes between
the backup and the count.

## One-time setup (owner, on SnowCrash)

Done 2026-12-14 (M.SCHD-T305): the key, the forced command and the authorised-keys line are in place. The nights from
2026-12-09 to 2026-12-14 failed because this step had never been run. Repeat it only on a new PC or a rebuilt server.
An agent can also do it without the browser check over port 2222 with the server's admin key
(`%USERPROFILE%\.ssh\mindattic-hetzner`), which is how it was done.

Run this once in Windows PowerShell from the repo root. The `ssh`/`scp` to port 22 go through Tailscale SSH, so a
browser check may open. The block:

1. makes the key if it is missing;
2. installs the forced command (root, 0700);
3. appends the key to the authorised-keys file that the port-2222 sshd reads (found from its running process), adding
   it only once;
4. tests a `list` over port 2222.

```powershell
$key = Join-Path $env:USERPROFILE '.ssh\mindattic-db-backup'
if (-not (Test-Path $key)) { ssh-keygen -q -t ed25519 -N '""' -C 'mindattic-db-backup@snowcrash' -f $key }
$pub = (Get-Content "$key.pub" -Raw).Trim()
scp scripts\server\mindattic-db-backup-stream root@mindattic-01:/tmp/mindattic-db-backup-stream
$bash = @"
set -euo pipefail
install -o root -g root -m 0700 /tmp/mindattic-db-backup-stream /usr/local/sbin/mindattic-db-backup-stream
rm -f /tmp/mindattic-db-backup-stream
PID2222=`$(ss -ltnpH 'sport = :2222' | grep -o 'pid=[0-9]*' | head -1 | cut -d= -f2)
CFG=`$(tr '\0' ' ' < /proc/`$PID2222/cmdline | grep -oP '(?<=-f )\S+' || echo /etc/ssh/sshd_config)
AKF=`$(sshd -T -f "`$CFG" -C user=root,host=snowcrash,addr=127.0.0.1 | awk '/^authorizedkeysfile/{print `$2; exit}')
AKF=`${AKF//%h//root}; AKF=`${AKF//%u/root}; case "`$AKF" in /*) ;; *) AKF=/root/`$AKF ;; esac
touch "`$AKF"; chmod 600 "`$AKF"
grep -qF '$pub' "`$AKF" || echo 'restrict,command="/usr/local/sbin/mindattic-db-backup-stream" $pub' >> "`$AKF"
echo "installed; sshd on 2222 reads `$CFG, key added to `$AKF"
# end
"@
($bash -replace "`r", '') | ssh root@mindattic-01 bash -s
ssh -p 2222 -i $key -o IdentitiesOnly=yes -o BatchMode=yes -o StrictHostKeyChecking=accept-new root@mindattic-01 list
```

The last line should print the server's databases, one per line.
