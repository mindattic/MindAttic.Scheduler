using System.Text.Json;
using Microsoft.Data.SqlClient;
using MindAttic.Vault.Databases;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The MindAttic.Scheduler database (M.SCHD-T42): where every job run is recorded. It lives on the SQL
/// Server on mindattic-01 (M.SCHD-T222, MAT-T590), reached through the MindAttic Vault Databases entry
/// <see cref="VaultEntry"/>; any other SQL Server works through a connection string (M.SCHD-T58).
/// <see cref="Migrate"/> is the only code that runs DDL.
/// </summary>
public sealed class SchedulerDb
{
    /// <summary>A full connection string; wins over everything else.</summary>
    public const string EnvVar = "MINDATTIC_SCHEDULER_SQL";

    /// <summary>The database's name, the same locally and on Azure.</summary>
    public const string DatabaseName = "MindAttic.Scheduler";

    /// <summary>The schema version <see cref="Migrate"/> brings the database to.</summary>
    public const int SchemaVersion = 3;

    /// <summary>
    /// The MindAttic Vault Databases entry used when nothing else is configured
    /// (<c>%APPDATA%\MindAttic\Databases\providers.json</c>, server mindattic-01, the password sealed in its passwordFile).
    /// </summary>
    public const string VaultEntry = "MindAttic.Scheduler";

    private const string ApplicationName = "MindAttic.Scheduler";

    /// <summary>The connection string this instance uses.</summary>
    public string ConnectionString { get; }

    /// <summary>Where <see cref="ConnectionString"/> came from: env, database.json or vault.</summary>
    public string Source { get; }

    /// <summary>Uses <paramref name="connectionString"/> as given.</summary>
    public SchedulerDb(string connectionString, string source = "explicit")
    {
        ConnectionString = connectionString;
        Source = source;
        EntraTokenCache.Use(connectionString);
    }

    /// <summary>
    /// The connection the machine is configured for: <see cref="EnvVar"/>, else
    /// <c>%APPDATA%\MindAttic\MindAttic.Scheduler\database.json</c> (<c>{"SqlServer": "..."}</c>), else the Vault
    /// Databases entry <see cref="VaultEntry"/>. There is no LocalDB fallback any more (M.SCHD-T222): with none of the
    /// three it throws <see cref="InvalidOperationException"/> naming what to set.
    /// </summary>
    public static SchedulerDb FromEnvironment(string? databaseConfigPath = null) =>
        FromEnvironment(databaseConfigPath, static () => DatabaseRegistry.Default.Resolve(VaultEntry, ApplicationName));

    internal static SchedulerDb FromEnvironment(string? databaseConfigPath, Func<string?> vault)
    {
        if (Environment.GetEnvironmentVariable(EnvVar) is { Length: > 0 } env) return new SchedulerDb(env, "env");
        var path = databaseConfigPath ?? SchedulerPaths.DatabaseConfig;
        try
        {
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("SqlServer", out var s) && s.ValueKind == JsonValueKind.String &&
                    s.GetString() is { Length: > 0 } cs)
                    return new SchedulerDb(cs, "database.json");
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        string? resolved = null;
        Exception? vaultError = null;
        try { resolved = vault(); }
        catch (Exception ex) { vaultError = ex; }
        if (string.IsNullOrWhiteSpace(resolved))
            throw new InvalidOperationException(
                $"No Scheduler database is configured: add the Databases entry '{VaultEntry}' to the MindAttic Vault " +
                $"(%APPDATA%\\MindAttic\\Databases\\providers.json, server mindattic-01), set {EnvVar}, or put " +
                $"{{\"SqlServer\": \"<connection string>\"}} in {path}." +
                (vaultError is null ? "" : $" Vault: {vaultError.Message}"), vaultError);
        return new SchedulerDb(resolved, "vault");
    }

    /// <summary>Server and database, without credentials, for messages.</summary>
    public string Describe()
    {
        try
        {
            var b = new SqlConnectionStringBuilder(ConnectionString);
            return $"{b.DataSource}/{b.InitialCatalog} ({Source})";
        }
        catch (ArgumentException) { return $"(unreadable connection string, {Source})"; }
    }

