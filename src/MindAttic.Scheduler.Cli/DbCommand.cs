using MindAttic.Scheduler.Core;

namespace MindAttic.Scheduler.Cli;

/// <summary>
/// <c>db migrate | flush</c> for the Scheduler's own run-log database, and the database fleet (M.SCHD-T306):
/// <c>db list | status | backup | sql</c> for every database on mindattic-01, this PC's SQL Server and LocalDB.
/// </summary>
internal static class DbCommand
{
    public static int Execute(string[] args)
    {
        if (args.Length == 0) throw new UsageException("db needs one of: list, status, backup, sql, migrate, flush.");
        var verb = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();
        switch (verb)
        {
            case "migrate":
            {
                NoArgs(rest);
                var db = SchedulerDb.FromEnvironment();
                db.Migrate();
                Console.WriteLine($"Schema at version {SchedulerDb.SchemaVersion} on {db.Describe()}.");
                Flush(db);
                return 0;
            }
            case "flush":
                NoArgs(rest);
                return Flush(SchedulerDb.FromEnvironment()) ? 0 : 1;
            case "status":
                return Status(new Flags(rest, "none"));
            case "list":
                return List(new Flags(rest, "server"));
            case "backup":
                return Backup(rest);
            case "sql":
                return Sql(rest);
            default:
                throw new UsageException($"Unknown db verb '{args[0]}'.");
        }
    }

    private static void NoArgs(string[] rest)
    {
        if (rest.Length > 0) throw new UsageException($"Unexpected argument '{rest[0]}'.");
    }

    /// <summary>db list [--server mindattic-01|local|localdb] [--json]</summary>
    private static int List(Flags f)
    {
        f.AllowOnly("server", "json");
        var servers = DbFleet.Servers().Where(s => f.Value("server") is not { } k || string.Equals(s.Key, k, StringComparison.OrdinalIgnoreCase)).ToList();
        if (servers.Count == 0) throw new UsageException($"Unknown server '{f.Value("server")}'. Servers: mindattic-01, local, localdb.");
        var backups = DbFleet.NewestBackups();
        var all = new List<DbInfo>();
        var problems = new List<(string Server, string Error)>();
        foreach (var s in servers)
        {
            try { all.AddRange(DbFleet.ListOn(s, backups)); }
            catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
            { problems.Add((s.Key, RunCommand.FirstLine(ex.Message))); }
        }
        if (f.Has("json"))
        {
            Json.Write(new { databases = all, unreachable = problems.Select(p => new { server = p.Server, error = p.Error }) });
            return problems.Count == 0 ? 0 : 1;
        }
        Console.WriteLine($"{"Server",-13} {"Database",-40} {"State",-8} {"Size",10}  Last backup");
        foreach (var d in all)
            Console.WriteLine($"{d.Server,-13} {d.Name,-40} {d.State,-8} {DbFleet.Size(d.SizeMb),10}  {DbFleet.Age(d.LastBackup)}");
        foreach (var (server, error) in problems) Console.WriteLine($"{server,-13} UNREACHABLE: {error}");
        Console.WriteLine($"{all.Count} database(s) on {servers.Count - problems.Count} server(s). Backups: {DbFleet.BackupRoot}");
        return problems.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// db status: the run-log database and its spool, then each server (reachable, version, databases, size) and how fresh
    /// the backups are, and the backup jobs' last results.
    /// </summary>
    private static int Status(Flags f)
    {
        f.AllowOnly();
        var bad = 0;
        try
        {
            var db = SchedulerDb.FromEnvironment();
            Console.WriteLine($"Run log database: {db.Describe()}");
            try { Console.WriteLine($"  Schema version: {db.ReadSchemaVersion()?.ToString() ?? "none (run 'db migrate')"}"); }
            catch (Exception ex) { Console.WriteLine($"  Unreachable: {RunCommand.FirstLine(ex.Message)}"); bad++; }
            Console.WriteLine(File.Exists(SchedulerPaths.Spool)
                ? $"  Spool: {File.ReadAllLines(SchedulerPaths.Spool).Count(l => l.Length > 0)} row(s) waiting in {SchedulerPaths.Spool}"
                : "  Spool: empty");
            try
            {
                var sums = new RunLog(db).Summaries();
                foreach (var job in new[] { "Sql.BackupServerNightly", "Sql.BackupLocalNightly", "Orchestrator.Mesh.Backup" })
                    if (sums.TryGetValue(job, out var s) && s.Last is { } last)
                        Console.WriteLine($"  {job,-26} last {last.StartedAt:yyyy-MM-dd HH:mm}: {(last.ExitCode is { } x ? x == 0 ? "succeeded" : $"FAILED (exit {x})" : "running or abandoned")}");
            }
            catch (Exception) { /* the unreachable line above says why */ }
        }
        catch (InvalidOperationException ex) { Console.WriteLine($"Run log database: not configured ({RunCommand.FirstLine(ex.Message)})"); bad++; }

        var backups = DbFleet.NewestBackups();
        Console.WriteLine();
        foreach (var s in DbFleet.Servers())
        {
            try
            {
                var dbs = DbFleet.ListOn(s, backups);
                var version = Version(s);
                var online = dbs.Where(d => d.State == "ONLINE").ToList();
                var stale = online.Where(d => d.LastBackup is not { } t || DateTime.Now - t > TimeSpan.FromHours(26)).ToList();
                Console.WriteLine($"{s.Key,-13} up    {version}; {dbs.Count} database(s), {DbFleet.Size(dbs.Sum(d => d.SizeMb ?? 0))}");
                var newest = online.Where(d => d.LastBackup is not null).OrderByDescending(d => d.LastBackup).FirstOrDefault();
                Console.WriteLine($"{"",-13}       newest backup {DbFleet.Age(newest?.LastBackup)}; {online.Count - stale.Count} of {online.Count} backed up in the last 26 h");
                if (stale.Count > 0)
                    Console.WriteLine($"{"",-13}       not backed up in 26 h: {string.Join(", ", stale.Select(d => d.Name))}");
            }
            catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
            {
                bad++;
                Console.WriteLine($"{s.Key,-13} DOWN  {RunCommand.FirstLine(ex.Message)}");
            }
        }
        return bad == 0 ? 0 : 1;
    }

    private static string Version(DbServer s)
    {
        using var c = new Microsoft.Data.SqlClient.SqlConnection(s.ServerConnection);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(64)) + ' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(128))";
        return cmd.ExecuteScalar() as string ?? "?";
    }

