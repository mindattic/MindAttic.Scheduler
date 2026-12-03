using System.Text.Json;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// The machine's workspace root and Temp folder, chosen at setup (M.ORCH-T2620). First match wins:
/// the user environment variable (<see cref="WorkspaceEnvVar"/>, <see cref="TempEnvVar"/>), then
/// <c>%LOCALAPPDATA%\MindAttic\Setup\setup.json</c> (<c>{ Workspace, TempFolder }</c>), then today's
/// defaults. Both come back ending in a backslash. Mirrors mindattic-agent-standard\shared\paths.ps1.
/// </summary>
public static class WorkspacePaths
{
    public const string WorkspaceEnvVar = "MINDATTIC_WORKSPACE";
    public const string TempEnvVar = "MINDATTIC_TEMP";

    public const string DefaultWorkspace = @"D:\Projects\MindAttic\";
    public const string DefaultTemp = @"R:\";

    /// <summary>The workspace root, e.g. <c>D:\Projects\MindAttic\</c>.</summary>
    public static string Workspace => Resolve(WorkspaceEnvVar, "Workspace", DefaultWorkspace);

    /// <summary>The Temp folder, e.g. <c>R:\</c>.</summary>
    public static string Temp => Resolve(TempEnvVar, "TempFolder", DefaultTemp);

    /// <summary>Where deployed apps live: <c>&lt;Temp&gt;\MindAttic\Apps\</c>.</summary>
    public static string Apps => Path.Combine(Temp, "MindAttic", "Apps") + @"\";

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