    /// <summary>
    /// True when the connection points at Azure SQL, where the database is made by
    /// deploy-azure-db.ps1 (a logical server's master can't be used to create it here).
    /// </summary>
    public bool IsAzureSql
    {
        get
        {
            try
            {
                var host = new SqlConnectionStringBuilder(ConnectionString).DataSource;
                return host.Contains(".database.windows.net", StringComparison.OrdinalIgnoreCase)
                    || host.Contains(".database.azure.com", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { return false; }
        }
    }

    /// <summary>Opens a connection.</summary>
    public SqlConnection Open()
    {
        var c = new SqlConnection(ConnectionString);
        c.Open();
        return c;
    }

    /// <summary>
    /// Creates the schema if it isn't there (idempotent). On any SQL Server but Azure SQL
    /// (mindattic-01, M.SCHD-T222) the database itself is created first when missing, which needs a
    /// login that can connect to master; on Azure SQL it is made by deploy-azure-db.ps1.
    /// </summary>
    public void Migrate()
    {
        if (!IsAzureSql) EnsureDatabase();
        using var c = Open();
        foreach (var batch in SchemaBatches)
        {
            using var cmd = new SqlCommand(batch, c) { CommandTimeout = 60 };
            cmd.ExecuteNonQuery();
        }
        using var v = new SqlCommand(
            """
            IF EXISTS (SELECT 1 FROM Meta.SchemaVersion WHERE Id = 1)
                UPDATE Meta.SchemaVersion SET Version = @v, AppliedAt = SYSDATETIMEOFFSET() WHERE Id = 1 AND Version < @v;
            ELSE
                INSERT Meta.SchemaVersion (Id, Version, AppliedAt) VALUES (1, @v, SYSDATETIMEOFFSET());
            """, c);
        v.Parameters.AddWithValue("@v", SchemaVersion);
        v.ExecuteNonQuery();
    }

    /// <summary>The schema version recorded in the database, or null when it has none.</summary>
    public int? ReadSchemaVersion()
    {
        using var c = Open();
        using var cmd = new SqlCommand(
            "IF OBJECT_ID(N'Meta.SchemaVersion') IS NULL SELECT CAST(NULL AS int) ELSE SELECT Version FROM Meta.SchemaVersion WHERE Id = 1", c);
        return cmd.ExecuteScalar() is int i ? i : null;
    }

    private void EnsureDatabase()
    {
        var b = new SqlConnectionStringBuilder(ConnectionString);
        var name = string.IsNullOrEmpty(b.InitialCatalog) ? DatabaseName : b.InitialCatalog;
        b.InitialCatalog = "master";
        using var c = new SqlConnection(b.ConnectionString);
        c.Open();
        using var cmd = new SqlCommand(
            "IF DB_ID(@n) IS NULL BEGIN DECLARE @sql nvarchar(400) = N'CREATE DATABASE ' + QUOTENAME(@n); EXEC (@sql); END",
            c) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@n", name);
        cmd.ExecuteNonQuery();
    }

    private static readonly string[] SchemaBatches =
    [
        "IF SCHEMA_ID(N'Meta') IS NULL EXEC(N'CREATE SCHEMA Meta')",
        """
        IF OBJECT_ID(N'Meta.SchemaVersion') IS NULL
        CREATE TABLE Meta.SchemaVersion (
            Id int NOT NULL CONSTRAINT PK_SchemaVersion PRIMARY KEY,
            Version int NOT NULL,
            AppliedAt datetimeoffset NOT NULL)
        """,
        """
        IF OBJECT_ID(N'dbo.JobRun') IS NULL
        CREATE TABLE dbo.JobRun (
            Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_JobRun PRIMARY KEY,
            RunKey uniqueidentifier NOT NULL CONSTRAINT UQ_JobRun_RunKey UNIQUE,
            JobName nvarchar(200) NOT NULL,
            Host nvarchar(100) NOT NULL,
            Pid int NULL,
            Exclusive bit NOT NULL,
            QueuedAt datetimeoffset NOT NULL,
            StartedAt datetimeoffset NOT NULL,
            EndedAt datetimeoffset NULL,
            ExitCode int NULL,
            Outcome varchar(16) NOT NULL CONSTRAINT CK_JobRun_Outcome
                CHECK (Outcome IN ('running', 'succeeded', 'failed', 'abandoned', 'skipped')),
            Note nvarchar(400) NULL)
        """,
        // Version 3 (M.SCHD-T324): a firing skipped because the processes it needs aren't running is a 'skipped' run with its reason.
        "IF COL_LENGTH(N'dbo.JobRun', N'Note') IS NULL ALTER TABLE dbo.JobRun ADD Note nvarchar(400) NULL",
        """
        IF EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE name = N'CK_JobRun_Outcome' AND parent_object_id = OBJECT_ID(N'dbo.JobRun') AND definition NOT LIKE N'%skipped%')
        BEGIN
            ALTER TABLE dbo.JobRun DROP CONSTRAINT CK_JobRun_Outcome;
            ALTER TABLE dbo.JobRun ADD CONSTRAINT CK_JobRun_Outcome
                CHECK (Outcome IN ('running', 'succeeded', 'failed', 'abandoned', 'skipped'));
        END
        """,
        """
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JobRun_JobName_StartedAt' AND object_id = OBJECT_ID(N'dbo.JobRun'))
        CREATE INDEX IX_JobRun_JobName_StartedAt ON dbo.JobRun (JobName, StartedAt)
        """,
        """
        IF OBJECT_ID(N'dbo.DbSyncWatermark') IS NULL
        CREATE TABLE dbo.DbSyncWatermark (
            DatabaseName nvarchar(128) NOT NULL,
            TargetKey nvarchar(100) NOT NULL,
            LastVersion bigint NULL,
            LastStartUtc datetime2 NULL,
            LastEndUtc datetime2 NULL,
            LastOutcome varchar(16) NOT NULL CONSTRAINT CK_DbSyncWatermark_LastOutcome
                CHECK (LastOutcome IN ('succeeded', 'failed')),
            LastMessage nvarchar(max) NULL,
            CONSTRAINT PK_DbSyncWatermark PRIMARY KEY (DatabaseName, TargetKey))
        """,
        """
        IF OBJECT_ID(N'dbo.DbSyncTableState') IS NULL
        CREATE TABLE dbo.DbSyncTableState (
            DatabaseName nvarchar(128) NOT NULL,
            TargetKey nvarchar(100) NOT NULL,
            TableName nvarchar(200) NOT NULL,
            Method varchar(16) NOT NULL CONSTRAINT CK_DbSyncTableState_Method
                CHECK (Method IN ('tracked', 'hashdiff', 'temporal')),
            LastVersion bigint NULL,
            StateJson nvarchar(max) NULL,
            CONSTRAINT PK_DbSyncTableState PRIMARY KEY (DatabaseName, TargetKey, TableName))
        """,
    ];
}
