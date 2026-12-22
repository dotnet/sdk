// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.DotNet.Cli.Commands;
using Microsoft.DotNet.Cli.Commands.Test;
using Microsoft.DotNet.Cli.Utils;
using CommandResult = Microsoft.DotNet.Cli.Utils.CommandResult;
using ExitCodes = Microsoft.NET.TestFramework.ExitCode;
using TestExitCode = Microsoft.DotNet.Cli.Commands.Test.ExitCode;

namespace Microsoft.DotNet.Cli.Test.Tests
{
    [TestClass]
    public class GivenDotnetTestBuildsAndRunsTests : SdkTest
    {
        public GivenDotnetTestBuildsAndRunsTests()
        {
        }

        // The same syntax works on Windows and Unix ($VAR does not get expanded Unix).
        private static string EnvironmentVariableReference(string name)
            => $"%{name}%";

        private static void MakeAllTestsSkipped(TestAsset testInstance)
        {
            string programPath = Path.Join(testInstance.Path, "Program.cs");
            File.WriteAllText(
                programPath,
                File.ReadAllText(programPath).Replace(
                    """new PassedTestNodeStateProperty("OK")""",
                    """new SkippedTestNodeStateProperty("OK skipped too!")"""));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RunNoBuildWithInvocationLifetimeMetadata_DoesNotActivateCoordination(bool handlersDeclared)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            string programPath = Path.Join(testInstance.Path, "Program.cs");
            File.WriteAllText(
                programPath,
                File.ReadAllText(programPath).Replace(
                    "var testApplicationBuilder =",
                    """
                    if (Environment.GetEnvironmentVariable("TESTINGPLATFORM_INVOCATIONLIFETIME_ROLE") is not null
                        || Environment.GetEnvironmentVariable("TESTINGPLATFORM_INVOCATIONLIFETIME_COORDINATED") is not null)
                    {
                        throw new InvalidOperationException("Unexpected invocation lifetime coordination.");
                    }
                    var testApplicationBuilder =
                    """,
                    StringComparison.Ordinal));
            new BuildCommand(testInstance).Execute().Should().Pass();

            // Change only evaluated metadata after building: it cannot prove that the runnable binary is current.
            if (handlersDeclared)
            {
                testInstance.WithProjectChanges(project =>
                {
                    var ns = project.Root!.Name.Namespace;
                    project.Root.Add(
                        new XElement(ns + "PropertyGroup",
                            new XElement(ns + "TestingPlatformInvocationLifetimeCoordinationSupported", "true")),
                        new XElement(ns + "ItemGroup",
                            new XElement(ns + "TestingPlatformInvocationLifetimeHandler", new XAttribute("Include", "Sql"))));
                });
            }

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en")
                .Execute("--project", "TestProject.csproj", "--no-build");

            result.ExitCode.Should().Be(TestExitCode.Success);
            result.StdOut.Should().NotBeNull();
            Regex.Matches(result.StdOut!, Regex.Escape(CliCommandStrings.InvocationLifetimeNoBuild))
                .Count.Should().Be(handlersDeclared ? 1 : 0);
            result.StdOut.Should().NotContain("Unexpected invocation lifetime coordination.")
                .And.NotContain("Invocation lifetime setup");
        }

        [TestMethod]
        [DataRow("--no-dependencies", true)]
        [DataRow("--property:BuildProjectReferences=false", true)]
        [DataRow("--no-dependencies", false)]
        public void RunWithoutBuildingProjectReferencesAndInvocationLifetimeMetadata_DoesNotActivateCoordination(string option, bool handlersDeclared)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString() + handlersDeclared)
                .WithSource();
            string programPath = Path.Join(testInstance.Path, "Program.cs");
            File.WriteAllText(
                programPath,
                File.ReadAllText(programPath).Replace(
                    "var testApplicationBuilder =",
                    """
                    if (Environment.GetEnvironmentVariable("TESTINGPLATFORM_INVOCATIONLIFETIME_ROLE") is not null
                        || Environment.GetEnvironmentVariable("TESTINGPLATFORM_INVOCATIONLIFETIME_COORDINATED") is not null)
                    {
                        throw new InvalidOperationException("Unexpected invocation lifetime coordination.");
                    }
                    var testApplicationBuilder =
                    """,
                    StringComparison.Ordinal));
            if (handlersDeclared)
            {
                testInstance.WithProjectChanges(project =>
                {
                    var ns = project.Root!.Name.Namespace;
                    project.Root.Add(
                        new XElement(ns + "PropertyGroup",
                            new XElement(ns + "TestingPlatformInvocationLifetimeCoordinationSupported", "true")),
                        new XElement(ns + "ItemGroup",
                            new XElement(ns + "TestingPlatformInvocationLifetimeHandler", new XAttribute("Include", "Sql"))));
                });
            }

            // The test project itself is built, but outputs of its project references would be reused as-is.
            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en")
                .Execute("--project", "TestProject.csproj", option);

