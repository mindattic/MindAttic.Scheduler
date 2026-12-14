using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using MindAttic.Scheduler.Core;
using MindAttic.Vault.Databases;

namespace MindAttic.Scheduler.Cli;

/// <summary>One SQL Server the fleet knows: mindattic-01, this PC's SQL Server, or LocalDB (M.SCHD-T306).</summary>
/// <param name="Key">The short name used on the command line: mindattic-01, local, localdb.</param>
/// <param name="Instance">What it is, for display.</param>
/// <param name="ServerConnection">A server-level connection string (master), or null when it can't be had.</param>
/// <param name="Problem">Why <paramref name="ServerConnection"/> is null.</param>
internal sealed record DbServer(string Key, string Instance, string? ServerConnection, string? Problem);

/// <summary>One database on one server, with its size and newest backup.</summary>
internal sealed record DbInfo(string Server, string Name, string State, decimal? SizeMb, DateTime? LastBackup, string? LastBackupFile);

/// <summary>
/// Every database MindAttic knows (M.SCHD-T306): mindattic-01 through the Vault Databases entries (its server-level login
/// <see cref="AdminEntry"/>, else each database's own entry), this PC's SQL Server and LocalDB through Windows
/// authentication. No secret is ever printed or stored here; every password comes from the Vault.
/// </summary>
internal static class DbFleet
{
    /// <summary>The Vault Databases entry with a server-level login on mindattic-01.</summary>
    public const string AdminEntry = "mindattic-01-admin";

    /// <summary>Where every database backup lives (M.SCHD-T305); MINDATTIC_DB_BACKUP_ROOT overrides it.</summary>
    public static string BackupRoot =>
        Environment.GetEnvironmentVariable("MINDATTIC_DB_BACKUP_ROOT") is { Length: > 0 } r ? r : @"R:\Backups\Databases";

    private const string AppName = "mindattic-scheduler db";

