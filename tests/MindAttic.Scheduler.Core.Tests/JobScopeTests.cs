using MindAttic.Scheduler.Core;
using NUnit.Framework;

namespace MindAttic.Scheduler.Core.Tests;

/// <summary>A job's mesh scope in jobs.json and what run does with it on a machine (M.SCHD-T150).</summary>
public sealed class JobScopeTests
{
    private string manifest = "";

    [SetUp]
    public void SetUp() => manifest = Path.Combine(Path.GetTempPath(), $"scheduler-jobs-{Guid.NewGuid():N}.json");

    [TearDown]
    public void TearDown() => File.Delete(manifest);

    private static ManifestJob Job(JobScope scope, string? pin = null) => new("A.Job", [], null, false, true, scope, pin);

    [TestCase(null, JobScope.Machine)]
    [TestCase("", JobScope.Machine)]
    [TestCase("machine", JobScope.Machine)]
    [TestCase("Pinned", JobScope.Pinned)]
    [TestCase("MESH", JobScope.Mesh)]
    public void ParsesScope(string? text, JobScope expected) => Assert.That(ScopeDecision.ParseScope(text), Is.EqualTo(expected));

    [Test]
    public void UnknownScopeIsNull() => Assert.That(ScopeDecision.ParseScope("cluster"), Is.Null);

    [Test]
    public void ManifestReadsScopeAndPin()
    {
        File.WriteAllText(manifest, """
            { "jobs": [
                { "name": "Local", "schedule": { "every": "1h" } },
                { "name": "Data", "scope": "pinned", "pin": "snowcrash" },
                { "name": "PinOnly", "pin": "snowcrash" },
                { "name": "Once", "scope": "mesh" },
                { "name": "Typo", "scope": "meshy" },
                { "name": "NoPin", "scope": "pinned" }
            ] }
            """);
        var jobs = ManifestJob.Load(manifest).ToDictionary(j => j.Name);
        Assert.Multiple(() =>
        {
            Assert.That(jobs["Local"].Scope, Is.EqualTo(JobScope.Machine));
            Assert.That(jobs["Local"].ScopeProblem, Is.Null);
            Assert.That(jobs["Data"].Scope, Is.EqualTo(JobScope.Pinned));
            Assert.That(jobs["Data"].Pin, Is.EqualTo("snowcrash"));
            Assert.That(jobs["PinOnly"].Scope, Is.EqualTo(JobScope.Pinned));
            Assert.That(jobs["Once"].Scope, Is.EqualTo(JobScope.Mesh));
            Assert.That(jobs["Once"].Pin, Is.Null);
            Assert.That(jobs["Typo"].Scope, Is.EqualTo(JobScope.Machine));
            Assert.That(jobs["Typo"].ScopeProblem, Does.Contain("unknown scope"));
            Assert.That(jobs["NoPin"].Scope, Is.EqualTo(JobScope.Machine));
            Assert.That(jobs["NoPin"].ScopeProblem, Does.Contain("names no 'pin'"));
        });
    }

    [Test]
    public void MachineJobRunsEverywhere()
    {
        var d = ScopeDecision.For(Job(JobScope.Machine), "anywhere");
        Assert.That((d.Run, d.NeedsLease), Is.EqualTo((true, false)));
    }

    [Test]
    public void PinnedJobRunsOnlyOnItsPin()
    {
        Assert.That(ScopeDecision.For(Job(JobScope.Pinned, "snowcrash"), "SNOWCRASH").Run, Is.True);
        var elsewhere = ScopeDecision.For(Job(JobScope.Pinned, "snowcrash"), "laptop");
        Assert.That(elsewhere.Run, Is.False);
        Assert.That(elsewhere.Skipped, Is.EqualTo("A.Job is pinned to snowcrash; skipped on laptop"));
    }

    [Test]
    public void MeshJobNeedsTheLease()
    {
        var d = ScopeDecision.For(Job(JobScope.Mesh), "laptop");
        Assert.That((d.Run, d.NeedsLease), Is.EqualTo((true, true)));
    }

    [Test]
    public void LeaseKeyIsPrefixedUpperCaseAndBounded()
    {
        Assert.That(MeshJobLease.KeyOf("Tickets.Reconcile"), Is.EqualTo("SCHED_JOB:TICKETS.RECONCILE"));
        Assert.Throws<ArgumentException>(() => MeshJobLease.KeyOf(new string('x', 60)));
    }

    [Test]
    public void GateRunsAJobMissingFromTheManifest()
    {
        File.WriteAllText(manifest, """{ "jobs": [] }""");
        using var gate = JobGate.For("Ghost", manifest, new SchedulerVaultSettings(), _ => { },
            () => throw new AssertionException("a machine job never asks for the mesh config"));
        Assert.That(gate.Run, Is.True);
    }

    [Test]
    public void GateSkipsAPinnedJobOffItsPin()
    {
        File.WriteAllText(manifest, """{ "jobs": [ { "name": "Data", "scope": "pinned", "pin": "snowcrash" } ] }""");
        var notes = new List<string>();
        using var gate = JobGate.For("Data", manifest, new SchedulerVaultSettings(), notes.Add, () => ("laptop", null));
        Assert.That((gate.Run, gate.ExitCode), Is.EqualTo((false, 0)));
        Assert.That(notes, Has.One.EqualTo("Data is pinned to snowcrash; skipped on laptop"));
    }

    [Test]
    public void GateRunsAMeshJobWithNoMeshConfig()
    {
        File.WriteAllText(manifest, """{ "jobs": [ { "name": "Once", "scope": "mesh" } ] }""");
        using var gate = JobGate.For("Once", manifest, new SchedulerVaultSettings(), _ => { }, () => ("solo", null));
        Assert.That(gate.Run, Is.True);
    }

    [Test]
    public void GateGivesUpWhenTheMeshDatabaseStaysUnreachable()
    {
        File.WriteAllText(manifest, """{ "jobs": [ { "name": "Once", "scope": "mesh" } ] }""");
        var settings = new SchedulerVaultSettings { MeshClaimRetries = 2, MeshClaimRetryDelaySeconds = 7, MeshConnectTimeoutSeconds = 1 };
        var unreachable = new MeshJobLease(@"Server=tcp:127.0.0.1,1;Database=nowhere;User ID=x;Password=y;TrustServerCertificate=true", "laptop", settings);
        var waits = new List<TimeSpan>();
        using var gate = JobGate.For("Once", manifest, settings, _ => { }, () => ("laptop", unreachable), waits.Add);
        Assert.That((gate.Run, gate.ExitCode), Is.EqualTo((false, JobGate.MeshUnreachable)));
        Assert.That(waits, Is.EqualTo(new[] { TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(7) }));
    }
}
