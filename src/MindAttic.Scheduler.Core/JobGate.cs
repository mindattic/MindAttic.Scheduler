using Microsoft.Data.SqlClient;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The scope check <c>run</c> makes before a job's command starts (M.SCHD-T150, docs/MESH_JOBS.md): a machine job runs; a pinned
/// job runs only on its pin; a mesh job runs only once its lease is granted, renewed every third of the lease while the command
/// runs and marked finished when this gate is disposed. A skip says why and exits with <see cref="ExitCode"/>: 0 when the job
/// is someone else's to run, <see cref="MeshUnreachable"/> when the shared database couldn't be asked, so Task Scheduler shows
/// a firing no node may have run. A job with <c>onlyWhileRunning</c> (M.SCHD-T324) is skipped, and the skip recorded, while none
/// of its processes runs.
/// </summary>
public sealed class JobGate : IDisposable
{
    /// <summary>The exit code of a mesh job skipped because the shared database stayed unreachable (EX_TEMPFAIL).</summary>
    public const int MeshUnreachable = 75;

    private readonly string job;
    private readonly MeshJobLease? lease;
    private readonly long generation;
    private readonly Action<string> note;
    private readonly Timer? renewer;
    private int disposed;

    private JobGate(string job, bool run, string? skipped, int exitCode, Action<string> note, MeshJobLease? lease = null, long generation = 0,
        bool recordSkip = false)
    {
        this.job = job;
        Run = run;
        RecordSkip = recordSkip;
        Skipped = skipped;
        ExitCode = exitCode;
        this.note = note;
        this.lease = lease;
        this.generation = generation;
        if (lease is not null) renewer = new Timer(_ => Renew(), null, lease.RenewEvery, lease.RenewEvery);
    }

    /// <summary>Whether the command runs here.</summary>
    public bool Run { get; }

    /// <summary>Why it doesn't, when it doesn't.</summary>
    public string? Skipped { get; }

    /// <summary><c>run</c>'s exit code when it doesn't.</summary>
    public int ExitCode { get; }

    /// <summary>Whether a skip belongs in the run log: this machine's own firing, skipped because the processes it needs aren't running.</summary>
    public bool RecordSkip { get; }

    /// <summary>Checks <paramref name="job"/> against its jobs.json entry in <paramref name="manifestPath"/> on this machine.
    /// A job missing from the manifest (or a manifest that can't be read) runs as a machine job, so the gate never stops a job it
    /// can't place. <paramref name="note"/> hears every skip and every warning; <paramref name="node"/> and
    /// <paramref name="sleep"/> replace this machine's mesh config and the retry wait, <paramref name="isRunning"/> the process
    /// check (tests).</summary>
    public static JobGate For(string job, string manifestPath, SchedulerVaultSettings settings, Action<string> note,
        Func<(string Machine, MeshJobLease? Lease)>? node = null, Action<TimeSpan>? sleep = null, Func<string, bool>? isRunning = null)
    {
        ManifestJob? entry = null;
        try { entry = ManifestJob.Load(manifestPath).FirstOrDefault(j => string.Equals(j.Name, job, StringComparison.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            note($"{job}: jobs.json can't be read ({ex.GetType().Name}); it runs as a machine job");
        }
        if (entry is null || entry.Scope == JobScope.Machine)
        {
            if (entry?.ScopeProblem is { } problem) note(problem);
            return Idle(entry, note, isRunning) ?? new(job, true, null, 0, note);
        }

        var (machine, lease) = (node ?? (() => MeshJobLease.ForThisMachine(settings)))();
        var decision = ScopeDecision.For(entry, machine);
        if (!decision.Run)
        {
            note(decision.Skipped!);
            return new(job, false, decision.Skipped, 0, note);
        }
        if (Idle(entry, note, isRunning) is { } idle) return idle;
        if (!decision.NeedsLease) return new(job, true, null, 0, note);
        if (lease is null) return new(job, true, null, 0, note);
        try { MeshJobLease.KeyOf(job); }
        catch (ArgumentException)
        {
            note($"{job}'s name is too long for a mesh lease key (64 characters with '{MeshJobLease.KeyPrefix}'); it runs as a machine job");
            return new(job, true, null, 0, note);
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var claim = lease.Take(job, MeshJobLease.FiringWindow(entry.Schedule, settings));
                if (claim.Granted) return new(job, true, null, 0, note, lease, claim.Generation);
                var why = claim.Skip(job, lease.Machine);
                note(why);
                return new(job, false, why, 0, note);
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException)
            {
                var first = ex.Message.Split('\n')[0].Trim();
                if (attempt >= Math.Max(0, settings.MeshClaimRetries))
                {
                    var why = $"{job}: the shared mesh database is unreachable ({first}); not run on {machine} this firing";
                    note(why);
                    return new(job, false, why, MeshUnreachable, note);
                }
                note($"{job}: the shared mesh database is unreachable ({first}); asking again in {settings.MeshClaimRetryDelaySeconds}s");
                (sleep ?? Thread.Sleep)(TimeSpan.FromSeconds(Math.Max(0, settings.MeshClaimRetryDelaySeconds)));
            }
        }
    }

    /// <summary>A recorded skip when <paramref name="entry"/> names processes in <c>onlyWhileRunning</c> and none of them runs in any
    /// session; null when it may run.</summary>
    private static JobGate? Idle(ManifestJob? entry, Action<string> note, Func<string, bool>? isRunning)
    {
        if (entry?.OnlyWhileRunning is not { Count: > 0 } names) return null;
        if (names.Any(isRunning ?? IsRunning)) return null;
        var why = $"{string.Join(" or ", names)} not running";
        note($"{entry.Name}: {why}; skipped");
        return new(entry.Name, false, why, 0, note, recordSkip: true);
    }

    /// <summary>Whether a process named <paramref name="name"/> (no ".exe") runs in any session.</summary>
    internal static bool IsRunning(string name)
    {
        var found = System.Diagnostics.Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    private void Renew()
    {
        if (lease is null || Volatile.Read(ref disposed) != 0) return;
        try
        {
            if (!lease.Renew(job, generation))
                note($"{job}: lost its mesh lease on {lease.Machine} (granted elsewhere after it lapsed); this run carries on but another node may run the job too");
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            note($"{job}: couldn't renew its mesh lease ({ex.Message.Split('\n')[0].Trim()})");
        }
    }

    /// <summary>Stops renewing and marks a mesh job's run finished.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        renewer?.Dispose();
        if (lease is null) return;
        try { lease.Finish(job, generation); }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            note($"{job}: couldn't mark its mesh run finished ({ex.Message.Split('\n')[0].Trim()}); its lease lapses instead");
        }
    }
}
