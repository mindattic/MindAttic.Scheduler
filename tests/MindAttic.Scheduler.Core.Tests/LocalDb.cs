using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace MindAttic.Scheduler.Core.Tests;

/// <summary>Shared test probe for LocalDB (SqlLocalDB.exe, instance MSSQLLocalDB).</summary>
internal static class LocalDb
{
    private static readonly Lazy<string?> Exe = new(FindExe);
    private static readonly Lazy<bool> Usable = new(Probe);

    /// <summary>Why the instance isn't usable, for the [SetUp]'s Assert.Ignore message.</summary>
    public static string Reason { get; private set; } = "";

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
    // SqlLocalDB.exe exits 0 even when the start fails ("SQL Server process failed to start"), so its exit code
    // proves nothing: whether a connection to master then opens decides (M.SCHD-T224).
    private static void StartInstance()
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
            if (p is null) return;
            _ = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(120_000)) p.Kill();
        }
        catch (Exception)
        {
            // The connection probe decides.
        }
    }

    private static bool Probe()
    {
        if (Exe.Value is null)
        {
            Reason = "LocalDB (SqlLocalDB.exe) is not installed on this machine.";
            return false;
        }
        StartInstance();
        try
        {
            using var c = new SqlConnection(
                @"Server=(localdb)\MSSQLLocalDB;Database=master;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=10;Pooling=false");
            c.Open();
            return true;
        }
        catch (Exception ex)
        {
            Reason = "LocalDB (MSSQLLocalDB) is installed but won't start or accept a connection on this machine: " + ex.Message;
            return false;
        }
    }

    /// <summary>
    /// True when MSSQLLocalDB was started and a connection to it opened, checked once per process; false when
    /// LocalDB isn't installed or the instance can't be started or reached, so the tests are ignored, not failed.
    /// </summary>
    public static bool Available() => Usable.Value;
}
