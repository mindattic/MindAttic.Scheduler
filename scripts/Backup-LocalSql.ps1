#Requires -Version 5.1
<#
.SYNOPSIS
    Nightly native backup of every local SQL Server database (M.SCHD-T73), the job Sql.BackupLocalNightly.

.DESCRIPTION
    Backup-LocalSql.ps1 [-Instances ...] [-Root R:\Backups\Databases\local] [-KeepDays 7] [-Only db,db] [-NoAlert]
                        [-BackupTimeoutMinutes 60] [-VerifyTimeoutMinutes 60] [-QueryTimeoutSeconds 120] [-WhatIf]

    For each instance (LocalDB and the full local SQL Server by default) every online user database is backed up
    with BACKUP DATABASE ... WITH CHECKSUM, INIT (plus COMPRESSION where the edition supports it; LocalDB/Express
    doesn't) to <Root>\<instance>\<db>\<db>_<yyyyMMdd_HHmmss>.bak, then checked with RESTORE VERIFYONLY.
    A file is written as .bak.part and renamed only once verified, so a .bak is always a good backup.

    Skipped: snapshots, read-only databases (their last backup stays), the frozen pre-copy databases renamed
    <name>_Local_<yyyyMMdd> by the 2026-11-25 Azure-to-local move (MAT-T255), and scratch test databases (names
    containing Tests_ followed by a date, or .Test-). Also skipped, with a log line: a LocalDB database whose data file
    is gone while localhost has an online database of the same name (a leftover of the move to localhost, MAT-T847).
    A missing file anywhere else still fails the run.

    Retention: .bak files older than -KeepDays are deleted, but never the newest one of a database, so a database
    that stops being backed up keeps its last copy. Leftover .bak.part files (older than 12 hours) from a killed run
    are removed at the start of the next run.

    Timeouts (M.SCHD-T155): every SQL command is bounded. BACKUP and RESTORE VERIFYONLY each get their own limit
    (default 60 minutes, sized for the ~20 GB LocalDB Prose database on the R: USB disk); the instance and database
    list queries get -QueryTimeoutSeconds. A command that runs out is cancelled, logged as FAILED for that database
    with the step that timed out, its .bak.part is removed, and the run moves on to the next database. Before this
    the commands had no timeout at all, so a slow verify on R: held the job until the Scheduler's timeLimit killed
    it, skipping every later database and the retention sweep.
    A database that times out is tried once more after all the others, with twice both limits (M.SCHD-T305); a
    second timeout counts as a failure.

    -Only db,db backs up just those databases (on whichever instance has them); retention still runs.

    Exit code: 0 all good, 1 at least one database failed or timed out (the others still ran). A failure is also sent
    to the owner through Psst (M.SCHD-T305; Task Scheduler shows 0 for every job, conhost --headless drops the code).
    Log: <Root>\logs\backup-<date>.log. All database backups live under R:\Backups\Databases (M.SCHD-T305): this
    script's local\, Backup-ServerSql.ps1's mindattic-01\ and the Orchestrator mesh pull's mesh\.
#>
param(
    [string[]]$Instances = @('(localdb)\MSSQLLocalDB', 'localhost'),
    [string]$Root = 'R:\Backups\Databases\local',
    [string[]]$Only,
    [switch]$NoAlert,
    [int]$KeepDays = 7,
    [int]$BackupTimeoutMinutes = 60,
    [int]$VerifyTimeoutMinutes = 60,
    [int]$QueryTimeoutSeconds = 120,
    [switch]$WhatIf
)
$ErrorActionPreference = 'Stop'
$logDir = Join-Path $Root 'logs'
New-Item -ItemType Directory -Force $logDir | Out-Null
$log = Join-Path $logDir ("backup-{0:yyyyMMdd}.log" -f (Get-Date))
function Say([string]$m) { $line = "{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $m; Add-Content -LiteralPath $log -Value $line; Write-Host $line }

function Invoke-Sql([string]$instance, [string]$sql, [int]$timeoutSeconds = $QueryTimeoutSeconds) {
    $c = New-Object System.Data.SqlClient.SqlConnection "Server=$instance;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=120"
    $c.Open()
    try {
        $cmd = $c.CreateCommand(); $cmd.CommandText = $sql; $cmd.CommandTimeout = $timeoutSeconds
        $t = New-Object System.Data.DataTable; $t.Load($cmd.ExecuteReader()); return , $t
    } finally { $c.Close() }
}
function Folder([string]$instance) { ($instance -replace '[\\/:*?"<>|()]', '_').Trim('_') }
function Test-Timeout($err) {
    for ($e = $err.Exception; $e; $e = $e.InnerException) {
        if ($e -is [System.Data.SqlClient.SqlException] -and $e.Number -eq -2) { return $true }
    }
    $false
}
# A cancelled BACKUP/RESTORE can hold the file for a few seconds after the timeout; retry before giving up.
function Remove-Part([string]$path) {
    for ($i = 0; $i -lt 30 -and (Test-Path -LiteralPath $path); $i++) {
        try { Remove-Item -LiteralPath $path -Force -ErrorAction Stop } catch { Start-Sleep -Seconds 2 }
    }
    if (Test-Path -LiteralPath $path) { Say "could not remove $path (the next run removes it)" }
}

$failed = 0
$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
Say "backup start: instances $($Instances -join ', '); root $Root; keep $KeepDays days; timeouts backup $BackupTimeoutMinutes min, verify $VerifyTimeoutMinutes min"
if (-not $WhatIf -and (Test-Path $Root)) {
    Get-ChildItem $Root -Recurse -Filter '*.bak.part' -File | Where-Object { $_.LastWriteTime -lt (Get-Date).AddHours(-12) } | ForEach-Object {
        $leftover = $_.FullName
        try { Remove-Item -LiteralPath $leftover -Force -ErrorAction Stop; Say "removed leftover $leftover" }
        catch { Say "could not remove leftover ${leftover}: $($_.Exception.Message)" }
    }
}
# One database: BACKUP to .bak.part, RESTORE VERIFYONLY, rename to .bak. Returns ok, timeout or failed.
function Backup-One([string]$instance, [string]$instDir, [string]$db, [bool]$compress, [int]$backupMinutes, [int]$verifyMinutes) {
    $dir = Join-Path $instDir $db
    $final = Join-Path $dir "${db}_$stamp.bak"
    $part = "$final.part"
    $step = 'backup'; $stepMinutes = $backupMinutes
    try {
        New-Item -ItemType Directory -Force $dir | Out-Null
        $q = $db.Replace(']', ']]'); $p = $part.Replace("'", "''")
        $opts = 'CHECKSUM, INIT, FORMAT' + $(if ($compress) { ', COMPRESSION' } else { '' })
        $sw = [Diagnostics.Stopwatch]::StartNew()
        [void](Invoke-Sql $instance "BACKUP DATABASE [$q] TO DISK = N'$p' WITH $opts" ($backupMinutes * 60))
        $step = 'verify'; $stepMinutes = $verifyMinutes
        [void](Invoke-Sql $instance "RESTORE VERIFYONLY FROM DISK = N'$p' WITH CHECKSUM" ($verifyMinutes * 60))
        $step = 'rename'
        Move-Item -LiteralPath $part -Destination $final
        Say ("ok     {0}/{1}: {2:N0} MB in {3:N0}s" -f $instance, $db, ((Get-Item $final).Length / 1MB), $sw.Elapsed.TotalSeconds)
        'ok'
    } catch {
        $timedOut = Test-Timeout $_
        if ($timedOut) { Say "FAILED $instance/${db}: $step timed out after $stepMinutes min" }
        else { Say "FAILED $instance/${db} ($step): $($_.Exception.Message)" }
        Remove-Part $part
        if ($timedOut) { 'timeout' } else { 'failed' }
    }
}

$retry = @()
foreach ($instance in $Instances) {
    try {
        $info = Invoke-Sql $instance "SELECT CAST(SERVERPROPERTY('EngineEdition') AS int) AS ed, CAST(SERVERPROPERTY('Edition') AS nvarchar(128)) AS edition"
        $edition = [string]$info.Rows[0].edition
        $compress = $edition -notmatch 'Express'
        $dbs = Invoke-Sql $instance @"
SELECT name, (SELECT physical_name FROM sys.master_files f WHERE f.database_id = d.database_id AND f.file_id = 1) AS data_file
FROM sys.databases d
WHERE database_id > 4 AND state_desc = 'ONLINE' AND source_database_id IS NULL AND is_read_only = 0
  AND name NOT LIKE '%Tests[_]2[0-9][0-9][0-9][0-9][0-9][0-9][0-9][_]%'
  AND name NOT LIKE '%[_]Local[_]2[0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
  AND name NOT LIKE '%.Test-%'
ORDER BY name
"@
    } catch { Say "FAILED instance ${instance}: $($_.Exception.Message)"; $failed++; continue }
    $rows = @($dbs.Rows | Where-Object { -not $Only -or $Only -contains [string]$_.name })
    Say "$instance ($edition, compression $compress): $($rows.Count) database(s)"
    $instDir = Join-Path $Root (Folder $instance)
    foreach ($row in $rows) {
        $db = [string]$row.name
        $file = [string]$row.data_file
        if ($instance -like '(localdb)*' -and $file -and -not (Test-Path -LiteralPath $file)) {
            $moved = $false
            try { $moved = (Invoke-Sql 'localhost' "SELECT 1 FROM sys.databases WHERE name = N'$($db.Replace("'", "''"))' AND state_desc = 'ONLINE'").Rows.Count -gt 0 }
            catch { Say "could not ask localhost about ${db}: $($_.Exception.Message)" }
            if ($moved) { Say "skipped $instance/${db}: $file is gone and localhost holds this database"; continue }
        }
        if ($WhatIf) { Say "WHATIF $instance/$db -> $(Join-Path (Join-Path $instDir $db) "${db}_$stamp.bak")"; continue }
        $result = Backup-One $instance $instDir $db $compress $BackupTimeoutMinutes $VerifyTimeoutMinutes
        if ($result -eq 'timeout') { $retry += , @($instance, $instDir, $db, $compress) }
        elseif ($result -ne 'ok') { $failed++ }
    }
}

# A database that ran out of time gets one more try after all the others, with twice the limits (M.SCHD-T305):
# a big one (Prose, ~20 GB) can be slowed past its limit by other disk work, and the retry runs when the rest are done.
# A timeout that repeats counts as a failure, so the run exits 1 and alerts.
foreach ($r in $retry) {
    $instance, $instDir, $db, $compress = $r
    Say "retry  $instance/${db} with $(2 * $BackupTimeoutMinutes) min backup, $(2 * $VerifyTimeoutMinutes) min verify"
    if ((Backup-One $instance $instDir $db $compress (2 * $BackupTimeoutMinutes) (2 * $VerifyTimeoutMinutes)) -ne 'ok') { $failed++ }
}

# Retention: per database folder, drop .bak older than KeepDays but always keep the newest.
if (-not $WhatIf -and (Test-Path $Root)) {
    $cutoff = (Get-Date).AddDays(-$KeepDays)
    Get-ChildItem $Root -Recurse -Filter '*.bak' -File | Group-Object DirectoryName | ForEach-Object {
        $files = $_.Group | Sort-Object LastWriteTime -Descending
        $files | Select-Object -Skip 1 | Where-Object { $_.LastWriteTime -lt $cutoff } | ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Force; Say "pruned $($_.FullName)"
        }
    }
}
Say "backup done: $failed failure(s)"
if ($failed -and -not $WhatIf -and -not $NoAlert) {
    $psst = Get-Command psst -EA SilentlyContinue
    if ($psst) { & $psst.Source --silent test "Local SQL backup FAILED: $failed failure(s) (log: $log)" | Out-Null }
    else { Say 'alert not sent: psst not found' }
}
exit ([int]($failed -gt 0))
