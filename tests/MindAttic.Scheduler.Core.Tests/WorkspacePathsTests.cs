using MindAttic.Scheduler.Core;
using NUnit.Framework;

namespace MindAttic.Scheduler.Core.Tests;

[NonParallelizable]
public class WorkspacePathsTests
{
    private string? savedWorkspace;
    private string? savedTemp;

    [SetUp]
    public void Save()
    {
        savedWorkspace = Environment.GetEnvironmentVariable(WorkspacePaths.WorkspaceEnvVar);
        savedTemp = Environment.GetEnvironmentVariable(WorkspacePaths.TempEnvVar);
    }

    [TearDown]
    public void Restore()
    {
        Environment.SetEnvironmentVariable(WorkspacePaths.WorkspaceEnvVar, savedWorkspace);
        Environment.SetEnvironmentVariable(WorkspacePaths.TempEnvVar, savedTemp);
    }

    [TestCase(@"C:\Projects\MindAttic", @"C:\Projects\MindAttic\")]
    [TestCase(@" C:\Projects\MindAttic\\ ", @"C:\Projects\MindAttic\")]
    [TestCase("E:", @"E:\")]
    [TestCase(@"E:\", @"E:\")]
    public void Normalize_EndsInExactlyOneBackslash(string input, string expected) =>
        Assert.That(WorkspacePaths.Normalize(input), Is.EqualTo(expected));

    [Test]
    public void EnvironmentVariables_WinAndDriveTheDerivedPaths()
    {
        Environment.SetEnvironmentVariable(WorkspacePaths.WorkspaceEnvVar, @"C:\Work");
        Environment.SetEnvironmentVariable(WorkspacePaths.TempEnvVar, @"T:\");
        var savedRepo = Environment.GetEnvironmentVariable(SchedulerPaths.RepoEnvVar);
        Environment.SetEnvironmentVariable(SchedulerPaths.RepoEnvVar, null);
        try
        {
            Assert.That(WorkspacePaths.Workspace, Is.EqualTo(@"C:\Work\"));
            Assert.That(WorkspacePaths.Temp, Is.EqualTo(@"T:\"));
            Assert.That(WorkspacePaths.Apps, Is.EqualTo(@"T:\MindAttic\Apps\"));
            Assert.That(SchedulerPaths.Repo, Is.EqualTo(@"C:\Work\MindAttic.Scheduler"));
            Assert.That(SchedulerPaths.DefaultCliPath, Is.EqualTo(@"T:\MindAttic\Apps\MindAttic.Scheduler\Release\mindattic-scheduler.exe"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(SchedulerPaths.RepoEnvVar, savedRepo);
        }
    }
}
