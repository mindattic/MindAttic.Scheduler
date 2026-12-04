using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace MindAttic.Scheduler.Core;

/// <summary>
/// This machine's mesh SQL login, its password sealed (M.SCHD-T154, as MindAttic.Tickets' Data/MeshSqlLogin.cs and the
/// Orchestrator's Mesh/MeshSqlLogin.cs): <c>%APPDATA%\MindAttic\Mesh\sql-login.json</c> holds
/// <c>{"Login": "mesh_&lt;machine&gt;", "Protected": "&lt;hex&gt;"}</c>, the password's UTF-8 bytes sealed with Windows DPAPI for
/// this user (no entropy), as setup-node.ps1 writes it. database.json keeps its connection string without a password, and
/// <see cref="Fill"/> puts it back in memory when the string's User ID is that login. A string that still holds its password is
/// used as written.
/// </summary>
public static class MeshSqlLogin
{
    /// <summary>The sealed login's file name, beside the mesh's database.json.</summary>
    public const string FileName = "sql-login.json";

    /// <summary>The sealed login, beside the mesh's database.json.</summary>
    public static string FilePath => Path.Combine(Path.GetDirectoryName(MeshJobLease.ConfigPath)!, FileName);

    /// <summary>Unseals the password; tests pass a fake. Default: DPAPI, this Windows user, no entropy.</summary>
    public static (string Login, string Password)? Read(string? file = null, Func<byte[], byte[]?>? unprotect = null)
    {
        try
        {
            file ??= FilePath;
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("Login", out var l) || l.ValueKind != JsonValueKind.String || l.GetString() is not { Length: > 0 } login
                || !doc.RootElement.TryGetProperty("Protected", out var p) || p.ValueKind != JsonValueKind.String || p.GetString() is not { Length: > 0 } hex) return null;
            return (unprotect ?? Unprotect)(Convert.FromHexString(hex)) is { } plain ? (login, Encoding.UTF8.GetString(plain)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or FormatException or DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    /// <summary><paramref name="connection"/> with the sealed password added when it names a User ID but no Password and the
    /// sealed login is that user (case-insensitive); otherwise exactly as given.</summary>
    public static string? Fill(string? connection, string? file = null, Func<byte[], byte[]?>? unprotect = null)
    {
        if (string.IsNullOrWhiteSpace(connection)) return connection;
        SqlConnectionStringBuilder b;
        try { b = new SqlConnectionStringBuilder(connection); }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException) { return connection; }
        if (b.UserID.Length == 0 || b.Password.Length > 0) return connection;
        if (Read(file, unprotect) is not { } sealedLogin || !string.Equals(sealedLogin.Login, b.UserID, StringComparison.OrdinalIgnoreCase)) return connection;
        b.Password = sealedLogin.Password;
        return b.ConnectionString;
    }

    /// <summary>DPAPI's unseal for this Windows user with no entropy; null when it fails or this isn't Windows.</summary>
    internal static byte[]? Unprotect(byte[] data)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var hData = GCHandle.Alloc(data, GCHandleType.Pinned);
        var output = default(Blob);
        try
        {
            var input = new Blob { Size = data.Length, Data = hData.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)) return null;
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            hData.Free();
        }
    }

    private const int UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
