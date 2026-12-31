// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using Microsoft.DotNet.Cli.Commands.Test;
using CommandResult = Microsoft.DotNet.Cli.Utils.CommandResult;
using ExitCodes = Microsoft.NET.TestFramework.ExitCode;

namespace Microsoft.DotNet.Cli.Test.Tests
{
    [TestClass]
    public class GivenDotnetTestBuildsAndRunsTestsForMultipleTFMs : SdkTest
    {
        public GivenDotnetTestBuildsAndRunsTestsForMultipleTFMs()
        {
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunMultipleProjectWithDifferentTFMs_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("ProjectSolutionForMultipleTFMs", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFramework($"{DotnetVersionHelper.GetPreviousDotnetVersion()}", "TestProject");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                MatchCollection previousDotnetProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("TestProject", TestingConstants.Failed, useCurrentVersion: false, configuration));
                MatchCollection currentDotnetProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("OtherTestProject", TestingConstants.Passed, useCurrentVersion: true, configuration));

                MatchCollection skippedTestsMatches = Regex.Matches(result.StdOut!, "skipped Test2");
                MatchCollection failedTestsMatches = Regex.Matches(result.StdOut!, "failed Test3");

                Assert.IsGreaterThan(1, previousDotnetProjectMatches.Count);
                Assert.ContainsSingle(currentDotnetProjectMatches);