    public static IReadOnlyList<DbServer> Servers()
    {
        string? admin = null, problem = null;
        try { admin = DatabaseRegistry.Default.Resolve(AdminEntry, AppName); if (admin is null) problem = $"no Vault Databases entry '{AdminEntry}'"; }
        catch (Exception ex) { problem = $"Vault: {ex.Message}"; }
        return
        [
            new("mindattic-01", "mindattic-01 (SQL Server on Linux, tailnet)", admin is null ? null : WithDatabase(admin, "master"), problem),
            new("local", "localhost (this PC's SQL Server)", "Server=localhost;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=15;Application Name=" + AppName, null),
            new("localdb", @"(localdb)\MSSQLLocalDB", @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=True;Connect Timeout=30;Application Name=" + AppName, null),
        ];
    }

    public static DbServer Server(string key) =>
        Servers().FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase))
        ?? throw new UsageException($"Unknown server '{key}'. Servers: mindattic-01, local, localdb.");

    public static string WithDatabase(string connection, string database) =>
        new SqlConnectionStringBuilder(connection) { InitialCatalog = database }.ConnectionString;

    /// <summary>The databases on <paramref name="server"/>, sizes included; throws when it can't be reached.</summary>
    public static List<DbInfo> ListOn(DbServer server, IReadOnlyDictionary<string, (DateTime At, string File)> backups)
    {
        if (server.ServerConnection is null) throw new InvalidOperationException(server.Problem ?? "no connection");
        using var c = new SqlConnection(server.ServerConnection);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandTimeout = 60;
        cmd.CommandText = """
            SELECT d.name, d.state_desc,
                   CAST(SUM(CAST(mf.size AS bigint)) * 8 / 1024.0 AS decimal(18, 1)) AS size_mb
            FROM sys.databases d LEFT JOIN sys.master_files mf ON mf.database_id = d.database_id
            WHERE d.database_id > 4
            GROUP BY d.name, d.state_desc ORDER BY d.name
            """;
        var list = new List<DbInfo>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var name = r.GetString(0);
            backups.TryGetValue(BackupKey(server.Key, name), out var b);
            list.Add(new DbInfo(server.Key, name, r.GetString(1), r.IsDBNull(2) ? null : r.GetDecimal(2),
                b.File is null ? null : b.At, b.File));
        }
        return list;
    }

    private static string BackupKey(string server, string db) => server.ToLowerInvariant() + "|" + db.ToLowerInvariant();

    /// <summary>
    /// The newest verified .bak per server and database under <see cref="BackupRoot"/>: mindattic-01\&lt;repo&gt;\&lt;date&gt;\&lt;db&gt;.bak,
    /// local\localhost\&lt;db&gt;\*.bak, local\localdb__MSSQLLocalDB\&lt;db&gt;\*.bak and mesh\(tickets|mesh)-*.bak.
    /// </summary>
    public static Dictionary<string, (DateTime At, string File)> NewestBackups()
    {
        var newest = new Dictionary<string, (DateTime At, string File)>(StringComparer.OrdinalIgnoreCase);
        void Offer(string server, string db, FileInfo f)
        {
            var k = BackupKey(server, db);
            if (!newest.TryGetValue(k, out var cur) || f.LastWriteTime > cur.At) newest[k] = (f.LastWriteTime, f.FullName);
        }
        var root = BackupRoot;
        var server01 = Path.Combine(root, "mindattic-01");
        if (Directory.Exists(server01))
            foreach (var f in new DirectoryInfo(server01).EnumerateFiles("*.bak", SearchOption.AllDirectories))
                Offer("mindattic-01", Path.GetFileNameWithoutExtension(f.Name), f);
        var mesh = Path.Combine(root, "mesh");
        if (Directory.Exists(mesh))
            foreach (var f in new DirectoryInfo(mesh).EnumerateFiles("*.bak"))
            {
                if (f.Name.StartsWith("tickets-", StringComparison.OrdinalIgnoreCase)) Offer("mindattic-01", "MindAttic.Tickets", f);
                else if (f.Name.StartsWith("mesh-", StringComparison.OrdinalIgnoreCase)) Offer("mindattic-01", "MindAttic.Mesh", f);
            }
        foreach (var (server, folder) in new[] { ("local", "localhost"), ("localdb", "localdb__MSSQLLocalDB") })
        {
            var dir = Path.Combine(root, "local", folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var dbDir in new DirectoryInfo(dir).EnumerateDirectories())
                foreach (var f in dbDir.EnumerateFiles("*.bak"))
                    Offer(server, dbDir.Name, f);
        }
        return newest;
    }

    /// <summary>
    /// Finds the database <paramref name="spec"/> names: "server:db", a database name, or a Vault Databases entry name.
    /// Returns the server and the database; throws a usage error when it is unknown or on more than one server.
    /// </summary>
    public static (DbServer Server, string Database, string Connection) Resolve(string spec)
    {
        string? serverKey = null;
        var name = spec.Trim();
        var colon = name.IndexOf(':');
        if (colon > 0 && !name.StartsWith('(')) { serverKey = name[..colon]; name = name[(colon + 1)..]; }

        // A Vault entry name (e.g. IdiotProofHistory) stands for its database on mindattic-01.
        DatabaseEntry? vault = null;
        try { vault = DatabaseRegistry.Default.Get(name); } catch (Exception) { /* no Vault: names only */ }
        var servers = Servers().Where(s => serverKey is null || string.Equals(s.Key, serverKey, StringComparison.OrdinalIgnoreCase)).ToList();
        if (servers.Count == 0) throw new UsageException($"Unknown server '{serverKey}'. Servers: mindattic-01, local, localdb.");

        var hits = new List<(DbServer, string)>();
        var unreachable = new List<string>();
        foreach (var s in servers)
        {
            if (s.ServerConnection is null) { unreachable.Add($"{s.Key}: {s.Problem}"); continue; }
            try
            {
                using var c = new SqlConnection(s.ServerConnection);
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT name FROM sys.databases WHERE name = @n OR name = @v";
                cmd.Parameters.AddWithValue("@n", name);
                cmd.Parameters.AddWithValue("@v", (s.Key == "mindattic-01" ? vault?.Database : null) ?? name);
                using var r = cmd.ExecuteReader();
                var found = new List<string>();
                while (r.Read()) found.Add(r.GetString(0));
                var exact = found.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)) ?? found.FirstOrDefault();
                if (exact is not null) hits.Add((s, exact));
            }
            catch (SqlException ex) { unreachable.Add($"{s.Key}: {RunCommand.FirstLine(ex.Message)}"); }
        }
        if (hits.Count == 0)
            throw new InvalidOperationException($"No database '{spec}' found" + (unreachable.Count > 0 ? $" (not reachable: {string.Join("; ", unreachable)})" : "") + ". 'db list' shows them all.");
        // On more than one server: mindattic-01 is the live one (the others hold local copies), so a bare name means it.
        var pick = hits.Count == 1 ? hits[0] : hits.FirstOrDefault(h => h.Item1.Key == "mindattic-01");
        if (pick.Item1 is null)
            throw new InvalidOperationException($"'{spec}' is on more than one server; say which: {string.Join(", ", hits.Select(h => $"{h.Item1.Key}:{h.Item2}"))}.");
        if (hits.Count > 1)
            Console.Error.WriteLine($"-- '{spec}' is also on {string.Join(", ", hits.Where(h => h != pick).Select(h => $"{h.Item1.Key}:{h.Item2}"))}; using {pick.Item1.Key}:{pick.Item2}");
        var (server, db) = pick;
        return (server, db, ConnectionFor(server, db));
    }

    /// <summary>
    /// mindattic-01: the Vault entry for that database when there is one (its owner login), else the server-level login.
    /// Elsewhere: Windows authentication.
    /// </summary>
    private static string ConnectionFor(DbServer server, string db)
    {
        if (server.Key == "mindattic-01")
        {
            try
            {
                var registry = DatabaseRegistry.Default;
                var adminHost = registry.Get(AdminEntry)?.Host;
                foreach (var (entryName, entry) in registry.Load())
                    if (string.Equals(entry.Database, db, StringComparison.OrdinalIgnoreCase) && string.Equals(entry.Host, adminHost, StringComparison.OrdinalIgnoreCase)
                        && registry.Resolve(entryName, AppName) is { } own)
                        return own;
            }
            catch (Exception) { /* fall back to the server-level login */ }
        }
        return WithDatabase(server.ServerConnection!, db);
    }

    // T-SQL that changes something: anything but a plain read. Comments and string literals are removed first.
    private static readonly Regex WriteWords = new(
        @"\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|CREATE|TRUNCATE|EXEC|EXECUTE|GRANT|REVOKE|DENY|KILL|BACKUP|RESTORE|SHUTDOWN|DBCC|RECONFIGURE|INTO|BULK|OPENROWSET|WRITETEXT|UPDATETEXT|SP_\w+|XP_\w+)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>True when <paramref name="sql"/> may write: it uses any statement but a read.</summary>
    public static bool IsWrite(string sql)
    {
        var bare = Regex.Replace(sql, @"--[^\n]*|/\*.*?\*/|'(?:[^']|'')*'", " ", RegexOptions.Singleline);
        return WriteWords.IsMatch(bare);
    }

    /// <summary>Runs <paramref name="sql"/> and prints every result set and row count. Returns the exit code.</summary>
    public static int Execute(string connection, string sql, int timeoutSeconds, bool json, bool showAffected)
    {
        using var c = new SqlConnection(connection);
        var messages = new List<string>();
        c.InfoMessage += (_, e) => messages.Add(e.Message);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = timeoutSeconds;
        var affected = new List<int>();
        cmd.StatementCompleted += (_, e) => affected.Add(e.RecordCount);
        var sets = new List<List<Dictionary<string, object?>>>();
        using (var r = cmd.ExecuteReader())
        {
            do
            {
                if (r.FieldCount == 0) continue;
                var cols = Enumerable.Range(0, r.FieldCount).Select(i => r.GetName(i) is { Length: > 0 } n ? n : $"col{i + 1}").ToArray();
                var rows = new List<object?[]>();
                while (r.Read())
                {
                    var vals = new object?[r.FieldCount];
                    for (var i = 0; i < r.FieldCount; i++) vals[i] = r.IsDBNull(i) ? null : r.GetValue(i);
                    rows.Add(vals);
                }
                if (json) sets.Add(rows.Select(v => cols.Select((col, i) => (col, v[i])).ToDictionary(x => x.col, x => x.Item2)).ToList());
                else PrintTable(cols, rows);
            } while (r.NextResult());
        }
        if (json) { Json.Write(new { resultSets = sets, rowsAffected = affected, messages }); return 0; }
        foreach (var m in messages) Console.WriteLine(m);
        if (showAffected && affected.Count > 0) Console.WriteLine($"({string.Join(", ", affected.Select(a => $"{a} row(s)"))})");
        return 0;
    }

    private static void PrintTable(string[] cols, List<object?[]> rows)
    {
        const int maxWidth = 60;
        string Cell(object? v) => v switch
        {
            null => "NULL",
            byte[] b => "0x" + Convert.ToHexString(b.Length > 24 ? b[..24] : b) + (b.Length > 24 ? "..." : ""),
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.fff"),
            _ => (Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "").Replace('\n', ' ').Replace('\r', ' '),
        };
        var text = rows.Select(r => r.Select(Cell).Select(s => s.Length > maxWidth ? s[..(maxWidth - 3)] + "..." : s).ToArray()).ToList();
        var widths = cols.Select((c, i) => Math.Min(maxWidth, Math.Max(c.Length, text.Count == 0 ? 0 : text.Max(t => t[i].Length)))).ToArray();
        Console.WriteLine(string.Join("  ", cols.Select((c, i) => c.PadRight(widths[i]))).TrimEnd());
        Console.WriteLine(string.Join("  ", widths.Select(w => new string('-', w))));
        foreach (var t in text) Console.WriteLine(string.Join("  ", t.Select((s, i) => s.PadRight(widths[i]))).TrimEnd());
        Console.WriteLine($"({rows.Count} row{(rows.Count == 1 ? "" : "s")})");
        Console.WriteLine();
    }

    /// <summary>
    /// Runs one of the backup scripts (scripts\Backup-ServerSql.ps1 or Backup-LocalSql.ps1) on this console, so a forced
    /// backup is exactly the nightly one: same folders, same RESTORE VERIFYONLY, same retention. Returns its exit code.
    /// </summary>
    public static int RunScript(string script, string arguments)
    {
        var path = Path.Combine(SchedulerPaths.Repo, "scripts", script);
        if (!File.Exists(path)) throw new InvalidOperationException($"{path} not found (set {SchedulerPaths.RepoEnvVar} to the repo checkout)");
        var command = $"& '{path.Replace("'", "''")}' {arguments}; exit $LASTEXITCODE";
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", command }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start powershell.exe");
        p.WaitForExit();
        return p.ExitCode;
    }

    /// <summary>A PowerShell string array literal: 'a','b'.</summary>
    public static string PsList(IEnumerable<string> items) => string.Join(",", items.Select(i => "'" + i.Replace("'", "''") + "'"));

    public static string Size(decimal? mb) => mb is null ? "?" : mb >= 1024 ? $"{mb / 1024:N1} GB" : $"{mb:N1} MB";

    public static string Age(DateTime? at)
    {
        if (at is null) return "never";
        var d = DateTime.Now - at.Value;
        var ago = d.TotalHours < 1 ? $"{d.TotalMinutes:N0}m" : d.TotalDays < 2 ? $"{d.TotalHours:N0}h" : $"{d.TotalDays:N0}d";
        return $"{at:yyyy-MM-dd HH:mm} ({ago} ago)";
    }

    public static string Plain(string s) => new StringBuilder(s).Replace('\r', ' ').Replace('\n', ' ').ToString();
}
