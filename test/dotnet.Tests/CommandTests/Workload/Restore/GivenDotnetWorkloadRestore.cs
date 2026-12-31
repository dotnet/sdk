// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.Cli.Workload.Restore.Tests;

[TestClass]
public class GivenDotnetWorkloadRestore : SdkTest
{
    public GivenDotnetWorkloadRestore()
    {
    }

    public static string DcProjAssetName = "SolutionWithAppAndDcProj";
    public static string TransitiveReferenceNoWorkloadsAssetName = "ProjectWithEsProjReference";
    public static string SlnfAssetName = "TestAppWithSlnfFiles";

    [TestMethod]
    public void ProjectsThatDoNotSupportWorkloadsAreNotInspected()
    {
        var projectPath =
            TestAssetsManager
                .CopyTestAsset(DcProjAssetName)
                .WithSource()
                .Path;

        new DotnetWorkloadCommand(Log, "restore")
        .WithWorkingDirectory(projectPath)
        .Execute()
        .Should()
        // if we did try to restore the dcproj in this TestAsset we would fail, so passing means we didn't!
        .Pass();
    }

    [TestMethod]
    public void ProjectsThatDoNotSupportWorkloadsAndAreTransitivelyReferencedDoNotBreakTheBuild()
    {
        var projectPath =
            TestAssetsManager
                .CopyTestAsset(TransitiveReferenceNoWorkloadsAssetName)
                .WithSource()
                .Path;

        new DotnetWorkloadCommand(Log, "restore")
        .WithWorkingDirectory(projectPath)
        .Execute()
        .Should()
        // if we did try to restore the esproj in this TestAsset we would fail, so passing means we didn't!
        .Pass();
    }

    [TestMethod]
    public void VersionOptionShouldNotConflictWithSkipManifestUpdate()
    {
        if (IsRunningInContainer())
        {
            // Skipping test in a Helix container environment due to read-only DOTNET_ROOT, which causes workload restore to fail when writing workload metadata.
            return;
        }

        var projectPath =
            TestAssetsManager
                .CopyTestAsset(TransitiveReferenceNoWorkloadsAssetName)
                .WithSource()
                .Path;

        var result = new DotnetWorkloadCommand(Log, "restore", "--version", "9.0.100")
        .WithWorkingDirectory(projectPath)
        .Execute();

        // Should not fail with "Cannot use the --skip-manifest-update and --sdk-version options together"
        // The command may fail for other reasons (e.g., version not found), but it should not fail with the skip-manifest-update error
        result.StdErr.Should().NotContain("Cannot use the");
        result.StdErr.Should().NotContain("--skip-manifest-update");
    }

    [TestMethod]
    public void WorkloadRestoreSupportsSolutionFilterInput()
    {
        var projectPath =
            TestAssetsManager
                .CopyTestAsset(SlnfAssetName)
                .WithSource()
                .Path;

        new DotnetWorkloadCommand(Log, "restore", "App.slnf")
            .WithWorkingDirectory(projectPath)
            .Execute()
            .Should()
            .Pass();
    }

    [TestMethod]
    public void WorkloadRestoreDoesNothingForWorkloadFreeAndroidProject()
    {
        TestProject testProject = new()
        {
            Name = "AndroidApp",
            TargetFrameworks = $"{ToolsetInfo.CurrentTargetFramework}-android",
            IsExe = true,
        };

        TestAsset testAsset = TestAssetsManager.CreateTestProject(testProject);

        var result = new DotnetWorkloadCommand(Log, "restore")
            .WithWorkingDirectory(Path.Combine(testAsset.Path, testProject.Name))
            .Execute();

        result.Should().Pass();
        result.StdOut.Should().NotContain(string.Format(Commands.CliCommandStrings.WorkloadUpdateUpdateSucceeded, string.Empty).Trim());
        result.StdOut.Should().NotContain(string.Format(Commands.CliCommandStrings.InstallingWorkloads, string.Empty).Trim());
    }

    private bool IsRunningInContainer()
    {
        if (!File.Exists("/.dockerenv"))
        {
            return false;
        }

        string osDescription = RuntimeInformation.OSDescription.ToLowerInvariant();
        return osDescription.Contains("centos") ||
               osDescription.Contains("debian") ||
               osDescription.Contains("ubuntu");
    }
}