            result.ExitCode.Should().Be(TestExitCode.Success);
            result.StdOut.Should().NotBeNull();
            Regex.Matches(result.StdOut!, Regex.Escape(CliCommandStrings.InvocationLifetimeNoDependencies))
                .Count.Should().Be(handlersDeclared ? 1 : 0);
            result.StdOut.Should().NotContain(CliCommandStrings.InvocationLifetimeNoBuild)
                .And.NotContain("Unexpected invocation lifetime coordination.")
                .And.NotContain("Invocation lifetime setup");
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectWithNoTests_ShouldReturnExitCodeZeroTests(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectSolution", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Zero tests ran")
                    .And.Contain("total: 0")
                    .And.Contain("succeeded: 0")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void RunTestSessionFailure_ShouldNotReportPassedSummary(bool failDuringCreate)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            string programPath = Path.Join(testInstance.Path, "Program.cs");
            string sessionResult = failDuringCreate ? "CreateTestSessionResult" : "CloseTestSessionResult";
            File.WriteAllText(
                programPath,
                File.ReadAllText(programPath).Replace(
                    $"new {sessionResult}() {{ IsSuccess = true }}",
                    $"new {sessionResult}() {{ IsSuccess = false }}",
                    StringComparison.Ordinal));

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.NotContain("Test run summary: Passed!")
                    .And.Contain("failed: 0");
            }

            result.ExitCode.Should().Be(TestExitCode.TestAdapterTestSessionFailure);
        }

        [TestMethod]
        [DataRow(false, TestExitCode.Success, TestExitCode.Success)]
        [DataRow(true, TestExitCode.Success, TestExitCode.Success)]
        [DataRow(false, TestExitCode.GenericFailure, TestExitCode.GenericFailure)]
        [DataRow(true, TestExitCode.GenericFailure, TestExitCode.GenericFailure)]
        [DataRow(false, TestExitCode.ZeroTests, TestExitCode.GenericFailure)]
        public void RunAffectedTestsWithoutTestHost_ReportsSelectionAndSummary(
            bool collectTestMap, int orchestratorExitCode, int expectedExitCode)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            string programPath = Path.Join(testInstance.Path, "Program.cs");
            string feature = collectTestMap ? "RefreshMappingsOrchestrator" : "RunAffectedTestsOrchestrator";
            AddAffectedTestsExtension(programPath, feature, orchestratorExitCode, orchestrate: true);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable(TestCommandDefinition.MicrosoftTestingPlatform.EnableAffectedTestsEnvironmentVariable, "1")
                .Execute("-c", TestingConstants.Debug, collectTestMap ? "--collect-test-map" : "--affected-tests");

            if (!SdkTestContext.IsLocalized())
            {
                if (collectTestMap)
                {
                    result.StdOut.Should().Contain(expectedExitCode == TestExitCode.Success
                        ? "Test map collection: Completed."
                        : "Test map collection: Failed.");
                    result.StdOut.Should().NotContain("Test run summary:")
                        .And.NotContain("total: 0")
                        .And.NotContain("skipped: 0");
                }
                else if (expectedExitCode == TestExitCode.Success)
                {
                    result.StdOut
                        .Should().Contain("Test run summary: Zero tests ran")
                        .And.Contain("total: 0")
                        .And.Contain("skipped: 0")
                        .And.NotContain("Test run summary: Passed!")
                        .And.NotContain("Handshake failures:");
                }
                else
                {
                    result.StdOut.Should().Contain("Test run summary: Failed!");
                }

                if (!collectTestMap && expectedExitCode == TestExitCode.Success)
                {
                    result.StdOut.Should().Contain("No affected tests selected");
                }
                else
                {
                    result.StdOut.Should().NotContain("No affected tests selected");
                }
            }

            result.ExitCode.Should().Be(expectedExitCode);
        }

        [TestMethod]
        public void ParallelAffectedRun_ShowsSelectedOutModuleWithoutCountingItAsASkippedTest()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithTests", Guid.NewGuid().ToString())
                .WithSource();
            AddAffectedTestsExtension(Path.Combine(testInstance.Path, "TestProject", "Program.cs"),
                "RunAffectedTestsOrchestrator", TestExitCode.Success, orchestrate: true);
            AddAffectedTestsExtension(Path.Combine(testInstance.Path, "OtherTestProject", "Program.cs"),
                "RunAffectedTestsOrchestrator", TestExitCode.Success, orchestrate: false);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("TF_BUILD", "true")
                .WithEnvironmentVariable(TestCommandDefinition.MicrosoftTestingPlatform.EnableAffectedTestsEnvironmentVariable, "1")
                .Execute("--solution", "MultiTestProjectSolutionWithTests.sln", "-c", TestingConstants.Debug,
                    "--affected-tests", "--no-ansi", "--no-progress",
                    "--max-parallel-test-modules", "2");

            result.ExitCode.Should().Be(TestExitCode.Success);
            if (!SdkTestContext.IsLocalized())
            {
                string output = result.StdOut ?? string.Empty;
                output.Should().Contain($"[TestProject {ToolsetInfo.CurrentTargetFramework}")
                    .And.Contain($"[OtherTestProject {ToolsetInfo.CurrentTargetFramework}")
                    .And.Contain("skipped (No affected tests selected)")
                    .And.Contain("total: 2")
                    .And.Contain("skipped: 1")
                    .And.NotContain("Handshake failures:");
                output.LastIndexOf("Test run summary: Passed!", StringComparison.Ordinal)
                    .Should().BeGreaterThan(output.LastIndexOf("No affected tests selected", StringComparison.Ordinal));
            }
        }

        private static void AddAffectedTestsExtension(string programPath, string feature, int orchestratorExitCode, bool orchestrate)
        {
            string registerOrchestrator = orchestrate
                ? "testApplicationBuilder.TestHostOrchestrator.AddTestHostOrchestrator(_ => extension);"
                : string.Empty;
            string program = File.ReadAllText(programPath).Replace(
                "var testApplicationBuilder = await TestApplication.CreateBuilderAsync(args);",
                $$"""
                var testApplicationBuilder = await TestApplication.CreateBuilderAsync(args);
                var extension = new NoSelectionExtension("{{feature}}", {{orchestratorExitCode}});
                testApplicationBuilder.CommandLine.AddProvider(() => extension);
                {{registerOrchestrator}}
                """,
                StringComparison.Ordinal);
            File.WriteAllText(
                programPath,
                """
                #pragma warning disable TPEXP
                using Microsoft.Testing.Platform.CommandLine;
                using Microsoft.Testing.Platform.Extensions;
                using Microsoft.Testing.Platform.Extensions.CommandLine;
                using Microsoft.Testing.Platform.Extensions.TestHostOrchestrator;

                """ + Environment.NewLine + program + Environment.NewLine + """
                public sealed class NoSelectionExtension(string feature, int exitCode)
                    : ITestHostExecutionOrchestrator, ICommandLineOptionsProvider
                {
                    public string Uid => feature;
                    public string Version => "1.0.0";
                    public string DisplayName => feature;
                    public string Description => feature;
                    public Task<bool> IsEnabledAsync() => Task.FromResult(true);
                    public Task<int> OrchestrateTestHostExecutionAsync(CancellationToken cancellationToken)
                        => Task.FromResult(exitCode);
                    public IReadOnlyCollection<CommandLineOption> GetCommandLineOptions() =>
                    [
                        new("affected-tests", "Select affected tests.", ArgumentArity.Zero, isHidden: false),
                        new("collect-test-map", "Collect test mappings.", ArgumentArity.Zero, isHidden: false),
                    ];
                    public Task<ValidationResult> ValidateOptionArgumentsAsync(CommandLineOption commandOption, string[] arguments)
                        => ValidationResult.ValidTask;
                    public Task<ValidationResult> ValidateCommandLineOptionsAsync(ICommandLineOptions commandLineOptions)
                        => ValidationResult.ValidTask;
                }
                """);
        }

        [TestMethod]
        [DataRow("", false, ExitCodes.Success, "Passed!")]
        [DataRow("allow-skipped", false, ExitCodes.Success, "Passed!")]
        [DataRow("strict", false, ExitCodes.ZeroTests, "Zero tests ran")]
        [DataRow("strict", true, ExitCodes.Success, "Passed!")]
        public void RunAllSkippedTestsHonorsZeroTestsAndIgnoreExitCodePolicies(
            string zeroTestsPolicy,
            bool ignoreZeroTestsExitCode,
            int expectedExitCode,
            string expectedSummary)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            MakeAllTestsSkipped(testInstance);

            var arguments = new List<string> { "-c", TestingConstants.Debug };
            if (zeroTestsPolicy.Length > 0)
            {
                arguments.Add("--zero-tests-policy");
                arguments.Add(zeroTestsPolicy);
            }

            if (ignoreZeroTestsExitCode)
            {
                arguments.Add("--ignore-exit-code");
                arguments.Add(ExitCodes.ZeroTests.ToString());
            }

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute([.. arguments]);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain($"Test run summary: {expectedSummary}")
                    .And.Contain("total: 2")
                    .And.Contain("succeeded: 0")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 2");

                if (expectedExitCode == ExitCodes.Success)
                {
                    result.StdOut.Should().NotContain("Test run completed with non-success exit code");
                }
                else
                {
                    result.StdOut.Should().Contain($"Test run completed with non-success exit code: {expectedExitCode}");
                }
            }

            result.ExitCode.Should().Be(expectedExitCode);
        }

        [TestMethod]
        [DataRow("--zero-tests-policy\n'strict'", ExitCodes.ZeroTests, "Zero tests ran")]
        [DataRow("--zero-tests-policy\n'strict'\n--ignore-exit-code\n'8'", ExitCodes.Success, "Passed!")]
        public void RunAllSkippedTestsHonorsPoliciesFromResponseFile(
            string responseFileContents,
            int expectedExitCode,
            string expectedSummary)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            MakeAllTestsSkipped(testInstance);
            string responseFilePath = Path.Join(testInstance.Path, "options.rsp");
            File.WriteAllText(responseFilePath, responseFileContents);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug, $"@{responseFilePath}");

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain($"Test run summary: {expectedSummary}");
            }

            result.ExitCode.Should().Be(expectedExitCode);
        }

        [TestMethod]
        public void RunAllSkippedTestsHonorsStrictPolicyFromExplicitConfigurationFile()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            MakeAllTestsSkipped(testInstance);
            string configurationFilePath = Path.Join(testInstance.Path, "strict.testconfig.json");
            File.WriteAllText(
                configurationFilePath,
                """{"commandLineOptions":{"zero-tests-policy":"strict"}}""");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug, "--config-file", configurationFilePath);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain("Test run summary: Zero tests ran");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [TestMethod]
        public void RunNoTestsHonorsIgnoredExitCodeFromExplicitConfigurationFile()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectSolution", Guid.NewGuid().ToString())
                .WithSource();
            string configurationFilePath = Path.Join(testInstance.Path, "ignore.testconfig.json");
            File.WriteAllText(
                configurationFilePath,
                """{"commandLineOptions":{"ignore-exit-code":"8"}}""");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug, "--config-file", configurationFilePath);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Zero tests ran")
                    .And.NotContain("Test run summary: Passed!");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        [DataRow(null, null)]
        [DataRow("all", "all")]
        [DataRow("all", "none")]
        [DataRow("none", "all")]
        [DataRow("none", "none")]
        public void RunCapturedOutputHonorsDefaultAndIndependentOverrides(string? stdoutMode, string? stderrMode)
        {
            TestAsset testInstance = TestAssetsManager
                .CopyTestAsset("MSTestMetaPackageProjectWithMultipleTFMsSolution", Guid.NewGuid().ToString())
                .WithSource();
            File.WriteAllText(
                Path.Join(testInstance.Path, "TestProject", "UnitTest1.cs"),
                """
                namespace TestProject;

                [TestClass]
                public class UnitTest1
                {
                    [TestMethod]
                    public void PassingTest()
                    {
                        Console.WriteLine("captured stdout PassingTest");
                        Console.Error.WriteLine("captured stderr PassingTest");
                    }

                    [TestMethod]
                    public void SkippedTest()
                    {
                        Console.WriteLine("captured stdout SkippedTest");
                        Console.Error.WriteLine("captured stderr SkippedTest");
                        Assert.Inconclusive("intentional skip");
                    }

                    [TestMethod]
                    public void FailingTest()
                    {
                        Console.WriteLine("captured stdout FailingTest");
                        Console.Error.WriteLine("captured stderr FailingTest");
                        Assert.Fail("intentional failure");
                    }
                }
                """);
            List<string> arguments =
            [
                "--project", Path.Join("TestProject", "TestProject.csproj"),
                "-c", TestingConstants.Debug,
                "--output", "detailed",
                "--no-ansi", "--no-progress",
            ];
            if (stdoutMode is not null)
            {
                arguments.AddRange(["--show-stdout", stdoutMode]);
            }
            if (stderrMode is not null)
            {
                arguments.AddRange(["--show-stderr", stderrMode]);
            }

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en")
                .Execute([.. arguments]);

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
            string output = result.StdOut!;
            output.Should().Contain("Test run summary: Failed!")
                .And.Contain("total: 3")
                .And.Contain("failed: 1")
                .And.Contain("succeeded: 1")
                .And.Contain("skipped: 1");
            foreach (string testName in new[] { "PassingTest", "SkippedTest", "FailingTest" })
            {
                Match block = Regex.Match(
                    output,
                    $@"(?ms)^(?:passed|failed|skipped) [^\r\n]*\b{testName}\b[^\r\n]*\r?\n.*?(?=^(?:passed|failed|skipped) |\z)");
                block.Success.Should().BeTrue($"the result for {testName} must remain visible");
                bool isFailed = testName == "FailingTest";
                AssertStream("stdout", "Standard output", stdoutMode);
                AssertStream("stderr", "Error output", stderrMode);

                void AssertStream(string stream, string heading, string? mode)
                {
                    string payload = $"captured {stream} {testName}";
                    if (mode == "all" || (mode is null or "failed" && isFailed))
                    {
                        block.Value.Should().Contain(payload).And.Contain(heading);
                    }
                    else
                    {
                        block.Value.Should().NotContain(payload).And.NotContain(heading);
                    }
                }
            }
        }

        [TestMethod]
        [DataRow("--show-stdout")]
        [DataRow("--show-stderr")]
        public void RunCapturedOutputInvalidModeRetainsTestApplicationDiagnostic(string option)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en")
                .Execute("-c", TestingConstants.Debug, option, "invalid");

            result.ExitCode.Should().Be(TestExitCode.InvalidCommandLine);
            (result.StdOut + result.StdErr).Should().Contain(option)
                .And.Contain("expect a single parameter with value 'All', 'Failed', or 'None'");
        }

        [TestMethod]
        public void RunAppliesReporterOptionsFromResponseFile()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            string responseFilePath = Path.Join(testInstance.Path, "reporter.rsp");
            File.WriteAllText(
                responseFilePath,
                "--show-test-results=passed");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug, $"@{responseFilePath}");

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("passed Test0")
                    .And.NotContain("skipped Test1");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        public void RunAppliesReporterOptionsFromConfigurationFile()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            string configurationFilePath = Path.Join(testInstance.Path, "reporter.testconfig.json");
            File.WriteAllText(
                configurationFilePath,
                """{"commandLineOptions":{"show-test-results":["passed"]}}""");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug, "--config-file", configurationFilePath);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("passed Test0")
                    .And.NotContain("skipped Test1");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        public void RunAllSkippedTestsHonorsStrictPolicyFromDefaultConfigurationFile()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource()
                .WithProjectChanges(project =>
                {
                    var ns = project.Root!.Name.Namespace;
                    project.Root.Add(
                        new XElement(
                            ns + "ItemGroup",
                            new XElement(
                                ns + "None",
                                new XAttribute("Update", "TestProject.testconfig.json"),
                                new XElement(ns + "CopyToOutputDirectory", "PreserveNewest"))));
                });
            MakeAllTestsSkipped(testInstance);
            File.WriteAllText(
                Path.Join(testInstance.Path, "TestProject.testconfig.json"),
                """{"commandLineOptions":{"zero-tests-policy":"strict"}}""");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain("Test run summary: Zero tests ran");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [TestMethod]
        public void RunAllSkippedTestsHonorsLaunchProfilePolicyAndEnvironmentPrecedence()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            MakeAllTestsSkipped(testInstance);
            string propertiesDirectory = Path.Join(testInstance.Path, "Properties");
            Directory.CreateDirectory(propertiesDirectory);
            File.WriteAllText(
                Path.Join(propertiesDirectory, "launchSettings.json"),
                """
                {
                  "profiles": {
                    "TestProject": {
                      "commandName": "Project",
                      "commandLineArgs": "--zero-tests-policy strict --ignore-exit-code 8",
                      "environmentVariables": {
                        "TESTINGPLATFORM_EXITCODE_IGNORE": "9"
                      }
                    }
                  }
                }
                """);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Zero tests ran")
                    .And.Contain($"Test run completed with non-success exit code: {ExitCodes.ZeroTests}");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Windows)]
        public void RunAllSkippedTestsHonorsCaseInsensitiveLaunchProfileEnvironmentOnWindows()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            MakeAllTestsSkipped(testInstance);
            string propertiesDirectory = Path.Join(testInstance.Path, "Properties");
            Directory.CreateDirectory(propertiesDirectory);
            File.WriteAllText(
                Path.Join(propertiesDirectory, "launchSettings.json"),
                """
                {
                  "profiles": {
                    "TestProject": {
                      "commandName": "Project",
                      "commandLineArgs": "--zero-tests-policy strict --ignore-exit-code 8",
                      "environmentVariables": {
                        "testingplatform_exitcode_ignore": "9"
                      }
                    }
                  }
                }
                """);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Zero tests ran")
                    .And.Contain($"Test run completed with non-success exit code: {ExitCodes.ZeroTests}");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [TestMethod]
        [OSCondition(OperatingSystems.Linux | OperatingSystems.OSX)]
        public void RunAllSkippedTestsHonorsCaseSensitiveLaunchProfileEnvironmentOnUnix()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();
            MakeAllTestsSkipped(testInstance);
            string propertiesDirectory = Path.Join(testInstance.Path, "Properties");
            Directory.CreateDirectory(propertiesDirectory);
            File.WriteAllText(
                Path.Join(propertiesDirectory, "launchSettings.json"),
                """
                {
                  "profiles": {
                    "TestProject": {
                      "commandName": "Project",
                      "commandLineArgs": "--zero-tests-policy strict",
                      "environmentVariables": {
                        "testingplatform_exitcode_ignore": "9"
                      }
                    }
                  }
                }
                """);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("TESTINGPLATFORM_EXITCODE_IGNORE", "8")
                .Execute("-c", TestingConstants.Debug);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain("Test run summary: Passed!");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        public void RunMinimumExpectedTestsViolationHonorsIgnoreExitCodePolicy()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                    "-c", TestingConstants.Debug,
                    "--minimum-expected-tests", "3",
                    "--ignore-exit-code", ExitCodes.MinimumExpectedTestsPolicyViolation.ToString());

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Passed!")
                    .And.Contain("total: 2")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 1")
                    .And.NotContain("Minimum expected tests policy violation")
                    .And.NotContain("Test run completed with non-success exit code");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectWithWithRetryFeature_ShouldSucceed(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestAppSimpleWithRetry", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("(try 2)")
                    .And.NotContain("(try 3)")
                    .And.NotContain("(try 4)")
                    .And.Contain("total: 1")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0")
                    // The test failed on the first attempt and passed on the retry, so it is reported as flaky and
                    // accounted for by the retry lines that replaced the old 'total: 1 (+1 retried)' suffix.
                    .And.Contain("flaky: 1 (passed after retry)")
                    .And.Contain("retried: 1 test(s), 1 extra run(s)")
                    .And.Contain("Flaky tests:");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunMultipleTestProjectsWithNoTests_ShouldReturnExitCodeZeroTests(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultipleTestProjectSolution", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Zero tests ran")
                    .And.Contain("total: 0")
                    .And.Contain("succeeded: 0")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0")
                    .And.NotContain("Expected to find --arg-from-my-target");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectWithTests_ShouldReturnExitCodeSuccess(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Passed!")
                    .And.Contain("skipped Test1")
                    .And.Contain("total: 2")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 1");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod, CombinatorialData]
        public void RunTestProjectWithTestsAndLaunchSettings_ShouldReturnExitCodeSuccess(
            [CombinatorialValues(TestingConstants.Debug, TestingConstants.Release)] string configuration, bool runJson)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithLaunchSettings", identifier: $"{configuration}_{runJson}")
                .WithSource();

            var launchSettingsPath = Path.Join(testInstance.Path, "Properties", "launchSettings.json");
            var runJsonPath = Path.Join(testInstance.Path, "TestProjectWithLaunchSettings.run.json");
            File.WriteAllText(Path.Join(testInstance.Path, "Directory.Build.props"), """
                <Project>
                  <PropertyGroup>
                    <LaunchArgument>--from-launch-settings</LaunchArgument>
                    <LaunchEnvironment>TestValue1</LaunchEnvironment>
                  </PropertyGroup>
                </Project>
                """);

            File.WriteAllText(launchSettingsPath, """
                {
                    "profiles": {
                        "ConsoleApp25": {
                            "commandName": "Project",
                            "commandLineArgs": "$(LaunchArgument)",
                            "environmentVariables": {
                                "MY_VARIABLE_FROM_LAUNCH_SETTINGS": "$(LaunchEnvironment)"
                            }
                        }
                    }
                }
                """);

            if (runJson)
            {
                File.Move(launchSettingsPath, runJsonPath);
            }

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr
                    .Should().Contain("Using launch settings from")
                    .And.Contain(runJson ? "TestProjectWithLaunchSettings.run.json..." : $"Properties{Path.DirectorySeparatorChar}launchSettings.json...");

                result.StdOut
                    .Should().Contain("Test run summary: Passed!")
                    .And.Contain("MY_VARIABLE_FROM_LAUNCH_SETTINGS=TestValue1")
                    .And.Contain("skipped Test1")
                    .And.Contain("total: 2")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 1");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        public void RunTestProjectWithInvalidMSBuildExpressionInLaunchSettings_ShouldReturnExitCodeSuccess()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithTests")
                .WithSource();

            string propertiesDirectory = Path.Join(testInstance.Path, "Properties");
            Directory.CreateDirectory(propertiesDirectory);
            File.WriteAllText(Path.Join(propertiesDirectory, "launchSettings.json"), """
                {
                    "profiles": {
                        "TestProjectWithTests": {
                            "commandName": "Project",
                            "commandLineArgs": "$([)"
                        }
                    }
                }
                """);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr.Should().Contain("could not be applied");
                result.StdOut.Should().Contain("Test run summary: Passed!");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        public void RunTestProjectWithIgnoredInvalidLaunchArguments_AppliesEnvironmentVariables()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithLaunchSettings")
                .WithSource();

            File.WriteAllText(Path.Join(testInstance.Path, "Properties", "launchSettings.json"), """
                {
                    "profiles": {
                        "TestProjectWithLaunchSettings": {
                            "commandName": "Project",
                            "commandLineArgs": "$([)",
                            "applicationUrl": "$([)",
                            "environmentVariables": {
                                "MY_VARIABLE_FROM_LAUNCH_SETTINGS": "$(LaunchEnvironment)"
                            }
                        }
                    }
                }
                """);
            File.WriteAllText(Path.Join(testInstance.Path, "Directory.Build.props"), """
                <Project>
                  <PropertyGroup>
                    <LaunchEnvironment>expanded-environment</LaunchEnvironment>
                  </PropertyGroup>
                </Project>
                """);
            string programPath = Path.Join(testInstance.Path, "Program.cs");
            File.WriteAllText(
                programPath,
                File.ReadAllText(programPath).Replace(
                    "if (!args.Contains(\"--from-launch-settings\"))",
                    "if (args.Contains(\"--from-launch-settings\"))"));

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug, "--no-launch-profile-arguments");

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain("MY_VARIABLE_FROM_LAUNCH_SETTINGS=expanded-environment");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectWithTestsAndNoLaunchSettings_ShouldReturnExitCodeSuccess(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithLaunchSettings", identifier: configuration)
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute(
                                        "-c", configuration,
                                        "--no-launch-profile");

            result.StdOut.Should()
                .Contain("FAILED to find argument from launchSettings.json")
                .And.NotContain("Using launch settings from");
        }

        [TestMethod]
        public void RunTestProjectWithTestsAndLaunchSettingsAndExecutableProfile()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithLaunchSettings")
                .WithSource();

            var launchSettingsPath = Path.Join(testInstance.Path, "Properties", "launchSettings.json");

            File.WriteAllText(launchSettingsPath, """
                {
                    "profiles": {
                        "Execute": {
                            "commandName": "Executable",
                            "executablePath": "dotnet",
                            "commandLineArgs": "--version"
                        }
                    }
                }
                """);

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                    "-c", TestingConstants.Debug);

            result.StdErr.Should()
                .Contain("Using launch settings from")
                .And.Contain($"Properties{Path.DirectorySeparatorChar}launchSettings.json...");

            result.StdOut.Should()
                .Contain("FAILED to find argument from launchSettings.json");
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectWithTestsAndNoLaunchSettingsArguments_ShouldReturnExitCodeSuccess(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithLaunchSettings", identifier: configuration)
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute(
                                        "-c", configuration,
                                        "--no-launch-profile-arguments", "true");

            result.StdErr.Should()
                .Contain("Using launch settings from")
                .And.Contain($"Properties{Path.DirectorySeparatorChar}launchSettings.json...");

            result.StdOut.Should()
                .Contain("FAILED to find argument from launchSettings.json");
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunMultipleTestProjectsWithFailingTests_ShouldReturnExitCodeAtLeastOneTestFailed(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithTests", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 5")
                    .And.Contain("succeeded: 2")
                    .And.Contain("failed: 1")
                    .And.Contain("skipped: 2");

                // Issue #52128: per-assembly summary lines must show their own counts in the
                // compact bracketed form that mirrors the in-progress indicator. The subprocess
                // stdout is redirected, so the SDK renders the ASCII glyph form "[+P/xF/?S]".
                Assert.MatchesRegex(
                    GeneratePerAssemblyCountsRegexPattern("TestProject", TestingConstants.Failed, configuration, passed: 1, failed: 1, skipped: 1),
                    result.StdOut);
                Assert.MatchesRegex(
                    GeneratePerAssemblyCountsRegexPattern("OtherTestProject", TestingConstants.Passed, configuration, passed: 1, failed: 0, skipped: 1),
                    result.StdOut);
            }

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
        }

        [TestMethod]
        public void RunMultipleTestProjectsWithPerModuleResultsDirectoryLayout_ShouldCreateSeparateDirectories()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithTests", Guid.NewGuid().ToString())
                .WithSource();
            string resultsDirectory = Path.Combine(testInstance.Path, "TestResults");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                    "-c", TestingConstants.Debug,
                    "--results-directory", resultsDirectory,
                    "--results-directory-layout", "per-module");

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);

            // Mirrors the artifacts output layout: <results>/<project>/<pivot>.
            Directory.GetDirectories(resultsDirectory).Select(Path.GetFileName)
                .Should().BeEquivalentTo(["TestProject", "OtherTestProject"]);
            foreach (string projectDirectory in Directory.GetDirectories(resultsDirectory))
            {
                Directory.GetDirectories(projectDirectory).Select(Path.GetFileName)
                    .Should().ContainSingle().Which.Should().MatchRegex(@"^net\d+\.\d+_[a-z0-9\-\.]+$");
            }
        }

        [TestMethod]
        public void RunMultipleTestProjectsWritingTheSameReportName_ShouldOverwriteWithFlatLayout()
        {
            // Regression coverage for https://github.com/microsoft/codecoverage/issues/226: both
            // projects write the same relative report file name into the shared results directory,
            // so only one report survives. This documents the behavior 'per-module' exists to fix.
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithSharedReportName", Guid.NewGuid().ToString())
                .WithSource();
            string resultsDirectory = Path.Combine(testInstance.Path, "TestResults");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                    "-c", TestingConstants.Debug,
                    "--results-directory", resultsDirectory,
                    // Serialize the modules so the two processes cannot race on the same file:
                    // the point of this test is which file survives, not concurrent write behavior.
                    "--max-parallel-test-modules", "1");

            result.ExitCode.Should().Be(ExitCodes.Success);
            Directory.GetFiles(resultsDirectory, "report.txt", SearchOption.AllDirectories)
                .Should().ContainSingle("both projects write into the same directory with the flat layout");
        }

        [TestMethod]
        public void RunMultipleTestProjectsWritingTheSameReportName_ShouldKeepBothWithPerModuleLayout()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithSharedReportName", Guid.NewGuid().ToString())
                .WithSource();
            string resultsDirectory = Path.Combine(testInstance.Path, "TestResults");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                    "-c", TestingConstants.Debug,
                    "--results-directory", resultsDirectory,
                    "--results-directory-layout", "per-module");

            result.ExitCode.Should().Be(ExitCodes.Success);

            string[] reports = Directory.GetFiles(resultsDirectory, "report.txt", SearchOption.AllDirectories);
            reports.Should().HaveCount(2, "each project writes its report into its own directory");
            reports.Select(File.ReadAllText).Should().BeEquivalentTo(["TestProjectA", "TestProjectB"]);
        }

        [TestMethod]
        public void RunMultipleTestProjectsWithArtifactsOutput_ShouldKeepReportsUnderArtifacts()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithSharedReportName", Guid.NewGuid().ToString())
                .WithSource();
            File.WriteAllText(
                Path.Combine(testInstance.Path, "Directory.Build.props"),
                """
                <Project>
                  <PropertyGroup>
                    <UseArtifactsOutput>true</UseArtifactsOutput>
                  </PropertyGroup>
                </Project>
                """);
            string resultsDirectory = Path.Combine(testInstance.Path, "artifacts", "test");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("-c", TestingConstants.Debug);

            result.ExitCode.Should().Be(ExitCodes.Success);

            string[] reports = Directory.GetFiles(resultsDirectory, "report.txt", SearchOption.AllDirectories);
            reports.Should().HaveCount(2, "artifacts output defaults to a collision-safe per-module layout");
            reports.Select(File.ReadAllText).Should().BeEquivalentTo(["TestProjectA", "TestProjectB"]);
            Directory.Exists(Path.Combine(testInstance.Path, "TestResults")).Should().BeFalse();
        }

        [TestMethod]
        public void RunTestProjectsWithTheSameNameAndPerModuleLayout_ShouldDisambiguateAndKeepBothReports()
        {
            // Two distinct projects both named 'Tests' would share a project folder, so the layout
            // appends an identity hash. Also covers the default results directory (no
            // --results-directory), which is the shape most users will hit first.
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithDuplicateProjectNames", Guid.NewGuid().ToString())
                .WithSource();
            string resultsDirectory = Path.Combine(testInstance.Path, "TestResults");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute(
                    "-c", TestingConstants.Debug,
                    "--results-directory-layout", "per-module");

            result.ExitCode.Should().Be(ExitCodes.Success);

            Directory.GetDirectories(resultsDirectory).Select(Path.GetFileName)
                .Should().HaveCount(2).And.AllSatisfy(name => name.Should().MatchRegex("^Tests_[0-9a-f]{16}$"));

            string[] reports = Directory.GetFiles(resultsDirectory, "report.txt", SearchOption.AllDirectories);
            reports.Should().HaveCount(2);
            reports.Select(File.ReadAllText).Should().BeEquivalentTo(["src", "samples"]);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunMultipleTestProjectsWithDifferentFailures_ShouldReturnExitCodeAtLeastOneTestFailed(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithDifferentFailures", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("--minimum-expected-tests", "2",
                                        "-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                Assert.MatchesRegex(RegexPatternHelper.GenerateProjectRegexPattern("TestProject", TestingConstants.ZeroTestsRan, true, configuration, "8"), result.StdOut);
                Assert.MatchesRegex(RegexPatternHelper.GenerateProjectRegexPattern("OtherTestProject", TestingConstants.Failed, true, configuration, "2"), result.StdOut);
                Assert.MatchesRegex(RegexPatternHelper.GenerateProjectRegexPattern("AnotherTestProject", TestingConstants.Passed, true, configuration), result.StdOut);

                // Issue #52128: per-assembly summary lines must show their own counts in the
                // compact bracketed form even when no tests ran in the assembly ("Zero tests ran")
                // and when an assembly failed. The subprocess stdout is redirected, so the SDK
                // renders the ASCII glyph form "[+P/xF/?S]".
                Assert.MatchesRegex(
                    GeneratePerAssemblyCountsRegexPattern("TestProject", TestingConstants.ZeroTestsRan, configuration, passed: 0, failed: 0, skipped: 0),
                    result.StdOut);
                Assert.MatchesRegex(
                    GeneratePerAssemblyCountsRegexPattern("OtherTestProject", TestingConstants.Failed, configuration, passed: 1, failed: 1, skipped: 1),
                    result.StdOut);
                Assert.MatchesRegex(
                    GeneratePerAssemblyCountsRegexPattern("AnotherTestProject", TestingConstants.Passed, configuration, passed: 1, failed: 0, skipped: 0),
                    result.StdOut);

                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 4")
                    .And.Contain("succeeded: 2")
                    .And.Contain("failed: 1")
                    .And.Contain("skipped: 1");
            }

            // The empty module (TestProject) reports exit code 8 (ZeroTests) but is normalized to success at
            // the aggregate level (microsoft/testfx#7457), so it no longer collides with the failing module's
            // exit code 2 to produce GenericFailure (1). The run's verdict is now AtLeastOneTestFailed (2).
            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunMultipleTestProjectsWhereOneRanZeroTests_ShouldReturnExitCodeSuccess(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithZeroTestsAndPassingTests", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                // One module matched no tests (its process returns exit code 8) while the other ran a passing
                // test, so the whole run still executed one test and its verdict is a pass.
                result.StdOut
                    .Should().Contain("Exit code: 8")
                    .And.Contain("Test run summary: Passed!")
                    .And.Contain("total: 1")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");
            }

            // The empty module reports exit code 8 (ZeroTests) but is normalized to success at the aggregate
            // level, and because the whole run executed at least one test the run-level zero-tests verdict does
            // not apply either. The overall verdict is Success (microsoft/testfx#7457).
            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectsWithHybridModeTestRunners_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("HybridTestRunnerTestProjects", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr.Should().Contain(string.Format(CliCommandStrings.CmdUnsupportedVSTestTestApplicationsDescription, "AnotherTestProject.csproj"));
            }

            result.ExitCode.Should().Be(ExitCodes.GenericFailure);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTestProjectsWithClassLibraryHavingIsTestProjectAndMTPProject_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("ClassLibraryWithIsTestProjectAndOtherTestProjects", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr.Should().Contain(string.Format(CliCommandStrings.CmdUnsupportedVSTestTestApplicationsDescription, "AnotherTestProject.csproj"));
            }

            result.ExitCode.Should().Be(ExitCodes.GenericFailure);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunOnEmptyFolder_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("EmptyFolder", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr.Should().Contain(CliCommandStrings.CmdNoProjectOrSolutionFileErrorDescription);
            }

            result.ExitCode.Should().Be(ExitCodes.GenericFailure);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunOnMultipleProjectFoldersWithoutSolutionFile_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultipleTestProjectsWithoutSolution", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr.Should().Contain(CliCommandStrings.CmdNoProjectOrSolutionFileErrorDescription);
            }

            result.ExitCode.Should().Be(ExitCodes.GenericFailure);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunTraversalProject_ShouldRunReferencedTestProjects(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TraversalTestProjects", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("dirs.proj", "-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                // The traversal project itself is not a test project. It should expand to its referenced
                // test projects, both of which run (and report zero tests via the dummy adapter).
                result.StdOut
                    .Should().Contain("Test run summary: Zero tests ran")
                    .And.Contain("total: 0")
                    .And.Contain("succeeded: 0")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");
            }

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunNestedTraversalProjectWithDiamond_ShouldRunSharedProjectOnce(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TraversalTestProjectsNested", Guid.NewGuid().ToString())
                .WithSource();

            // Each test-host launch drops a uniquely-named marker file, giving a deterministic count of
            // how many times each referenced project actually ran (robust to terminal progress re-rendering).
            string markerDir = Path.Combine(testInstance.Path, "run-markers");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .WithEnvironmentVariable("TRAVERSAL_MARKER_DIR", markerDir)
                                    .Execute("dirs.proj", "-c", configuration);

            // SharedTestProject is referenced by both the top-level dirs.proj and the nested sub\dirs.proj
            // (a diamond). Cross-recursion de-duplication must ensure it is only run once, while the leaf
            // project reachable only through the nested traversal must also run (proving recursion works).
            int sharedRuns = Directory.Exists(markerDir) ? Directory.GetFiles(markerDir, "SharedTestProject-*.marker").Length : 0;
            int leafRuns = Directory.Exists(markerDir) ? Directory.GetFiles(markerDir, "LeafTestProject-*.marker").Length : 0;

            sharedRuns.Should().Be(1);
            leafRuns.Should().Be(1);

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunDeeplyNestedTraversalProject_ShouldRunEveryReferencedTestProjectAndSkipNonTestProjects(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TraversalTestProjectsDeepNested", Guid.NewGuid().ToString())
                .WithSource();

            // Each test-host launch drops a uniquely-named marker file, giving a deterministic count of
            // how many times each referenced project actually ran.
            string markerDir = Path.Combine(testInstance.Path, "run-markers");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .WithEnvironmentVariable("TRAVERSAL_MARKER_DIR", markerDir)
                                    .Execute("dirs.proj", "-c", configuration);

            // The graph is three levels deep: dirs.proj -> level2\dirs.proj -> level2\level3\dirs.proj.
            // A test project is referenced at each level; all must run exactly once (proving deep recursion).
            int MarkerCount(string project) => Directory.Exists(markerDir) ? Directory.GetFiles(markerDir, $"{project}-*.marker").Length : 0;

            MarkerCount("Level1TestProject").Should().Be(1);
            MarkerCount("Level2TestProject").Should().Be(1);
            MarkerCount("DeepLeafTestProject").Should().Be(1);

            // NonTestLibrary is a plain class library referenced by the level-2 traversal. It is neither a
            // test project nor an MTP application, so it must be silently skipped: it never runs and does not
            // cause an error.
            MarkerCount("NonTestLibrary").Should().Be(0);

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunOnProjectWithSolutionFile_ShouldReturnExitCodeGenericFailure(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectFileAndSolutionFile", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute("-c", configuration);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut.Should().Contain(CliCommandStrings.CmdMultipleProjectOrSolutionFilesErrorDescription);
            }

            result.ExitCode.Should().Be(ExitCodes.GenericFailure);
        }

        [TestMethod]
        [CombinatorialData]
        public void RunOnProjectWithClassLibrary_ShouldReturnExitCodeSuccess(
            [CombinatorialValues(TestingConstants.Debug, TestingConstants.Release)] string configuration,
            [CombinatorialValues("TestProjectWithClassLibrary", "TestProjectWithClassLibraryDifferentTFMs")] string assetName,
            bool useFrameworkOption)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset(assetName, Guid.NewGuid().ToString())
                .WithSource();

            string[] args = useFrameworkOption
                ? new[] { "-c", configuration, "-f", ToolsetInfo.CurrentTargetFramework }
                : new[] { "-c", configuration };

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute(args);

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Passed!")
                    .And.Contain("total: 1")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void RunningWithGlobalPropertyShouldProperlyPropagate(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectWithConditionOnGlobalProperty", Guid.NewGuid().ToString())
                .WithSource();
            testInstance.WithTargetFramework($"{DotnetVersionHelper.GetPreviousDotnetVersion()}", "TestProject");

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute(
                                        "-c", configuration,
                                        "--property", "PROPERTY_TO_ENABLE_MTP=1");

            if (!SdkTestContext.IsLocalized())
            {
                result.StdOut
                    .Should().Contain("Test run summary: Passed!")
                    .And.Contain("total: 2")
                    .And.Contain("succeeded: 2")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");
            }

            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        public void RunMTPProjectWithUseAppHostFalse_ShouldWork()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectMTPWithUseAppHostFalse", Guid.NewGuid().ToString())
                .WithSource();

            // Run test with UseAppHost=false
            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute();

            // Verify the test runs successfully with UseAppHost=false
            result.ExitCode.Should().Be(ExitCodes.Success);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RunMTPProjectWithUseAppHostFalse_UsesCurrentMuxerOnlyForSdkDefaultRunCommand(bool setRunCommandExplicitly)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectMTPWithUseAppHostFalse", identifier: setRunCommandExplicitly.ToString())
                .WithSource();
            string tracePath = Path.Combine(testInstance.Path, "trace.log");

            string[] args = setRunCommandExplicitly ? ["-p:RunCommand=dotnet"] : [];
            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .WithEnvironmentVariable("DOTNET_CLI_TEST_TRACEFILE", tracePath)
                .Execute(args);

            result.ExitCode.Should().Be(ExitCodes.Success);

            // RunCommand defaults to a bare 'dotnet' when UseAppHost is false; 'dotnet test' must launch the muxer
            // running it rather than resolving 'dotnet' from the process search path. An explicit value is kept.
            string expectedRunCommand = setRunCommandExplicitly ? "dotnet" : SdkTestContext.Current.ToolsetUnderTest.DotNetHostPath;
            File.ReadAllText(tracePath).Should().Contain($"RunCommand: {expectedRunCommand}{Environment.NewLine}");
        }

        [TestMethod]
        [DataRow("3", ExitCodes.Success)]
        [DataRow("5", ExitCodes.Success)]
        [DataRow("7", ExitCodes.Success)]
        [DataRow("10", ExitCodes.Success)]
        [DataRow("11", ExitCodes.MinimumExpectedTestsPolicyViolation)]
        public void RunMTPSolutionWithMinimumExpectedTests(string value, int expectedExitCode)
        {
            // The solution has two test projects. Each reports 5 tests. So, total 10 tests.
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectSolutionTestingMinimumExpectedTests", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--minimum-expected-tests", value);

            result.ExitCode.Should().Be(expectedExitCode);
        }

        [TestMethod]
        public void RunMTPSolutionWithMaximumFailedTestsReturnsPolicyExitCode()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("MultiTestProjectSolutionWithDifferentFailures", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--maximum-failed-tests", "1");

            result.ExitCode.Should().Be(ExitCodes.TestExecutionStoppedForMaxFailedTests);
        }

        [TestMethod]
        public void RunMTPProjectWithGlobalTimeoutReturnsTestSessionAborted()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectMTPCrash", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute("--timeout", "100ms");

            result.ExitCode.Should().Be(ExitCodes.TestSessionAborted);
        }

        [TestMethod]
        public void RunMTPProjectThatCrashesWithExitCodeZero_ShouldFail()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectMTPCrash", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute();

            result.ExitCode.Should().NotBe(ExitCodes.Success);
            if (!SdkTestContext.IsLocalized())
            {
                /*
                The following exception occurred when running the test module with RunCommand 'C:\Users\ygerges\Desktop\sdk\artifacts\tmp\Debug\testing\19cefafa-91c4---0D0799BD\TestProject1\bin\Debug\net10.0\TestProject1.exe' and RunArguments ' ':
                System.InvalidOperationException: A test session start event was received without a corresponding test session end.
                   at Microsoft.DotNet.Cli.Commands.Test.TestApplication.RunAsync() in C:\Users\ygerges\Desktop\sdk\src\Cli\dotnet\Commands\Test\MTP\TestApplication.cs:line 55
                   at Microsoft.DotNet.Cli.Commands.Test.TestApplicationActionQueue.Read(BuildOptions buildOptions, TestOptions testOptions, TerminalTestReporter output, Action`1 onHelpRequested) in C:\Users\ygerges\Desktop\sdk\src\Cli\dotnet\Commands\Test\MTP\TestApplicationActionQueue.cs:line 68
                 */
                result.StdErr.Should().MatchRegex("""
                    The following exception occurred when running the test module with RunCommand '.+?TestProject1(\..+?)?' and RunArguments '.*?':
                    """);

                result.StdErr.Should().Contain("System.InvalidOperationException: A test session start event was received without a corresponding test session end.");

                result.StdOut.Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 1")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");

                result.StdOut.Should().Contain("Test run completed with non-success exit code: 1. An unexpected error occurred. See: https://aka.ms/testingplatform/exitcodes");
            }
        }

        [TestMethod]
        public void RunMTPProjectThatCrashesWithExitCodeNonZero_ShouldFail_WithSameExitCode()
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectMTPCrashNonZero", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                .Execute();

            // The test asset exits with Environment.Exit(47);
            result.ExitCode.Should().Be(47);
            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr.Should().NotContain("A test session start event was received without a corresponding test session end");

                // TODO: It's much better to introduce a new kind of "summary" indicating
                // that the test app exited with zero exit code before sending test session end event
                result.StdOut.Should().Contain("Test run summary: Failed!")
                    .And.Contain("error: 1")
                    .And.Contain("total: 1")
                    .And.Contain("succeeded: 1")
                    .And.Contain("failed: 0")
                    .And.Contain("skipped: 0");

                result.StdOut.Should().Contain("Test run completed with non-success exit code: 47. The exit code is not recognized. See: https://aka.ms/testingplatform/exitcodes");
            }
        }

        [TestMethod]
        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        public void RunTestProjectWithEnvVariable(string configuration)
        {
            TestAsset testInstance = TestAssetsManager.CopyTestAsset("TestProjectShowingEnvVariable", Guid.NewGuid().ToString())
                .WithSource();

            CommandResult result = new DotnetTestCommand(Log, disableNewOutput: false)
                                    .WithWorkingDirectory(testInstance.Path)
                                    .Execute(
                                        "-c", configuration,
                                        "--environment", "DUMMY_TEST_ENV_VAR=ENV_VAR_CMD_LINE");

            if (!SdkTestContext.IsLocalized())
            {
                result.StdErr
                    .Should().Contain("Using launch settings from")
                    .And.Contain($"Properties{Path.DirectorySeparatorChar}launchSettings.json...");

                result.StdOut
                    .Should().Contain("Test run summary: Failed!")
                    .And.Contain("total: 1")
                    .And.Contain("succeeded: 0")
                    .And.Contain("failed: 1")
                    .And.Contain("skipped: 0")
                    .And.Contain("DUMMY_TEST_ENV_VAR is 'ENV_VAR_CMD_LINE'");
            }

            result.ExitCode.Should().Be(ExitCodes.AtLeastOneTestFailed);
        }

        [DataRow(TestingConstants.Debug)]
        [DataRow(TestingConstants.Release)]
        [TestMethod]
        public void DotnetTest_MTPChildProcessHangTestProject_ShouldNotHang(string configuration)
        {
            var testInstance = TestAssetsManager.CopyTestAsset("MTPChildProcessHangTest", Guid.NewGuid().ToString())
                .WithSource();

            var result = new DotnetTestCommand(Log, disableNewOutput: false)
                .WithWorkingDirectory(testInstance.Path)
                // We need to disable output and error redirection so that the test infra doesn't
                // hang because of a hanging child process that keeps out/err open.
                .WithDisableOutputAndErrorRedirection()
                .Execute("-c", configuration);

            result.ExitCode.Should().Be(ExitCodes.ZeroTests);
        }

        // Issue #52128: builds a regex that matches the per-assembly summary line — the line that
        // names the test assembly with its TFM/architecture and the status, followed by the
        // compact counts block (matching the in-progress indicator) that we render between the
        // status and the duration. Acceptance tests run "dotnet test" in a subprocess whose stdout
        // is redirected, so the SDK picks NonAnsiTerminal (extends SimpleTerminal) and emits the
        // ASCII glyph form "[+P/xF/?S]" (full-ANSI terminals emit "[✓P/xF/↓S]").
        // Example shapes we match:
        //   ".../Debug/net11.0/TestProject.dll (net11.0|x64) passed [+1/x0/?1] (1.2s)"
        //   ".../Debug/net11.0/TestProject.dll (net11.0|x64) failed with 1 error(s) [+1/x1/?1] (1.5s)"
        private static string GeneratePerAssemblyCountsRegexPattern(
            string projectName,
            string status,
            string configuration,
            int passed,
            int failed,
            int skipped)
        {
            string version = ToolsetInfo.CurrentTargetFramework;
            string escapedVersion = Regex.Escape(version);
            string escapedProject = Regex.Escape(projectName);
            // PathUtility.GetDirectorySeparatorChar() already returns a regex-escaped separator.
            string separator = PathUtility.GetDirectorySeparatorChar();
            // After the status name we may have an optional "with N error(s)" suffix (rendered when
            // tests failed AND exitCode != 0), so we allow any non-bracket, non-newline characters
            // between the status and the leading "[" that introduces the compact counts block.
            return $@".+{configuration}{separator}{escapedVersion}{separator}{escapedProject}(\.dll|\.exe)?\s+\({escapedVersion}\|[A-Za-z0-9]+\)\s{status}[^\[\r\n]*\[\+{passed}/x{failed}/\?{skipped}\]\s+\(";
        }
    }
}
