using System.Text.Json;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The fields of one jobs.json job the arranger needs (M.SCHD-T42). install.ps1 stays the
/// manifest's validator; this reader only takes what it needs and skips what it can't read.
/// </summary>
public sealed record ManifestJob(
    string Name,
    IReadOnlyList<ScheduleEntry> Schedule,
    TimeSpan? Estimate,
    bool KeepRunning,
    bool Enabled,
    JobScope Scope = JobScope.Machine,
    string? Pin = null,
    string? ScopeProblem = null,
    IReadOnlyList<string>? OnlyWhileRunning = null)
{
    /// <summary>The value of <c>daily</c> that means "the arranger picks the time".</summary>
    public const string Auto = "auto";

    /// <summary>True for a <c>{"daily": "auto"}</c> entry.</summary>
    public static bool IsAutoEntry(ScheduleEntry e) =>
        string.Equals(e.Daily, Auto, StringComparison.OrdinalIgnoreCase);

    /// <summary>An arranged overnight job: it has a <c>"daily": "auto"</c> entry.</summary>
    public bool IsAuto => Schedule.Any(IsAutoEntry);

    /// <summary>Reads every job in <paramref name="path"/>.</summary>
    public static IReadOnlyList<ManifestJob> Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("jobs", out var jobs) || jobs.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException($"Manifest {path} has no 'jobs' list.");
        var list = new List<ManifestJob>();
        foreach (var j in jobs.EnumerateArray())
        {
            if (j.ValueKind != JsonValueKind.Object) continue;
            var name = Str(j, "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            var schedule = new List<ScheduleEntry>();
            if (j.TryGetProperty("schedule", out var s))
            {
                if (s.ValueKind == JsonValueKind.Array)
                    foreach (var e in s.EnumerateArray()) { if (e.ValueKind == JsonValueKind.Object) schedule.Add(Entry(e)); }
                else if (s.ValueKind == JsonValueKind.Object) schedule.Add(Entry(s));
            }
            TimeSpan? estimate = TimeSpan.TryParse(Str(j, "estimate"), out var est) && est > TimeSpan.Zero ? est : null;
            var (scope, pin, problem) = ScopeOf(name, Str(j, "scope"), Str(j, "pin"));
            list.Add(new ManifestJob(name, schedule, estimate,
                KeepRunning: Bool(j, "keepRunning") == true,
                Enabled: Bool(j, "enabled") != false,
                Scope: scope, Pin: pin, ScopeProblem: problem,
                OnlyWhileRunning: ProcessNames(j)));
        }
        return list;
    }

    /// <summary>The job's <c>scope</c> and <c>pin</c> (M.SCHD-T150): a pin alone means pinned; a scope this reader doesn't know,
    /// or a pinned job with no pin, runs as a machine job with a problem to warn about, so a typo never stops a job.</summary>
    internal static (JobScope Scope, string? Pin, string? Problem) ScopeOf(string name, string? scopeText, string? pinText)
    {
        var pin = string.IsNullOrWhiteSpace(pinText) ? null : pinText.Trim();
        if (ScopeDecision.ParseScope(scopeText) is not { } scope)
            return (JobScope.Machine, null, $"{name} has an unknown scope '{scopeText}'; it runs on every machine");
        if (string.IsNullOrWhiteSpace(scopeText) && pin is not null) scope = JobScope.Pinned;
        if (scope == JobScope.Pinned && pin is null)
            return (JobScope.Machine, null, $"{name} is pinned but names no 'pin' machine; it runs on every machine");
        return (scope, scope == JobScope.Pinned ? pin : null, null);
    }

    /// <summary>The job's <c>onlyWhileRunning</c> (M.SCHD-T324): process names, ".exe" dropped; null when it has none.</summary>
    private static IReadOnlyList<string>? ProcessNames(JsonElement j)
    {
        if (!j.TryGetProperty("onlyWhileRunning", out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var names = v.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(x.GetString()))
            .Select(x => x.GetString()!.Trim())
            .Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n)
            .ToArray();
        return names.Length == 0 ? null : names;
    }

    private static ScheduleEntry Entry(JsonElement e)
    {
        string[]? days = null;
        if (e.TryGetProperty("daysOfWeek", out var d) && d.ValueKind == JsonValueKind.Array)
            days = d.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray();
        return new ScheduleEntry
        {
            Every = Str(e, "every"),
            Daily = Str(e, "daily"),
            DaysOfWeek = days,
            AtLogon = Bool(e, "atLogon"),
        };
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? Bool(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}
