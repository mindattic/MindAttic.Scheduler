using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The lease that makes a mesh job run on exactly one node per firing (M.SCHD-T150, docs/MESH_JOBS.md). It is a row of the
/// Orchestrator's <c>mesh_claims</c> table in the shared mesh database, keyed <see cref="KeyPrefix"/> + the job's name, and
/// fenced as the ticket claims are (MindAttic.Orchestrator Mesh/MeshClaims.cs, docs/MESH_ARCHITECTURE.md f): one conditional
/// UPDATE on the database's own clock grants it, every grant bumps the row's generation, the generation carries the restore
/// epoch (<c>mesh_meta.restore_epoch</c>) in its high bits, and renewing or finishing names the generation held, so a node whose
/// lease was re-granted elsewhere (or granted before a restore) can't touch the newer one. A lost answer is sent again under the
/// same request ID, which the database takes as the same grant.
/// <para>On top of the ticket rule, a job's firing is remembered: once a node is granted the job, no node is granted it again for
/// the firing window, so the other nodes' copies of the same firing skip even after the winner has finished. A finished run
/// leaves its row with <c>expires = renewed</c> and its holder named, so a skip can say where it ran; a node that died mid-run
/// stops renewing, and after the lease and the grace the next firing (or a retry) may run elsewhere.</para>
/// <para>The config is the Orchestrator's (<c>%APPDATA%\MindAttic\Mesh\database.json</c>, <c>SqlServer</c> and <c>Machine</c>):
/// setup-node writes it with the server's certificate pinned and the login's password sealed beside it in <c>sql-login.json</c>
/// (<see cref="MeshSqlLogin"/>, M.SCHD-T154). No config is a mesh
/// of one: every job runs here.</para>
/// </summary>
public sealed class MeshJobLease(string connection, string machine, SchedulerVaultSettings settings)
{
    /// <summary>The <c>mesh_claims</c> key prefix of a mesh job's lease: not a ticket, so the Orchestrator's lease pass leaves it alone.</summary>
    public const string KeyPrefix = "SCHED_JOB:";

    /// <summary>Overrides the file's connection string, as in the Orchestrator.</summary>
    public const string EnvVar = "MINDATTIC_MESH_SQLSERVER";

    /// <summary>What <c>repo</c> says on a mesh job's row, so a reader of <c>mesh_claims</c> knows whose it is.</summary>
    public const string Owner = "MindAttic.Scheduler";

    public static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MindAttic", "Mesh", "database.json");

    public string Machine => machine;

    internal string Connection => connection;

    /// <summary>A claim's answer: <see cref="Granted"/> with its <see cref="Generation"/>, or who has this firing.</summary>
    public sealed record Claim(bool Granted, long Generation, string? Holder, DateTime? GrantedAt, bool Running)
    {
        /// <summary>Why this node skips the job: running or already run on another node, or run here this firing. A holder that
        /// is <paramref name="here"/> (case ignored) is this machine's own earlier copy of the firing, and the line says so.</summary>
        public string Skip(string job, string? here = null)
        {
            var time = GrantedAt is { } g ? $"{DateTime.SpecifyKind(g, DateTimeKind.Utc).ToLocalTime():HH:mm}" : null;
            if (here is not null && string.Equals(Holder?.Trim(), here.Trim(), StringComparison.OrdinalIgnoreCase))
                return Running
                    ? $"{job} is already running here" + (time is null ? "" : $" (since {time})") + " this firing; skipped"
                    : $"{job} already ran here" + (time is null ? "" : $" at {time}") + " this firing; skipped";
            var where = Holder ?? "another node";
            return Running
                ? $"{job} is running on {where}" + (time is null ? "" : $" (since {time})") + "; skipped here"
                : $"{job} ran on {where}" + (time is null ? "" : $" at {time}") + "; skipped here";
        }
    }

