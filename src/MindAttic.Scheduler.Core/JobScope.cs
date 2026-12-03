namespace MindAttic.Scheduler.Core;

/// <summary>
/// Where a job runs in the mesh (M.SCHD-T150, docs/MESH_JOBS.md): every node runs the Scheduler from the same jobs.json, and a
/// job's <c>scope</c> says which of them does the work at each firing.
/// </summary>
public enum JobScope
{
    /// <summary>Every node runs its own copy (the default): local upkeep such as the daemon, the taskbar fix, local backups.</summary>
    Machine,

    /// <summary>Only the machine named by <c>pin</c>: the job's data lives there. Every other node is registered but skips.</summary>
    Pinned,

    /// <summary>Exactly one node per firing: the one that wins the job's fenced lease in the shared mesh database.</summary>
    Mesh,
}

/// <summary>What <c>run</c> does with a job here, before any mesh lease is asked for.</summary>
public sealed record ScopeDecision(bool Run, bool NeedsLease, string? Skipped)
{
    /// <summary>The <c>scope</c> value of <paramref name="text"/>; null for anything else. A missing scope is <see cref="JobScope.Machine"/>.</summary>
    public static JobScope? ParseScope(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        null or "" or "machine" => JobScope.Machine,
        "pinned" or "pin" => JobScope.Pinned,
        "mesh" => JobScope.Mesh,
        _ => null,
    };

    /// <summary>The decision for <paramref name="job"/> on <paramref name="machine"/> (this node's mesh name). A pinned job runs
    /// only where its pin names; a mesh job runs where its lease is granted; a machine job always runs.</summary>
    public static ScopeDecision For(ManifestJob job, string machine) => job.Scope switch
    {
        JobScope.Pinned when string.IsNullOrWhiteSpace(job.Pin) => new(true, false, null),
        JobScope.Pinned when !string.Equals(job.Pin!.Trim(), machine, StringComparison.OrdinalIgnoreCase) =>
            new(false, false, $"{job.Name} is pinned to {job.Pin!.Trim()}; skipped on {machine}"),
        JobScope.Mesh => new(true, true, null),
        _ => new(true, false, null),
    };
}
