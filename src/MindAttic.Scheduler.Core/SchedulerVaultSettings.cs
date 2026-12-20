using MindAttic.Vault.Settings;
using MindAttic.Vault.Settings.Manifest;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The Scheduler's tunable numbers in MindAttic Vault (M.SCHD-T150), edited in MindAttic.Vault.Desktop at the Scheduler tab:
/// <c>%LOCALAPPDATA%\MindAttic\Scheduler\settings.json</c>, per machine (Local). Today these are the mesh job lease's numbers
/// (docs/MESH_JOBS.md) and the hour the overnight window opens.
/// </summary>
[SettingsApp(AppId, "MindAttic.Scheduler", Local = true, Icon = "calendar",
    Description = "Runs the workspace's scheduled upkeep jobs on every mesh node: which node runs a mesh job, and for how long it holds it.")]
public sealed class SchedulerVaultSettings
{
    /// <summary>The Vault app id: the folder under <c>%LOCALAPPDATA%\MindAttic\</c>.</summary>
    public const string AppId = "Scheduler";

    [Setting("Mesh job lease (minutes)", Group = "Mesh jobs", Order = 1,
        Help = "How long the node running a mesh job holds its lease before it must renew it. The running node renews every third of this; a node that dies mid-run stops renewing, and the job becomes free once the lease and the grace have passed.")]
    [SettingRange(1, 1440)]
    public int MeshLeaseMinutes { get; set; } = 10;

    [Setting("Mesh job grace (minutes)", Group = "Mesh jobs", Order = 2,
        Help = "Minutes after a lapsed lease (or after the shared database comes back from an outage) before another node may run the job: room for a node that only slept.")]
    [SettingRange(0, 1440)]
    public int MeshGraceMinutes { get; set; } = 5;

    [Setting("Mesh job firing window (minutes)", Group = "Mesh jobs", Order = 3,
        Help = "Once a node has started a mesh job, no other node starts it again for this long, so every node's copy of the same firing runs it once. A job that repeats uses at most half its shortest interval.")]
    [SettingRange(1, 1440)]
    public int MeshFiringWindowMinutes { get; set; } = 10;

    [Setting("Mesh claim retries", Group = "Mesh jobs", Order = 4,
        Help = "How many more times a mesh job asks for its lease when the shared database can't be reached, before it gives up on this firing.")]
    [SettingRange(0, 100)]
    public int MeshClaimRetries { get; set; } = 3;

    [Setting("Mesh claim retry delay (seconds)", Group = "Mesh jobs", Order = 5,
        Help = "Seconds between those retries.")]
    [SettingRange(0, 3600)]
    public int MeshClaimRetryDelaySeconds { get; set; } = 30;

    [Setting("Mesh connect timeout (seconds)", Group = "Mesh jobs", Order = 6,
        Help = "How long one connect to the shared mesh database waits.")]
    [SettingRange(1, 300)]
    public int MeshConnectTimeoutSeconds { get; set; } = 5;

    [Setting("Nightly jobs start at (hour)", Group = "Overnight jobs", Order = 1,
        Help = "The hour (0-23, local time) the overnight window opens: Scheduler.Arrange places the \"daily\": \"auto\" jobs from here until 08:00 (M.SCHD-T324).")]
    [SettingRange(0, 23)]
    public int OvernightStartHour { get; set; } = 2;

    /// <summary>This machine's settings, seeding the Vault file with the defaults the first time; the defaults when it can't be read.</summary>
    public static SchedulerVaultSettings Load()
    {
        try { return JsonSettingsStore<SchedulerVaultSettings>.ForSettingsApp().LoadOrSeed(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return new SchedulerVaultSettings();
        }
    }
}
