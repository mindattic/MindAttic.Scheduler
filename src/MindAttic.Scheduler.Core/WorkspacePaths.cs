using System.Text.Json;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The machine's workspace root, Temp folder and Release folder, chosen at setup (M.ORCH-T2620, MAT-T550). First
/// match wins: the user environment variable (<see cref="WorkspaceEnvVar"/>, <see cref="TempEnvVar"/>,
/// <see cref="ReleaseEnvVar"/>), then <c>%LOCALAPPDATA%\MindAttic\Setup\setup.json</c>
/// (<c>{ Workspace, TempFolder, ReleaseFolder }</c>), then today's defaults. All come back ending in a backslash. Mirrors mindattic-agent-standard\shared\paths.ps1.
/// </summary>
public static class WorkspacePaths
{
    public const string WorkspaceEnvVar = "MINDATTIC_WORKSPACE";
    public const string TempEnvVar = "MINDATTIC_TEMP";
    public const string ReleaseEnvVar = "MINDATTIC_RELEASE";

    public const string DefaultWorkspace = @"D:\Projects\MindAttic\";
    public const string DefaultTemp = @"R:\";

    /// <summary>The workspace root, e.g. <c>D:\Projects\MindAttic\</c>.</summary>
    public static string Workspace => Resolve(WorkspaceEnvVar, "Workspace", DefaultWorkspace);

    /// <summary>The Temp folder, e.g. <c>R:\</c>.</summary>
    public static string Temp => Resolve(TempEnvVar, "TempFolder", DefaultTemp);

    /// <summary>
    /// Where deployed apps lived before MAT-T550: <c>&lt;Temp&gt;\MindAttic\Apps\&lt;repo&gt;\{Debug,Release}</c>.
    /// Superseded by <see cref="Release"/>; kept until the apps are migrated.
    /// </summary>
    public static string Apps => Path.Combine(Temp, "MindAttic", "Apps") + @"\";

    /// <summary>
    /// The Release folder: every app's one deployed Release build, flat, as <c>&lt;Release&gt;&lt;repo&gt;\</c>
    /// (MAT-T550), e.g. <c>R:\Apps\</c>. <see cref="ReleaseEnvVar"/>, then setup.json <c>ReleaseFolder</c>, then
    /// <see cref="DefaultRelease"/>.
    /// </summary>
    public static string Release => Resolve(ReleaseEnvVar, "ReleaseFolder", DefaultRelease(Temp));

    /// <summary>One app's deployed folder, <c>&lt;Release&gt;&lt;repo&gt;\</c>, e.g. <c>R:\Apps\MindAttic.Scheduler\</c>.</summary>
    public static string ReleaseApp(string repo)
    {
        if (string.IsNullOrWhiteSpace(repo))
            throw new ArgumentException("Repo name is required.", nameof(repo));
        return Path.Combine(Release, repo) + @"\";
    }

    /// <summary>The Release folder when neither the environment nor setup.json names one: <c>&lt;Temp&gt;Apps\</c>.</summary>
    public static string DefaultRelease(string temp) => Normalize(Path.Combine(temp, "Apps"));

    /// <summary><c>%LOCALAPPDATA%\MindAttic\Setup\setup.json</c>.</summary>
    public static string SetupFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MindAttic", "Setup", "setup.json");

    private static string Resolve(string envVar, string setupKey, string fallback)
    {
        if (Environment.GetEnvironmentVariable(envVar) is { } env && !string.IsNullOrWhiteSpace(env)) return Normalize(env);
        if (ReadSetupValue(setupKey) is { } setup) return Normalize(setup);
        return fallback;
    }

    private static string? ReadSetupValue(string key)
    {
        try
        {
            if (!File.Exists(SetupFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(SetupFile));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(key, out var v)
                && v.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(v.GetString())
                ? v.GetString()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Trims the path and gives it exactly one trailing backslash.</summary>
    public static string Normalize(string path) => path.Trim().TrimEnd('\\', '/') + @"\";
}
