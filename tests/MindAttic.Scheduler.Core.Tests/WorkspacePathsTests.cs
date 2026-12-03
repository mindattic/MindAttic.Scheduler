using MindAttic.Scheduler.Core;
using NUnit.Framework;

namespace MindAttic.Scheduler.Core.Tests;

[NonParallelizable]
public class WorkspacePathsTests
{
    private string? savedWorkspace;
    private string? savedTemp;
    private string? savedRelease;

    [SetUp]
    public void Save()
    {
        savedWorkspace = Environment.GetEnvironmentVariable(WorkspacePaths.WorkspaceEnvVar);
        savedTemp = Environment.GetEnvironmentVariable(WorkspacePaths.TempEnvVar);
        savedRelease = Environment.GetEnvironmentVariable(WorkspacePaths.ReleaseEnvVar);
    }

    [TearDown]
    public void Restore()
    {
        Environment.SetEnvironmentVariable(WorkspacePaths.WorkspaceEnvVar, savedWorkspace);
        Environment.SetEnvironmentVariable(WorkspacePaths.TempEnvVar, savedTemp);
        Environment.SetEnvironmentVariable(WorkspacePaths.ReleaseEnvVar, savedRelease);
    }

    [TestCase(@"R:\", @"R:\Apps\")]
    [TestCase(@"T:\Scratch\", @"T:\Scratch\Apps\")]
    public void DefaultRelease_IsAppsUnderTemp(string temp, string expected) =>
        Assert.That(WorkspacePaths.DefaultRelease(temp), Is.EqualTo(expected));

    [Test]
    public void ReleaseEnvironmentVariable_WinsAndDrivesReleaseApp()
    {
        Environment.SetEnvironmentVariable(WorkspacePaths.ReleaseEnvVar, @" F:\Builds ");

        Assert.That(WorkspacePaths.Release, Is.EqualTo(@"F:\Builds\"));
        Assert.That(WorkspacePaths.ReleaseApp("MindAttic.Scheduler"), Is.EqualTo(@"F:\Builds\MindAttic.Scheduler\"));
        Assert.Throws<ArgumentException>(() => WorkspacePaths.ReleaseApp(" "));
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
        Environment.SetEnvironmentVariable(WorkspacePaths.ReleaseEnvVar, @"T:\Apps");
        var savedRepo = Environment.GetEnvironmentVariable(SchedulerPaths.RepoEnvVar);
        Environment.SetEnvironmentVariable(SchedulerPaths.RepoEnvVar, null);
        try
        {
            Assert.That(WorkspacePaths.Workspace, Is.EqualTo(@"C:\Work\"));
            Assert.That(WorkspacePaths.Temp, Is.EqualTo(@"T:\"));
            Assert.That(WorkspacePaths.Apps, Is.EqualTo(@"T:\MindAttic\Apps\"));
            Assert.That(SchedulerPaths.Repo, Is.EqualTo(@"C:\Work\MindAttic.Scheduler"));
            Assert.That(SchedulerPaths.DefaultCliPath, Is.EqualTo(@"T:\Apps\MindAttic.Scheduler\mindattic-scheduler.exe"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(SchedulerPaths.RepoEnvVar, savedRepo);
        }
    }
}
