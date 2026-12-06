using System.Diagnostics;

namespace MindAttic.Scheduler.Core.Tests;

/// <summary>Shared test probe for LocalDB (SqlLocalDB.exe).</summary>
internal static class LocalDb
{
    private static readonly Lazy<string?> Exe = new(FindExe);
    private static readonly Lazy<bool> Started = new(StartInstance);

    // IgnoreInaccessible: a full SQL Server instance installed alongside LocalDB has folders a normal
    // user can't list (MSSQL16.MSSQLSERVER\MSSQL\Backup), and SearchOption.AllDirectories throws on them.
    private static string? FindExe()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft SQL Server");
        return !Directory.Exists(root) ? null :
            Directory.EnumerateFiles(root, "SqlLocalDB.exe",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).FirstOrDefault();
    }

    // The instance stops itself when idle. Left to auto-start on the first test's first connection, a cold start
    // can outlast that connection and fail it ("server was not found"), so start it here, once, before any test connects.
    private static bool StartInstance()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Exe.Value!, "start MSSQLLocalDB")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (p is null) return false;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            return p.WaitForExit(120_000) && p.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool Installed()
    {
        if (Exe.Value is null) return false;
        _ = Started.Value;
        return true;
    }
}
