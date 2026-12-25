#Requires -Version 5.1
<#
.SYNOPSIS
    Backs up the databases on mindattic-01 to this PC (M.SCHD-T221); the job Sql.BackupServerNightly takes Gadfly* and
    KnowYourMech only (-Include, MAT-T850).

.DESCRIPTION
    Backup-ServerSql.ps1 [-Server mindattic-01] [-Port 2222] [-Key ~\.ssh\mindattic-db-backup] [-Root R:\Backups\Databases\mindattic-01]
                         [-KeepDays 7] [-Include pattern,pattern] [-Only db,db] [-RestoreTest db] [-SshTimeoutMinutes 90] [-VerifyTimeoutMinutes 60] [-NoAlert] [-WhatIf]

    The server runs a key-only sshd on its tailnet address, port 2222. This machine's database backup key may run only
    the forced command /usr/local/sbin/mindattic-db-backup-stream (repo copy: scripts\server\mindattic-db-backup-stream):
    'list' names every online user database, 'backup <db>' takes a native COPY_ONLY backup WITH CHECKSUM and streams the
    .bak, 'counts <db>' prints each table's row count. No Tailscale SSH browser check is involved, so the Scheduler runs
    this unattended. Setup of the key and the forced command: docs\SERVER_BACKUP.md.

    -Include limits the run to the databases matching one of its wildcard patterns (comma separated); without it every
    database 'list' names is taken. A run whose -Include matches nothing is a failure. -Only picks exact names.

    Each database lands in <Root>\<repo>\<yyyyMMdd>\<db>.bak, <repo> from scripts\database-repos.json (the database's own
    name when no pattern matches). A stream is written as .bak.part, checked with RESTORE VERIFYONLY ... WITH CHECKSUM
    against this PC's SQL Server (MSSQLSERVER) when it is installed, and only then renamed to .bak. A stream that fails,
    is under 512 KB or does not verify is deleted and counted as a failure; the run moves on to the next database.

    Retention: date folders older than -KeepDays days are deleted, but never the one holding a database's newest .bak,
    so a database that stops being backed up keeps its last copy.

    -RestoreTest <db> (after the backups): restores that database's newest .bak on this PC's SQL Server as
    <db>_RestoreTest, compares every table's row count with the server's ('counts'), then drops the copy. Pick a database
    that is quiet at the time: a live one changes between the backup and the count.

    Every ssh call is bounded by -SshTimeoutMinutes; one still running then is killed with its children.
    Exit code: the number of failures (0 = all good). Log: <Root>\logs\backup-<yyyyMMdd>.log. Any failure (a missing key,
    an unreachable server, a database that did not back up or verify) is also sent to the owner through Psst
    (M.SCHD-T305): Task Scheduler shows 0 for every job, because conhost --headless drops the exit code, so the nights
    from 2026-12-09 to 2026-12-14 failed with no backup and nobody saw it. The Scheduler run log ('mindattic-scheduler
    runs') records the real exit code.
#>
param(
    [string]$Server = 'mindattic-01',
    [int]$Port = 2222,
    [string]$Key = (Join-Path $env:USERPROFILE '.ssh\mindattic-db-backup'),
    [string]$Root = 'R:\Backups\Databases\mindattic-01',
    [int]$KeepDays = 7,
    [string[]]$Include,
    [string[]]$Only,
    [string[]]$RestoreTest,
    [string]$Map = (Join-Path $PSScriptRoot 'database-repos.json'),
    [int]$SshTimeoutMinutes = 90,
    [int]$VerifyTimeoutMinutes = 60,
    [string]$LocalInstance = 'localhost',
    [switch]$NoAlert,
    [switch]$WhatIf
)
$ErrorActionPreference = 'Stop'
$logDir = Join-Path $Root 'logs'
New-Item -ItemType Directory -Force $logDir | Out-Null
$log = Join-Path $logDir ("backup-{0:yyyyMMdd}.log" -f (Get-Date))
function Say([string]$m) { $line = "{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $m; Add-Content -LiteralPath $log -Value $line; Write-Host $line }
# Ends the run; a nonzero code also reaches the owner through Psst (M.SCHD-T305), since Task Scheduler never shows it.
function Stop-Run([int]$code, [string]$why) {
    if ($code -ne 0 -and -not $WhatIf -and -not $NoAlert) {
        $psst = Get-Command psst -EA SilentlyContinue
        if ($psst) {
            & $psst.Source --silent test "mindattic-01 database backup FAILED: $why (log: $log)" | Out-Null
            if ($LASTEXITCODE -ne 0) { Say "alert: psst exit $LASTEXITCODE" }
        } else { Say 'alert not sent: psst not found' }
    }
    exit $code
}

# cmd redirection keeps the stream binary-clean (PowerShell 5.1 would re-encode it). -n: stdin from NUL; under the Scheduler's
# headless console the Windows ssh client otherwise can hang after the remote command exits (seen in the mesh pull, M.ORCH-T5019).
function Invoke-Forced([string]$Command, [string]$OutFile, [string]$ErrFile) {
    $line = "ssh -n -p $Port -i `"$Key`" -o BatchMode=yes -o IdentitiesOnly=yes -o ConnectTimeout=30 -o ServerAliveInterval=30 -o ServerAliveCountMax=4 -o StrictHostKeyChecking=accept-new root@$Server $Command > `"$OutFile`" 2> `"$ErrFile`""
    $p = Start-Process -FilePath "$env:SystemRoot\System32\cmd.exe" -ArgumentList "/c `"$line`"" -WindowStyle Hidden -PassThru
    if (-not $p.WaitForExit($SshTimeoutMinutes * 60000)) {
        & taskkill.exe /PID $p.Id /T /F 2>&1 | Out-Null
        return -1
    }
    $p.ExitCode
}
function ErrText([string]$file) { ((Get-Content -LiteralPath $file -EA SilentlyContinue) -join ' ').Trim() }
function Invoke-Local([string]$sql, [int]$timeoutSeconds = 120, [string]$db = 'master') {
    $c = New-Object System.Data.SqlClient.SqlConnection "Server=$LocalInstance;Database=$db;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=30"
    $c.Open()
    try {
        $cmd = $c.CreateCommand(); $cmd.CommandText = $sql; $cmd.CommandTimeout = $timeoutSeconds
        $t = New-Object System.Data.DataTable; $t.Load($cmd.ExecuteReader()); return , $t
    } finally { $c.Close() }
}
$canVerify = [bool](Get-Service MSSQLSERVER -EA SilentlyContinue | Where-Object Status -eq 'Running')
$rules = @((Get-Content -LiteralPath $Map -Raw | ConvertFrom-Json).map)
function RepoOf([string]$db) {
    foreach ($r in $rules) { if ($db -like $r.pattern) { return [string]$r.repo } }
    $db
}
function Get-Counts([string]$db) {
    $out = Join-Path $env:TEMP "dbbackup-counts-$PID.txt"; $err = "$out.err"
    try {
        $code = Invoke-Forced "counts $db" $out $err
        if ($code -ne 0) { throw "counts $db failed (exit $code): $(ErrText $err)" }
        $h = @{}
        foreach ($l in Get-Content -LiteralPath $out) { $p = $l.Trim().Split('|'); if ($p.Count -eq 2) { $h[$p[0]] = [long]$p[1] } }
        $h
    } finally { Remove-Item -LiteralPath $out, $err -EA SilentlyContinue }
}

$failed = 0
$day = Get-Date -Format 'yyyyMMdd'
Say "backup start: $Server`:$Port -> $Root; keep $KeepDays days; verify $(if ($canVerify) { "on $LocalInstance" } else { 'off (no local SQL Server)' })"
if (-not (Test-Path -LiteralPath $Key)) { Say "FAILED no backup key at $Key (see docs\SERVER_BACKUP.md)"; Stop-Run 1 "no backup key at $Key" }

$listFile = Join-Path $logDir "list-$PID.txt"; $listErr = "$listFile.err"
$code = Invoke-Forced 'list' $listFile $listErr
if ($code -ne 0) { $why = "list: exit $code $(ErrText $listErr)"; Say "FAILED $why"; Remove-Item -LiteralPath $listFile, $listErr -EA SilentlyContinue; Stop-Run 1 $why }
$dbs = @(Get-Content -LiteralPath $listFile | ForEach-Object { $_.Trim() } | Where-Object { $_ })
Remove-Item -LiteralPath $listFile, $listErr -EA SilentlyContinue
if ($Include) {
    # powershell -File hands "a,b" over as one string.
    $patterns = @($Include -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $dbs = @($dbs | Where-Object { $db = $_; @($patterns | Where-Object { $db -like $_ }).Count })
    if (-not $dbs.Count) { $why = "no database matches -Include $($patterns -join ',')"; Say "FAILED $why"; Stop-Run 1 $why }
}
if ($Only) { $dbs = @($dbs | Where-Object { $Only -contains $_ }) }
Say "$($dbs.Count) database(s): $($dbs -join ', ')"

foreach ($db in $dbs) {
    $dir = Join-Path (Join-Path $Root (RepoOf $db)) $day
    $final = Join-Path $dir "$db.bak"
    $part = "$final.part"; $err = "$final.err"
    if ($WhatIf) { Say "WHATIF $db -> $final"; continue }
    New-Item -ItemType Directory -Force $dir | Out-Null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $code = Invoke-Forced "backup $db" $part $err
    $size = if (Test-Path -LiteralPath $part) { (Get-Item -LiteralPath $part).Length } else { 0 }
    if ($code -ne 0 -or $size -lt 512KB) {
        $failed++
        $why = if ($code -eq -1) { "no answer in $SshTimeoutMinutes min, killed" } else { "exit $code, $size bytes: $(ErrText $err)" }
        Say "FAILED ${db}: $why"
        Remove-Item -LiteralPath $part, $err -EA SilentlyContinue
        continue
    }
    Remove-Item -LiteralPath $err -EA SilentlyContinue
    $state = 'not verified (no local SQL Server)'
    if ($canVerify) {
        try {
            [void](Invoke-Local "RESTORE VERIFYONLY FROM DISK = N'$($part.Replace("'", "''"))' WITH CHECKSUM" ($VerifyTimeoutMinutes * 60))
            $state = 'verified'
        } catch {
            $failed++
            Say "FAILED ${db}: verify: $($_.Exception.Message)"
            Remove-Item -LiteralPath $part -EA SilentlyContinue
            continue
        }
    }
    Move-Item -LiteralPath $part -Destination $final -Force
    Say ("ok     {0}: {1:N1} MB in {2:N0}s, {3} -> {4}" -f $db, ($size / 1MB), $sw.Elapsed.TotalSeconds, $state, $final)
}

# Retention: drop date folders older than KeepDays, but never the folder holding a database's newest .bak.
if (-not $WhatIf) {
    $cutoff = (Get-Date).Date.AddDays(-$KeepDays)
    $all = @(Get-ChildItem -LiteralPath $Root -Recurse -Filter '*.bak' -File -EA SilentlyContinue |
        Where-Object { $_.Directory.Name -match '^\d{8}$' })
    $keep = @{}
    $all | Group-Object { $_.Directory.Parent.Name + '|' + $_.Name } | ForEach-Object {
        $newest = $_.Group | Sort-Object { $_.Directory.Name } -Descending | Select-Object -First 1
        $keep[$newest.FullName] = $true
    }
    foreach ($f in $all) {
        $d = [datetime]::ParseExact($f.Directory.Name, 'yyyyMMdd', $null)
        if ($d -lt $cutoff -and -not $keep[$f.FullName]) { Remove-Item -LiteralPath $f.FullName -Force; Say "pruned $($f.FullName)" }
    }
    Get-ChildItem -LiteralPath $Root -Directory -EA SilentlyContinue | ForEach-Object {
        Get-ChildItem -LiteralPath $_.FullName -Directory | Where-Object { $_.Name -match '^\d{8}$' -and -not (Get-ChildItem -LiteralPath $_.FullName -Force) } |
            ForEach-Object { Remove-Item -LiteralPath $_.FullName; Say "removed empty $($_.FullName)" }
    }
}

# Restore test: restore the newest .bak here, compare row counts with the server, drop the copy.
foreach ($db in @($RestoreTest | Where-Object { $_ })) {
    $test = "${db}_RestoreTest"
    try {
        if (-not $canVerify) { throw 'no local SQL Server to restore on' }
        $bak = Get-ChildItem -LiteralPath (Join-Path $Root (RepoOf $db)) -Recurse -Filter "$db.bak" -File -EA SilentlyContinue |
            Where-Object { $_.Directory.Name -match '^\d{8}$' } | Sort-Object { $_.Directory.Name } -Descending | Select-Object -First 1
        if (-not $bak) { throw "no backup of $db under $Root" }
        $path = $bak.FullName.Replace("'", "''")
        $dataDir = [string](Invoke-Local "SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(400)) p").Rows[0].p
        $logDirSql = [string](Invoke-Local "SELECT CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(400)) p").Rows[0].p
        $moves = foreach ($f in (Invoke-Local "RESTORE FILELISTONLY FROM DISK = N'$path'" 600).Rows) {
            $target = if ($f.Type -eq 'L') { $logDirSql } else { $dataDir }
            $ext = if ($f.Type -eq 'L') { '.ldf' } else { '.mdf' }
            "MOVE N'$($f.LogicalName.Replace("'", "''"))' TO N'$(Join-Path $target "${test}_$($f.FileId)$ext")'"
        }
        [void](Invoke-Local "IF DB_ID(N'$test') IS NOT NULL BEGIN ALTER DATABASE [$test] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$test]; END")
        $sw = [Diagnostics.Stopwatch]::StartNew()
        [void](Invoke-Local "RESTORE DATABASE [$test] FROM DISK = N'$path' WITH $($moves -join ', '), CHECKSUM, RECOVERY" ($VerifyTimeoutMinutes * 60))
        $restored = @{}
        foreach ($r in (Invoke-Local "SELECT s.name + '.' + t.name n, SUM(p.rows) c FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1) WHERE t.is_ms_shipped = 0 GROUP BY s.name, t.name" 300 $test).Rows) { $restored[[string]$r.n] = [long]$r.c }
        $live = Get-Counts $db
        $diff = @(@($live.Keys) + @($restored.Keys) | Sort-Object -Unique | Where-Object { $live[$_] -ne $restored[$_] } | ForEach-Object { "$_ server $($live[$_]) restored $($restored[$_])" })
        $rows = ($restored.Values | Measure-Object -Sum).Sum
        if ($diff.Count) { $failed++; Say "FAILED restore test ${db}: $($diff.Count) table(s) differ: $($diff -join '; ')" }
        else { Say ("ok     restore test {0}: {1} restored from {2} in {3:N0}s, {4} tables and {5:N0} rows match the server" -f $db, $test, $bak.FullName, $sw.Elapsed.TotalSeconds, $restored.Count, $rows) }
    } catch { $failed++; Say "FAILED restore test ${db}: $($_.Exception.Message)" }
    finally {
        try { [void](Invoke-Local "IF DB_ID(N'$test') IS NOT NULL BEGIN ALTER DATABASE [$test] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$test]; END") } catch { Say "could not drop ${test}: $($_.Exception.Message)" }
    }
}
Say "backup done: $failed failure(s)"
Stop-Run $failed "$failed of $($dbs.Count) database(s) failed"