    /// <summary>This machine's name in the mesh and its lease client; the lease is null when this machine isn't in a mesh.
    /// The name is the config's <c>Machine</c>, else this computer's name in lower case, as the Orchestrator names it. A connection
    /// string without its password gets it from the sealed login beside the config (<see cref="MeshSqlLogin"/>); tests pass a fake
    /// <paramref name="unprotect"/>.</summary>
    public static (string Machine, MeshJobLease? Lease) ForThisMachine(SchedulerVaultSettings settings, string? path = null,
        Func<byte[], byte[]?>? unprotect = null)
    {
        string? connection = Environment.GetEnvironmentVariable(EnvVar);
        string? name = null;
        var file = path ?? ConfigPath;
        try
        {
            if (File.Exists(file))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (string.IsNullOrWhiteSpace(connection) && doc.RootElement.TryGetProperty("SqlServer", out var s) && s.ValueKind == JsonValueKind.String)
                    connection = s.GetString();
                if (doc.RootElement.TryGetProperty("Machine", out var m) && m.ValueKind == JsonValueKind.String)
                    name = m.GetString();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        connection = MeshSqlLogin.Fill(connection, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, MeshSqlLogin.FileName), unprotect);
        var me = string.IsNullOrWhiteSpace(name) ? Environment.MachineName.ToLowerInvariant() : name.Trim();
        return (me, string.IsNullOrWhiteSpace(connection) ? null : new MeshJobLease(connection, me, settings));
    }

    /// <summary>The <c>mesh_claims</c> key of <paramref name="job"/>; throws when it doesn't fit the table's 64 characters.</summary>
    public static string KeyOf(string job)
    {
        var key = (KeyPrefix + job.Trim()).ToUpperInvariant();
        if (key.Length > 64) throw new ArgumentException($"Job name '{job}' is too long for a mesh lease ({key.Length} > 64 with its prefix).", nameof(job));
        return key;
    }

    /// <summary>The firing window of a job with <paramref name="schedule"/>: the firing-window setting, but never more than half
    /// the job's shortest <c>every</c> interval, so the next firing on the same machine is a new firing even when this one was
    /// granted late (after claim retries) and the window setting is longer than the interval.</summary>
    public static TimeSpan FiringWindow(IEnumerable<ScheduleEntry>? schedule, SchedulerVaultSettings settings)
    {
        var window = TimeSpan.FromMinutes(Math.Max(1, settings.MeshFiringWindowMinutes));
        foreach (var e in schedule ?? [])
            if (TimeSpan.TryParse(e.Every, out var every) && every > TimeSpan.Zero && every / 2 < window)
                window = every / 2;
        return window < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : window;
    }

    /// <summary>Asks for <paramref name="job"/>'s lease for this firing, which lasts <paramref name="window"/> (the
    /// firing-window setting when null). Throws <see cref="SqlException"/> when the shared database can't be reached; a lost
    /// answer is retried under the same request ID up to the claim retries.</summary>
    public Claim Take(string job, TimeSpan? window = null)
    {
        var requestId = Guid.NewGuid().ToString("N");
        var windowSeconds = (int)Math.Max(1, (window ?? FiringWindow(null, settings)).TotalSeconds);
        for (var attempt = 0; ; attempt++)
        {
            var sent = false;
            try { return TakeOnce(KeyOf(job), requestId, windowSeconds, ref sent); }
            catch (SqlException) when (sent && attempt < Math.Max(0, settings.MeshClaimRetries)) { }
        }
    }

    /// <summary>Declares <c>@floor</c>, the current restore epoch's lowest generation (the epoch above the low 32 bits, the
    /// Orchestrator's MeshClaims.EpochShift).</summary>
    internal const string FloorSql = """
        DECLARE @floor BIGINT = ISNULL((SELECT value FROM dbo.mesh_meta WHERE name = N'restore_epoch'), 0) * POWER(CAST(2 AS BIGINT), 32);
        """;

