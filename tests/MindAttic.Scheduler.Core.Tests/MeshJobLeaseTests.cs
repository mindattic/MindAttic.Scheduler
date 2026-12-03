using MindAttic.Scheduler.Core;
using Microsoft.Data.SqlClient;
using NUnit.Framework;

namespace MindAttic.Scheduler.Core.Tests;

/// <summary>The mesh job lease against a scratch LocalDB copy of the Orchestrator's mesh tables (schema v4), dropped afterwards
/// (M.SCHD-T150).</summary>
public sealed class MeshJobLeaseTests
{
    private const string Master = @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;TrustServerCertificate=true";
    private const string Job = "Orchestrator.Mesh.Backup";
    private string dbName = "";
    private readonly SchedulerVaultSettings settings = new() { MeshLeaseMinutes = 10, MeshGraceMinutes = 5, MeshFiringWindowMinutes = 10 };

    private string ConnectionString =>
        $@"Server=(localdb)\MSSQLLocalDB;Database={dbName};Integrated Security=true;TrustServerCertificate=true;Connect Timeout=30";

    private MeshJobLease Node(string machine) => new(ConnectionString, machine, settings);

    [SetUp]
    public void SetUp()
    {
        if (!LocalDb.Installed()) Assert.Ignore("LocalDB (SqlLocalDB.exe) is not installed on this machine.");
        dbName = $"MindAttic.Scheduler.MeshTests.{Guid.NewGuid():N}";
        Exec(Master, $"CREATE DATABASE [{dbName}];");
        Exec(ConnectionString, """
            CREATE TABLE dbo.mesh_claims (
                ticket NVARCHAR(64) NOT NULL PRIMARY KEY, holder NVARCHAR(128) NULL, cli INT NULL, session NVARCHAR(128) NULL,
                login NVARCHAR(256) NULL, repo NVARCHAR(256) NULL, generation BIGINT NOT NULL DEFAULT 0, granted DATETIME2 NULL,
                renewed DATETIME2 NULL, expires DATETIME2 NULL, request_id NVARCHAR(64) NULL);
            CREATE TABLE dbo.mesh_state (name NVARCHAR(64) NOT NULL PRIMARY KEY, value_utc DATETIME2 NULL);
            CREATE TABLE dbo.mesh_meta (name NVARCHAR(64) NOT NULL PRIMARY KEY, value BIGINT NOT NULL, changed DATETIME2 NOT NULL);
            """);
    }

    [TearDown]
    public void TearDown()
    {
        if (dbName.Length == 0) return;
        try
        {
            SqlConnection.ClearAllPools();
            Exec(Master, $"IF DB_ID(N'{dbName}') IS NOT NULL BEGIN ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{dbName}]; END");
        }
        catch (SqlException) { /* best effort */ }
    }

