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
        if (IsRunningInContainer())
        {
            // Skipping test in a Helix container environment due to read-only DOTNET_ROOT, which causes workload restore to fail when writing workload metadata.
            return;
        }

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
        if (IsRunningInContainer())
        {
            // Skipping test in a Helix container environment due to read-only DOTNET_ROOT, which causes workload restore to fail when writing workload metadata.
            return;
        }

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
    public void ProjectEvaluationFailureReportsSdkResolverErrors()
    {
        if (IsRunningInContainer())
        {
            // Skipping test in a Helix container environment due to read-only DOTNET_ROOT, which causes workload restore to fail when writing workload metadata.
            return;
        }

        var projectDirectory = TestAssetsManager.CreateTestDirectory().Path;
        var emptySource = Path.Combine(projectDirectory, "emptySource");
        Directory.CreateDirectory(emptySource);
        File.WriteAllText(Path.Combine(projectDirectory, "NuGet.config"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="empty" value="{emptySource}" />
              </packageSources>
            </configuration>
            """);
        File.WriteAllText(Path.Combine(projectDirectory, "dirs.proj"), """
            <Project Sdk="Does.Not.Exist.Sdk/1.0.0">
            </Project>
            """);

        var result = new DotnetWorkloadCommand(Log, "restore", "dirs.proj", "--skip-manifest-update")
            .WithWorkingDirectory(projectDirectory)
            .Execute();

        result.Should().Fail()
            .And.HaveStdErrContaining(Path.Combine(projectDirectory, "dirs.proj"))
            .And.HaveStdErrContaining("Could not resolve SDK \"Does.Not.Exist.Sdk\"")
            .And.NotHaveStdErrContaining("Unhandled exception");
    }

    [TestMethod]
    public void ItSetsDotnetHostPathForProjectEvaluationAndWorkloadDiscovery()
    {
        if (IsRunningInContainer())
        {
            // Skipping test in a Helix container environment due to read-only DOTNET_ROOT, which causes workload restore to fail when writing workload metadata.
            return;
        }

        var projectDirectory = TestAssetsManager.CreateTestDirectory().Path;
        File.WriteAllText(Path.Combine(projectDirectory, "dirs.proj"), """
            <Project>
              <PropertyGroup>
                <EvaluationDotnetHostPath>$(DOTNET_HOST_PATH)</EvaluationDotnetHostPath>
              </PropertyGroup>

              <Target Name="_GetRequiredWorkloads">
                <PropertyGroup>
                  <TargetDotnetHostPath>$([System.Environment]::GetEnvironmentVariable('DOTNET_HOST_PATH'))</TargetDotnetHostPath>
                </PropertyGroup>
                <Error Condition="'$(EvaluationDotnetHostPath)' == ''" Text="DOTNET_HOST_PATH was not set during project evaluation." />
                <Error Condition="'$(TargetDotnetHostPath)' == ''" Text="DOTNET_HOST_PATH was not set during _GetRequiredWorkloads." />
                <Message Importance="High" Text="EvaluationDotnetHostPath=$(EvaluationDotnetHostPath)" />
                <Message Importance="High" Text="TargetDotnetHostPath=$(TargetDotnetHostPath)" />
              </Target>
            </Project>
            """);

        var command = new DotnetWorkloadCommand(Log, "restore", "dirs.proj", "--skip-manifest-update")
            .WithWorkingDirectory(projectDirectory);
        command.EnvironmentToRemove.Add("DOTNET_HOST_PATH");

        // The SDK reports its host path with symlinks resolved (for example /tmp -> /private/tmp on macOS).
        string expectedHostPath = TestPathUtility.ResolveTempPrefixLink(SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath);
        var result = command.Execute();
        result.Should().Pass();
        GetReportedPath(result.StdOut, "EvaluationDotnetHostPath=").Should().Be(expectedHostPath);
        GetReportedPath(result.StdOut, "TargetDotnetHostPath=").Should().Be(expectedHostPath);

        static string GetReportedPath(string? output, string prefix)
        {
            string? line = output?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
            line.Should().NotBeNull($"the output should contain '{prefix}'");
            return TestPathUtility.ResolveTempPrefixLink(line![prefix.Length..]);
        }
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