    internal const string TakeSql = $"""
        DECLARE @now DATETIME2 = SYSUTCDATETIME();
        DECLARE @recovered DATETIME2 = (SELECT value_utc FROM dbo.mesh_state WHERE name = N'recovered_at');
        {FloorSql}
        IF NOT EXISTS (SELECT 1 FROM dbo.mesh_claims WHERE ticket = @t)
        BEGIN TRY
            INSERT dbo.mesh_claims (ticket, generation) VALUES (@t, @floor);
        END TRY
        BEGIN CATCH
            IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
        END CATCH;
        UPDATE dbo.mesh_claims SET
            generation = CASE WHEN generation < @floor THEN @floor + 1 WHEN holder = @m AND request_id = @rid THEN generation ELSE generation + 1 END,
            granted = CASE WHEN generation >= @floor AND holder = @m AND request_id = @rid THEN granted ELSE @now END,
            holder = @m, cli = NULL, session = NULL, login = NULL, repo = @owner, request_id = @rid,
            renewed = @now, expires = DATEADD(MINUTE, @lease, @now)
        OUTPUT inserted.generation
        WHERE ticket = @t AND (
            (holder = @m AND request_id = @rid AND generation >= @floor)
            OR ((holder IS NULL OR generation < @floor OR expires IS NULL OR expires <= renewed
                    OR DATEADD(MINUTE, @grace, CASE WHEN @recovered > expires THEN @recovered ELSE expires END) < @now)
                AND (granted IS NULL OR generation < @floor OR granted <= DATEADD(SECOND, -@window, @now))));
        SELECT holder, granted, CASE WHEN holder IS NOT NULL AND expires > renewed THEN 1 ELSE 0 END FROM dbo.mesh_claims WHERE ticket = @t;
        """;

    private Claim TakeOnce(string key, string requestId, int windowSeconds, ref bool sent)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = TakeSql;
        cmd.Parameters.AddWithValue("@t", key);
        cmd.Parameters.AddWithValue("@m", machine);
        cmd.Parameters.AddWithValue("@rid", requestId);
        cmd.Parameters.AddWithValue("@owner", Owner);
        cmd.Parameters.AddWithValue("@lease", Math.Max(1, settings.MeshLeaseMinutes));
        cmd.Parameters.AddWithValue("@grace", Math.Max(0, settings.MeshGraceMinutes));
        cmd.Parameters.AddWithValue("@window", windowSeconds);
        sent = true;
        using var r = cmd.ExecuteReader();
        if (r.Read()) return new(true, r.GetInt64(0), machine, null, true);
        r.NextResult();
        if (!r.Read()) return new(false, 0, null, null, false);
        return new(false, 0, r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetDateTime(1), r.GetInt32(2) == 1);
    }

    /// <summary>Extends this node's lease on <paramref name="job"/> at <paramref name="generation"/>; false when it was lost
    /// (granted elsewhere after it lapsed, or before a restore).</summary>
    public bool Renew(string job, long generation) => Affected($"""
        {FloorSql}
        UPDATE dbo.mesh_claims SET renewed = SYSUTCDATETIME(), expires = DATEADD(MINUTE, @lease, SYSUTCDATETIME())
        WHERE ticket = @t AND holder = @m AND generation = @g AND @g >= @floor;
        """, job, generation) > 0;

    /// <summary>Marks this node's run of <paramref name="job"/> at <paramref name="generation"/> finished: the lease ends now and
    /// the row keeps naming this node, so the firing's other copies say where it ran. Nothing when the lease was lost.</summary>
    public bool Finish(string job, long generation) => Affected($"""
        {FloorSql}
        DECLARE @now DATETIME2 = SYSUTCDATETIME();
        UPDATE dbo.mesh_claims SET renewed = @now, expires = @now
        WHERE ticket = @t AND holder = @m AND generation = @g AND @g >= @floor;
        """, job, generation) > 0;

    private int Affected(string sql, string job, long generation)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@t", KeyOf(job));
        cmd.Parameters.AddWithValue("@m", machine);
        cmd.Parameters.AddWithValue("@g", generation);
        cmd.Parameters.AddWithValue("@lease", Math.Max(1, settings.MeshLeaseMinutes));
        return cmd.ExecuteNonQuery();
    }

    /// <summary>The renewal interval: a third of the lease, as the Orchestrator's daemon renews ticket claims.</summary>
    public TimeSpan RenewEvery => TimeSpan.FromMinutes(Math.Max(1, settings.MeshLeaseMinutes) / 3.0);

    /// <summary>Opens the shared database. No DDL: <c>mesh_claims</c>, <c>mesh_state</c> and <c>mesh_meta</c> are the
    /// Orchestrator's mesh schema (v4), which every mesh node already has.</summary>
    private SqlConnection Open()
    {
        var c = new SqlConnection(new SqlConnectionStringBuilder(connection)
        {
            ConnectTimeout = Math.Max(1, settings.MeshConnectTimeoutSeconds),
        }.ConnectionString);
        try
        {
            c.Open();
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }
}