    /// <summary>
    /// db backup --all | &lt;name&gt;... : an immediate backup, checked with RESTORE VERIFYONLY, into the nightly folders under
    /// R:\Backups\Databases, by the nightly scripts themselves.
    /// </summary>
    private static int Backup(string[] rest)
    {
        var names = rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var flags = new Flags(rest.Where(a => a.StartsWith("--", StringComparison.Ordinal)), "none");
        flags.AllowOnly("all", "server");
        var all = flags.Has("all");
        if (all == (names.Count > 0)) throw new UsageException("db backup needs --all or one or more database names.");

        var codes = new List<int>();
        if (all)
        {
            Console.WriteLine($"Backing up every database on mindattic-01 to {Path.Combine(DbFleet.BackupRoot, "mindattic-01")} ...");
            codes.Add(DbFleet.RunScript("Backup-ServerSql.ps1", $"-Root '{Path.Combine(DbFleet.BackupRoot, "mindattic-01")}' -NoAlert"));
            Console.WriteLine($"Backing up every local and LocalDB database to {Path.Combine(DbFleet.BackupRoot, "local")} ...");
            codes.Add(DbFleet.RunScript("Backup-LocalSql.ps1", $"-Root '{Path.Combine(DbFleet.BackupRoot, "local")}' -NoAlert"));
        }
        else
        {
            var resolved = names.Select(DbFleet.Resolve).ToList();
            foreach (var group in resolved.GroupBy(r => r.Server.Key))
            {
                var dbs = DbFleet.PsList(group.Select(g => g.Database).Distinct());
                if (group.Key == "mindattic-01")
                    codes.Add(DbFleet.RunScript("Backup-ServerSql.ps1", $"-Root '{Path.Combine(DbFleet.BackupRoot, "mindattic-01")}' -Only {dbs} -NoAlert"));
                else
                {
                    var instance = group.Key == "local" ? "localhost" : @"(localdb)\MSSQLLocalDB";
                    codes.Add(DbFleet.RunScript("Backup-LocalSql.ps1", $"-Root '{Path.Combine(DbFleet.BackupRoot, "local")}' -Instances '{instance}' -Only {dbs} -NoAlert"));
                }
            }
        }
        var failed = codes.Count(c => c != 0);
        Console.WriteLine(failed == 0 ? "Backup done: every database backed up and verified." : $"Backup done: {failed} run(s) had failures (see the FAILED lines above).");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// db sql &lt;name&gt; "&lt;T-SQL&gt;" [--yes] [--timeout N] [--json]: runs an emergency statement. A statement that can write asks
    /// for the database's name to be typed back first, unless --yes.
    /// </summary>
    private static int Sql(string[] rest)
    {
        var positional = new List<string>();
        var flagArgs = new List<string>();
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i].StartsWith("--", StringComparison.Ordinal))
            {
                flagArgs.Add(rest[i]);
                if (string.Equals(rest[i], "--timeout", StringComparison.OrdinalIgnoreCase) && i + 1 < rest.Length) flagArgs.Add(rest[++i]);
            }
            else positional.Add(rest[i]);
        }
        var f = new Flags(flagArgs, "timeout");
        f.AllowOnly("yes", "timeout", "json");
        if (positional.Count != 2) throw new UsageException("db sql needs a database and one quoted T-SQL batch: db sql <name> \"SELECT ...\".");
        var timeout = f.Value("timeout") is { } t ? int.TryParse(t, out var n) && n > 0 ? n : throw new UsageException("--timeout needs seconds.") : 120;
        var (server, database, connection) = DbFleet.Resolve(positional[0]);
        var sql = positional[1];
        var write = DbFleet.IsWrite(sql);
        if (write && !f.Has("yes"))
        {
            if (Console.IsInputRedirected)
            {
                Console.Error.WriteLine($"This statement can change {server.Key}:{database}; rerun with --yes to run it.");
                return 2;
            }
            Console.Error.WriteLine($"This statement can change {server.Key}:{database}:");
            Console.Error.WriteLine("  " + DbFleet.Plain(sql));
            Console.Error.Write($"Type the database name ({database}) to run it: ");
            if (!string.Equals(Console.ReadLine()?.Trim(), database, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Not run.");
                return 2;
            }
        }
        if (!f.Has("json")) Console.Error.WriteLine($"-- {server.Key}:{database}");
        return DbFleet.Execute(connection, sql, timeout, f.Has("json"), write);
    }

    private static bool Flush(SchedulerDb db)
    {
        var log = new RunLog(db);
        var sent = log.FlushSpool();
        if (log.LastError is { } e)
        {
            Console.Error.WriteLine($"Spool not flushed: {RunCommand.FirstLine(e.Message)}");
            return false;
        }
        if (sent > 0) Console.WriteLine($"Flushed {sent} spooled row(s).");
        return true;
    }
}
