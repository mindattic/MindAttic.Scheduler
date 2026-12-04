using System.Text;
using MindAttic.Scheduler.Core;
using Microsoft.Data.SqlClient;
using NUnit.Framework;

namespace MindAttic.Scheduler.Core.Tests;

/// <summary>The sealed mesh SQL login and its fill into a password-free connection string (M.SCHD-T154), with a fake unseal
/// that reverses the bytes instead of DPAPI.</summary>
public sealed class MeshSqlLoginTests
{
    private const string Secret = "s3cret-pw";
    private const string Bare = "Server=mesh.example,1433;Database=MindAttic.Mesh;User ID=mesh_node1;Encrypt=true";
    private string dir = "";
    private string? savedEnv;

    private static byte[] Seal(string text) => Encoding.UTF8.GetBytes(text).Reverse().ToArray();
    private static byte[]? FakeUnprotect(byte[] data) => data.Reverse().ToArray();
    private string LoginFile => Path.Combine(dir, MeshSqlLogin.FileName);
    private string ConfigFile => Path.Combine(dir, "database.json");

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), $"scheduler-sqllogin-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        savedEnv = Environment.GetEnvironmentVariable(MeshJobLease.EnvVar);
        Environment.SetEnvironmentVariable(MeshJobLease.EnvVar, null);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(MeshJobLease.EnvVar, savedEnv);
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    private void WriteLogin(string login, string password) =>
        File.WriteAllText(LoginFile, $$"""{"Login": "{{login}}", "Protected": "{{Convert.ToHexString(Seal(password)).ToLowerInvariant()}}"}""");

    private static string? PasswordOf(string? connection) => connection is null ? null : new SqlConnectionStringBuilder(connection).Password;

    [Test]
    public void Read_UnsealsTheLoginAndPassword()
    {
        WriteLogin("mesh_node1", Secret);
        var read = MeshSqlLogin.Read(LoginFile, FakeUnprotect);
        Assert.That(read, Is.Not.Null);
        Assert.That(read!.Value.Login, Is.EqualTo("mesh_node1"));
        Assert.That(read.Value.Password == Secret, Is.True);
    }

    [Test]
    public void Read_NoFileOrBadFile_IsNull()
    {
        Assert.That(MeshSqlLogin.Read(LoginFile, FakeUnprotect), Is.Null);
        File.WriteAllText(LoginFile, "{ not json");
        Assert.That(MeshSqlLogin.Read(LoginFile, FakeUnprotect), Is.Null);
        File.WriteAllText(LoginFile, """{"Login": "mesh_node1", "Protected": "zz"}""");
        Assert.That(MeshSqlLogin.Read(LoginFile, FakeUnprotect), Is.Null);
        WriteLogin("mesh_node1", Secret);
        Assert.That(MeshSqlLogin.Read(LoginFile, _ => null), Is.Null);
    }

    [Test]
    public void Fill_AddsThePasswordWhenTheLoginMatchesCaseInsensitively()
    {
        WriteLogin("MESH_Node1", Secret);
        var filled = MeshSqlLogin.Fill(Bare, LoginFile, FakeUnprotect);
        Assert.That(PasswordOf(filled) == Secret, Is.True);
        Assert.That(new SqlConnectionStringBuilder(filled).UserID, Is.EqualTo("mesh_node1"));
    }

    [Test]
    public void Fill_LeavesTheStringAloneWhenItCannotOrNeedNot()
    {
        WriteLogin("mesh_node1", Secret);
        var withPassword = Bare + ";Password=other";
        Assert.That(MeshSqlLogin.Fill(withPassword, LoginFile, FakeUnprotect), Is.EqualTo(withPassword));
        var integrated = "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true";
        Assert.That(MeshSqlLogin.Fill(integrated, LoginFile, FakeUnprotect), Is.EqualTo(integrated));
        var otherUser = Bare.Replace("mesh_node1", "mesh_node2");
        Assert.That(MeshSqlLogin.Fill(otherUser, LoginFile, FakeUnprotect), Is.EqualTo(otherUser));
        Assert.That(MeshSqlLogin.Fill(Bare, LoginFile, _ => null), Is.EqualTo(Bare));
        Assert.That(MeshSqlLogin.Fill(Bare, Path.Combine(dir, "missing.json"), FakeUnprotect), Is.EqualTo(Bare));
        Assert.That(MeshSqlLogin.Fill("not=a;valid connection", LoginFile, FakeUnprotect), Is.EqualTo("not=a;valid connection"));
        Assert.That(MeshSqlLogin.Fill(null, LoginFile, FakeUnprotect), Is.Null);
    }

    [Test]
    public void ForThisMachine_FillsThePasswordFromTheSealedLoginBesideTheConfig()
    {
        File.WriteAllText(ConfigFile, $$"""{"SqlServer": "{{Bare}}", "Machine": "node1"}""");
        WriteLogin("mesh_node1", Secret);
        var (machine, lease) = MeshJobLease.ForThisMachine(new SchedulerVaultSettings(), ConfigFile, FakeUnprotect);
        Assert.That(machine, Is.EqualTo("node1"));
        Assert.That(lease, Is.Not.Null);
        Assert.That(PasswordOf(lease!.Connection) == Secret, Is.True);
    }

    [Test]
    public void ForThisMachine_WithoutASealedLogin_UsesTheStringAsWritten()
    {
        File.WriteAllText(ConfigFile, $$"""{"SqlServer": "{{Bare}}", "Machine": "node1"}""");
        var (_, lease) = MeshJobLease.ForThisMachine(new SchedulerVaultSettings(), ConfigFile, FakeUnprotect);
        Assert.That(lease, Is.Not.Null);
        Assert.That(lease!.Connection, Is.EqualTo(Bare));
    }
}