                Assert.ContainsSingle(failedTestsMatches);
                Assert.HasCount(2, skippedTestsMatches);

                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 5")
                    .And.Contain("succeeded: 2")
                    .And.Contain("failed: 1")
                    .And.Contain("skipped: 2");
            }

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunProjectWithMultipleTFMs_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithMultipleTFMsSolution", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFrameworks($"{DotnetVersionHelper.GetPreviousDotnetVersion()};{ToolsetInfo.CurrentTargetFramework}", "TestProject");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                MatchCollection previousDotnetProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("TestProject", TestingConstants.Failed, useCurrentVersion: false, configuration));
                MatchCollection currentDotnetProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("TestProject", TestingConstants.Failed, useCurrentVersion: true, configuration));
                MatchCollection currentDotnetOtherProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("OtherTestProject", TestingConstants.Passed, useCurrentVersion: true, configuration));

                MatchCollection skippedTestsMatches = Regex.Matches(result.StdOut!, "skipped Test1");
                MatchCollection failedTestsMatches = Regex.Matches(result.StdOut!, "failed Test2");
                MatchCollection timeoutTestsMatches = Regex.Matches(result.StdOut!, @"failed \(canceled\) Test3");
                MatchCollection errorTestsMatches = Regex.Matches(result.StdOut!, "failed Test4");

                Assert.IsGreaterThan(1, previousDotnetProjectMatches.Count);
                Assert.IsGreaterThan(1, currentDotnetProjectMatches.Count);
                Assert.ContainsSingle(currentDotnetOtherProjectMatches);

                Assert.HasCount(2, skippedTestsMatches);
                Assert.HasCount(2, failedTestsMatches);
                Assert.HasCount(2, timeoutTestsMatches);
                Assert.HasCount(2, errorTestsMatches);

                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 12")
                    .And.Contain("succeeded: 3")
                    .And.Contain("failed: 6")
                    .And.Contain("skipped: 3");
            }

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void RunProjectWithMultipleTFMs_ParallelizationTest_RunInParallelShouldFail(bool testTfmsInParallel)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithMultipleTFMsParallelization", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFrameworks($"{DotnetVersionHelper.GetPreviousDotnetVersion()};{ToolsetInfo.CurrentTargetFramework}", "TestProject");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .WithEnvironmentVariable("DOTNET_TEST_PARALLELIZATION_DIRECTORY", testInstance.Path)
                                    .Execute("--property", $"TestTfmsInParallel={testTfmsInParallel}");

            if (testTfmsInParallel)
            {
                if (!SdkTestContext.IsLocalized())
                {
                    result.StdOut
                        .Should().Contain("Test run summary: Failed!")
                        .And.Contain("total: 2")
                        .And.Contain("succeeded: 0")
                        .And.Contain("failed: 2")
                        .And.Contain("skipped: 0")
                        .And.Contain("This is run in parallel!");
                }
                else
                {
                    result.StdOut
                        .Should().Contain("This is run in parallel!");
                }

                result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
            }
            else
            {
                result.ExitCode.Should().Be(ExitCodes.Success);
            }
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RunProjectWithMultipleTFMsUsingRelativePath_ShouldSucceed(bool useProjectOption)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithMultipleTFMsParallelization", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFrameworks($"{DotnetVersionHelper.GetPreviousDotnetVersion()};{ToolsetInfo.CurrentTargetFramework}", "TestProject");

            string projectPath = Path.Combine("TestProject", "TestProject.csproj");
            string[] projectArguments = useProjectOption ? ["--project", projectPath] : [projectPath];

            new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("DOTNET_TEST_PARALLELIZATION_DIRECTORY", testInstance.Path)
                .Execute([.. projectArguments, "--property", "TestTfmsInParallel=false"])
                .Should()
                .Pass();
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunProjectWithMultipleTFMsWithArchOption_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithMultipleTFMsSolution", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFrameworks($"{DotnetVersionHelper.GetPreviousDotnetVersion()};{ToolsetInfo.CurrentTargetFramework}", "TestProject");
            var arch = RuntimeInformation.ProcessArchitecture.Equals(Architecture.Arm64) ? "arm64" : Environment.Is64BitOperatingSystem ? "x64" : "x86";

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration,
                                    "--arch", arch);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain("error NETSDK1134: Building a solution with a specific RuntimeIdentifier is not supported. If you would like to publish for a single RID, specify the RID at the individual project level instead.");
            }
            else
            {
                result.StdOut.Should().Contain("NETSDK1134");
            }

            result.ExitCode.Should().Be(ExitCodes.GenericFailure);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunProjectWithMSTestMetaPackageAndMultipleTFMs_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MSTestMetaPackageProjectWithMultipleTFMsSolution", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFrameworks($"{DotnetVersionHelper.GetPreviousDotnetVersion()};{ToolsetInfo.CurrentTargetFramework}");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                MatchCollection previousDotnetProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("TestProject", TestingConstants.Failed, useCurrentVersion: false, configuration));
                MatchCollection currentDotnetProjectMatches = Regex.Matches(result.StdOut!, RegexPatternHelper.GenerateProjectRegexPattern("TestProject", TestingConstants.Failed, useCurrentVersion: true, configuration));

                MatchCollection failedTestsMatches = Regex.Matches(result.StdOut!, "failed TestMethod3");

                Assert.IsGreaterThan(1, previousDotnetProjectMatches.Count);
                Assert.IsGreaterThan(1, currentDotnetProjectMatches.Count);

                Assert.HasCount(2, failedTestsMatches);

                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 5")
                    .And.Contain("succeeded: 3")
                    .And.Contain("failed: 2")
                    .And.Contain("skipped: 0");
            }

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
        }

        [TestMethod]
        public void RunProjectWithMSTestMetaPackageAndMultipleTFMs_UsesContextualOutputOnlyInAzureWhenParallel()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MSTestMetaPackageProjectWithMultipleTFMsSolution", Guid.NewGuid().ToString())
                .WithSource();
            string previousFramework = DotnetVersionHelper.GetPreviousDotnetVersion();
            string currentFramework = ToolsetInfo.CurrentTargetFramework;
            testInstance.WithTargetFrameworks($"{previousFramework};{currentFramework}");

            CommandResult Run(string tfBuild, int degreeOfParallelism) =>
                new DotnetTestCommand(Log, disableNewOutput: false)
                    .WithWorkingDirectory(testInstance.Path)
                    .WithEnvironmentVariable("TF_BUILD", tfBuild)
                    .Execute(
                        "-c", TestingConstants.Debug,
                        "--max-parallel-test-modules", degreeOfParallelism.ToString());

            CommandResult parallelAzureRun = Run("true", degreeOfParallelism: 2);
            parallelAzureRun.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
            parallelAzureRun.StdOut.Should()
                .Contain("##[group]Test run summary:")
                .And.Contain("##[endgroup]");

            string outputWithoutAnsi = Regex.Replace(parallelAzureRun.StdOut!, "\x1b\\[[0-9;]*[a-zA-Z]", string.Empty);
            foreach (string framework in new[] { previousFramework, currentFramework })
            {
                Regex.IsMatch(
                    outputWithoutAnsi,
                    $@"\[TestProject {Regex.Escape(framework)}(?:\|[^\]]+)?\] failed TestMethod3")
                    .Should().BeTrue($"the {framework} failure should identify its test module");
            }

            foreach ((string tfBuild, int degreeOfParallelism) in new[] { ("true", 1), ("false", 2) })
            {
                CommandResult run = Run(tfBuild, degreeOfParallelism);
                run.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
                run.StdOut.Should().NotContain("##[group]Test run summary:");
                foreach (string framework in new[] { previousFramework, currentFramework })
                {
                    run.StdOut.Should().NotContain($"[TestProject {framework}");
                }
            }

            TestAsset passingTestInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithZeroTestsAndPassingTests", Guid.NewGuid().ToString())
                .WithSource();
            CommandResult passingRun = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(passingTestInstance.Path)
                .WithEnvironmentVariable("TF_BUILD", "true")
                .Execute(
                    "-c", TestingConstants.Debug,
                    "--max-parallel-test-modules", "2");

            passingRun.ExitCode.Should().Be(ExitCodes.Success);
            passingRun.StdOut.Should()
                .Contain("##[group]Test run summary:")
                .And.Contain("##[endgroup]");
        }
    }
}