    private static void Exec(string connection, string sql)
    {
        using var c = new SqlConnection(connection);
        c.Open();
        using var cmd = new SqlCommand(sql, c);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Moves the job's row <paramref name="minutes"/> into the past, as if that much time had gone by.</summary>
    private void Age(int minutes) => Exec(ConnectionString, $"""
        UPDATE dbo.mesh_claims SET granted = DATEADD(MINUTE, -{minutes}, granted), renewed = DATEADD(MINUTE, -{minutes}, renewed),
            expires = DATEADD(MINUTE, -{minutes}, expires) WHERE ticket = N'{MeshJobLease.KeyOf(Job)}';
        """);

    [Test]
    public void OnlyOneNodeWinsAFiring()
    {
        var a = Node("alpha").Take(Job);
        var b = Node("beta").Take(Job);
        Assert.That(a.Granted, Is.True);
        Assert.That(b.Granted, Is.False);
        Assert.That(b.Holder, Is.EqualTo("alpha"));
        Assert.That(b.Running, Is.True);
        Assert.That(b.Skip(Job), Does.StartWith($"{Job} is running on alpha"));
    }

    [Test]
    public void AFinishedFiringIsNotRunAgainWithinTheWindow()
    {
        var alpha = Node("alpha");
        var a = alpha.Take(Job);
        Assert.That(alpha.Finish(Job, a.Generation), Is.True);
        var b = Node("beta").Take(Job);
        Assert.That(b.Granted, Is.False);
        Assert.That(b.Running, Is.False);
        Assert.That(b.Skip(Job), Does.StartWith($"{Job} ran on alpha at "));
        Assert.That(alpha.Take(Job).Granted, Is.False, "the winner's own later copy of the firing skips too");
    }

    [Test]
    public void TheNextFiringMayRunOnAnotherNode()
    {
        var alpha = Node("alpha");
        alpha.Finish(Job, alpha.Take(Job).Generation);
        Age(11);
        var b = Node("beta").Take(Job);
        Assert.That(b.Granted, Is.True);
    }

    [Test]
    public void ADeadWinnersLeaseFreesTheJobOnlyAfterLeaseAndGrace()
    {
        Node("alpha").Take(Job);
        Age(12); // past the window and the 10-minute lease, inside the 5-minute grace
        Assert.That(Node("beta").Take(Job).Granted, Is.False);
        Age(4);
        Assert.That(Node("beta").Take(Job).Granted, Is.True);
    }

    [Test]
    public void ANewGrantFencesTheOldHolder()
    {
        var alpha = Node("alpha");
        var old = alpha.Take(Job);
        Age(16);
        var beta = Node("beta");
        var now = beta.Take(Job);
        Assert.That(now.Generation, Is.GreaterThan(old.Generation));
        Assert.That(alpha.Renew(Job, old.Generation), Is.False);
        Assert.That(alpha.Finish(Job, old.Generation), Is.False);
        Assert.That(beta.Renew(Job, now.Generation), Is.True);
    }

    [Test]
    public void ARestoreEpochBumpFencesEarlierGrantsAndStartsAtTheNewFloor()
    {
        var alpha = Node("alpha");
        var old = alpha.Take(Job);
        Exec(ConnectionString, "INSERT dbo.mesh_meta (name, value, changed) VALUES (N'restore_epoch', 1, SYSUTCDATETIME());");
        Assert.That(alpha.Renew(Job, old.Generation), Is.False);
        var again = Node("beta").Take(Job);
        Assert.That(again.Granted, Is.True);
        Assert.That(again.Generation, Is.EqualTo((1L << 32) + 1));
    }

    [Test]
    public void TheRowNamesTheScheduler()
    {
        Node("alpha").Take(Job);
        using var c = new SqlConnection(ConnectionString);
        c.Open();
        using var cmd = new SqlCommand($"SELECT repo, cli FROM dbo.mesh_claims WHERE ticket = N'{MeshJobLease.KeyOf(Job)}'", c);
        using var r = cmd.ExecuteReader();
        Assert.That(r.Read(), Is.True);
        Assert.That(r.GetString(0), Is.EqualTo(MeshJobLease.Owner));
        Assert.That(r.IsDBNull(1), Is.True);
    }

    [Test]
    public void GateHoldsTheLeaseWhileRunningAndFinishesOnDispose()
    {
        var manifest = Path.Combine(Path.GetTempPath(), $"scheduler-jobs-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(manifest, $$"""{ "jobs": [ { "name": "{{Job}}", "scope": "mesh" } ] }""");
            using (var gate = JobGate.For(Job, manifest, settings, _ => { }, () => ("alpha", Node("alpha"))))
            {
                Assert.That(gate.Run, Is.True);
                Assert.That(Node("beta").Take(Job).Running, Is.True);
            }
            var after = Node("beta").Take(Job);
            Assert.That((after.Granted, after.Running, after.Holder), Is.EqualTo((false, false, "alpha")));
        }
        finally { File.Delete(manifest); }
    }
}
